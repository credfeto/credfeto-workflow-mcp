using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Export;

public sealed class ItemFieldExportService : IItemFieldExportService
{
    private const string NOT_FOUND = "NOT_FOUND";

    private readonly IGitHubGraphQlClient _graphQlClient;

    public ItemFieldExportService(IGitHubGraphQlClient graphQlClient)
    {
        this._graphQlClient = graphQlClient;
    }

    public ValueTask<JsonObject> ExportPullRequestAsync(
        string repository,
        int pullRequest,
        IReadOnlyList<string>? fields,
        CancellationToken cancellationToken
    )
    {
        ExportTarget target = Target(
            repository: repository,
            number: pullRequest,
            parameterName: nameof(pullRequest),
            pullRequest: true
        );
        IReadOnlyList<string> names = ExportFields.Resolve(
            fields: fields,
            pullRequest: true,
            parameterName: nameof(fields)
        );

        return this.ExportAsync(target: target, fields: names, cancellationToken: cancellationToken);
    }

    public ValueTask<JsonObject> ExportIssueAsync(
        string repository,
        int issue,
        IReadOnlyList<string>? fields,
        CancellationToken cancellationToken
    )
    {
        ExportTarget target = Target(
            repository: repository,
            number: issue,
            parameterName: nameof(issue),
            pullRequest: false
        );
        IReadOnlyList<string> names = ExportFields.Resolve(
            fields: fields,
            pullRequest: false,
            parameterName: nameof(fields)
        );

        return this.ExportAsync(target: target, fields: names, cancellationToken: cancellationToken);
    }

    private static ExportTarget Target(string repository, int number, string parameterName, bool pullRequest)
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        return number < 1
            ? throw ParameterValidationException.For(parameterName: parameterName, rule: "must be above 0")
            : ExportTarget.For(repository: validRepository, number: number, pullRequest: pullRequest);
    }

    private async ValueTask<JsonObject> ExportAsync(
        ExportTarget target,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        JsonNode item = await this.ReadItemAsync(
            target: target,
            query: target.ItemQuery(fields),
            after: null,
            cancellationToken: cancellationToken
        );

        Dictionary<string, IReadOnlyList<JsonNode>> lists = [with(StringComparer.Ordinal)];

        foreach (string field in fields.Where(ExportFields.IsList))
        {
            lists[field] = await this.WholeListAsync(
                target: target,
                field: field,
                first: item,
                cancellationToken: cancellationToken
            );
        }

        if (fields.Contains(value: ExportFields.STATUS_CHECK_ROLLUP, comparer: StringComparer.Ordinal))
        {
            IReadOnlyList<JsonNode>? checks = await this.ChecksAsync(
                target: target,
                first: item,
                cancellationToken: cancellationToken
            );

            if (checks is not null)
            {
                lists[ExportFields.STATUS_CHECK_ROLLUP] = checks;
            }
        }

        if (lists.TryGetValue(key: ExportFields.COMMITS, out IReadOnlyList<JsonNode>? commits))
        {
            RequireEveryCommitAuthor(target: target, commits: commits);
        }

        return ExportShapes.Export(item: item, fields: fields, lists: lists);
    }

    // The list's nodes on the first answer, then on each page after it while GitHub says there is another
    private async ValueTask<IReadOnlyList<JsonNode>> WholeListAsync(
        ExportTarget target,
        string field,
        JsonNode first,
        CancellationToken cancellationToken
    )
    {
        ExportListReader reader = new(target);
        JsonNode? list = ExportJson.Field(node: first, name: field);
        string? after = reader.Accept(list);

        while (after is not null)
        {
            JsonNode page = await this.ReadItemAsync(
                target: target,
                query: target.PageQuery(field),
                after: after,
                cancellationToken: cancellationToken
            );
            JsonNode? next = ExportJson.Field(node: page, name: field);
            after = reader.Accept(next);
        }

        return reader.Nodes;
    }

    // The head commit's checks, or null when the pull request has no commit; a head that moves between pages would
    // mix the checks of two commits, so it fails the read
    private async ValueTask<IReadOnlyList<JsonNode>?> ChecksAsync(
        ExportTarget target,
        JsonNode first,
        CancellationToken cancellationToken
    )
    {
        JsonNode? commit = HeadCommit(target: target, item: first);

        if (commit is null)
        {
            return null;
        }

        string oid = ExportJson.TextAt(commit, "oid") ?? throw target.Incomplete();
        JsonNode? rollup = ExportJson.Field(node: commit, name: "statusCheckRollup");

        // A commit nothing has reported on has no rollup
        if (rollup is null)
        {
            return [];
        }

        ExportListReader reader = new(target);
        JsonNode? contexts = ExportJson.Field(node: rollup, name: "contexts");
        string? after = reader.Accept(contexts);

        while (after is not null)
        {
            JsonNode page = await this.ReadItemAsync(
                target: target,
                query: target.PageQuery(ExportFields.STATUS_CHECK_ROLLUP),
                after: after,
                cancellationToken: cancellationToken
            );
            JsonNode? pageCommit = HeadCommit(target: target, item: page);
            string? pageOid = ExportJson.TextAt(pageCommit, "oid");

            if (!StringComparer.Ordinal.Equals(x: pageOid, y: oid))
            {
                throw target.Incomplete();
            }

            JsonNode? nextContexts = ExportJson.Path(pageCommit, "statusCheckRollup", "contexts");
            after = reader.Accept(nextContexts);
        }

        return reader.Nodes;
    }

    private static JsonNode? HeadCommit(ExportTarget target, JsonNode item)
    {
        JsonArray commits =
            ExportJson.Path(item, ExportFields.STATUS_CHECK_ROLLUP, "nodes") as JsonArray ?? throw target.Incomplete();

        return commits.Count switch
        {
            0 => null,
            1 => ExportJson.Field(node: commits[0], name: "commit") ?? throw target.Incomplete(),
            _ => throw target.Incomplete(),
        };
    }

    // A commit's authors are read on its own page of commits, so one with more than a page of them cannot be complete
    private static void RequireEveryCommitAuthor(ExportTarget target, IReadOnlyList<JsonNode> commits)
    {
        foreach (JsonNode commit in commits)
        {
            JsonNode? authors = ExportJson.Path(commit, "commit", "authors");

            if (
                ExportJson.Field(node: authors, name: "nodes") is not JsonArray nodes
                || ExportJson.IntegerAt(authors, "totalCount") != nodes.Count
                || nodes.Any(static author => author is null)
            )
            {
                throw target.Incomplete();
            }
        }
    }

    private async ValueTask<JsonNode> ReadItemAsync(
        ExportTarget target,
        string query,
        string? after,
        CancellationToken cancellationToken
    )
    {
        try
        {
            JsonElement data = after is null
                ? await this.FirstPageAsync(target: target, query: query, cancellationToken: cancellationToken)
                : await this.PageAfterAsync(
                    target: target,
                    query: query,
                    after: after,
                    cancellationToken: cancellationToken
                );

            return Item(target: target, data: data);
        }
        catch (GitHubGraphQlException exception)
            when (exception.ErrorTypes.Contains(value: NOT_FOUND, comparer: StringComparer.Ordinal))
        {
            throw target.NotFound(exception);
        }
        catch (Exception exception)
            when (exception is GitHubGraphQlException or GitHubInvalidResponseException or HttpRequestException)
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw target.Incomplete(exception);
        }
    }

    private ValueTask<JsonElement> FirstPageAsync(
        ExportTarget target,
        string query,
        CancellationToken cancellationToken
    )
    {
        ExportQueryVariables variables = new(Owner: target.Owner, Repo: target.Name, Number: target.Number);

        return this._graphQlClient.ExecuteAsync(
            query: query,
            variables: variables,
            variablesTypeInfo: GitHubJsonContext.Default.ExportQueryVariables,
            dataTypeInfo: GitHubJsonContext.Default.JsonElement,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask<JsonElement> PageAfterAsync(
        ExportTarget target,
        string query,
        string after,
        CancellationToken cancellationToken
    )
    {
        ExportPageQueryVariables variables = new(
            Owner: target.Owner,
            Repo: target.Name,
            Number: target.Number,
            After: after
        );

        return this._graphQlClient.ExecuteAsync(
            query: query,
            variables: variables,
            variablesTypeInfo: GitHubJsonContext.Default.ExportPageQueryVariables,
            dataTypeInfo: GitHubJsonContext.Default.JsonElement,
            cancellationToken: cancellationToken
        );
    }

    private static JsonNode Item(ExportTarget target, JsonElement data)
    {
        JsonNode? root = data.ValueKind == JsonValueKind.Object ? JsonObject.Create(data) : null;

        return ExportJson.Path(root, "repository", target.Kind) as JsonObject ?? throw target.Incomplete();
    }
}
