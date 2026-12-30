using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.PullRequests;

public sealed class PrExportService : IPrExportService
{
    private const string NOT_FOUND_ERROR = "Could not resolve to a PullRequest with the number";

    private const string AUTO_MERGE_ON = "on";

    private const string AUTO_MERGE_QUERY =
        "query($o:String!,$r:String!,$n:Int!){repository(owner:$o,name:$r){pullRequest(number:$n){"
        + "autoMergeRequest{enabledAt mergeMethod enabledBy{__typename login}}}}}";

    private readonly IPullRequestCommentsReader _commentsReader;
    private readonly IGitHubGraphQlClient _graphQlClient;
    private readonly IPullRequestService _viewService;

    public PrExportService(
        IPullRequestService viewService,
        IPullRequestCommentsReader commentsReader,
        IGitHubGraphQlClient graphQlClient
    )
    {
        this._viewService = viewService;
        this._commentsReader = commentsReader;
        this._graphQlClient = graphQlClient;
    }

    public async ValueTask<PullRequestExport> ExportAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        // The view is read first: it validates the input, and a pull request that does not exist is reported as such
        // rather than as a failure of whichever later read happened to notice
        PullRequestView view = await this._viewService.ViewAsync(
            repository: repository,
            pullRequest: pullRequest,
            fields: PullRequestViewFields.All,
            cancellationToken: cancellationToken
        );

        // An export is a faithful copy, so bodies keep the trailing line breaks pr_comments trims by default
        PullRequestComments comments = await this._commentsReader.ReadAsync(
            repository: repository,
            pullRequest: pullRequest,
            exactBodies: true,
            cancellationToken: cancellationToken
        );

        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        PrExportAutoMergeRequestNode? node = await this.ReadAutoMergeAsync(
            repository: validRepository,
            pullRequest: pullRequest,
            reference: view.Pr,
            cancellationToken: cancellationToken
        );

        // Auto-merge toggled between the two reads would give a string and an object that disagree, which is refused
        // rather than returned
        bool on = StringComparer.Ordinal.Equals(x: view.AutoMerge, y: AUTO_MERGE_ON);
        bool requested = node is not null;

        if (on != requested)
        {
            throw PullRequestViewFailure.Incomplete(view.Pr);
        }

        PullRequestAutoMergeRequest? autoMergeRequest = Project(node: node, reference: view.Pr);

        return new(View: view, Comments: comments, AutoMergeRequest: autoMergeRequest);
    }

    private async ValueTask<PrExportAutoMergeRequestNode?> ReadAutoMergeAsync(
        string repository,
        int pullRequest,
        string reference,
        CancellationToken cancellationToken
    )
    {
        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        int separator = repository.IndexOf('/', StringComparison.Ordinal);
        string owner = repository[..separator];
        string name = repository[(separator + 1)..];

        try
        {
            PrExportAutoMergeQueryVariables variables = new(Owner: owner, Name: name, Number: pullRequest);

            PrExportAutoMergeQueryData data = await this._graphQlClient.ExecuteAsync(
                query: AUTO_MERGE_QUERY,
                variables: variables,
                variablesTypeInfo: GitHubJsonContext.Default.PrExportAutoMergeQueryVariables,
                dataTypeInfo: GitHubJsonContext.Default.PrExportAutoMergeQueryData,
                cancellationToken: cancellationToken
            );

            PrExportAutoMergePullRequest node = data.Repository?.PullRequest
                ?? throw PullRequestViewFailure.Incomplete(reference);

            return node.AutoMergeRequest;
        }
        catch (GitHubGraphQlException exception)
            when (exception.Errors.Any(error =>
                    error.Contains(value: NOT_FOUND_ERROR, comparisonType: StringComparison.Ordinal)
                )
            )
        {
            throw new PullRequestNotFoundException(
                message: $"pull request {reference} was not found",
                innerException: exception
            );
        }
        catch (Exception exception)
            when (exception is GitHubGraphQlException or GitHubInvalidResponseException or HttpRequestException)
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new PullRequestViewFailedException(
                message: PullRequestViewFailure.IncompleteMessage(reference),
                innerException: exception
            );
        }
    }

    private static PullRequestAutoMergeRequest? Project(PrExportAutoMergeRequestNode? node, string reference)
    {
        return node is null ? null : Build(node: node, reference: reference);
    }

    private static PullRequestAutoMergeRequest Build(PrExportAutoMergeRequestNode node, string reference)
    {
        string enabledAt = Required(value: node.EnabledAt, reference: reference);
        string mergeMethod = Required(value: node.MergeMethod, reference: reference);
        string enabledBy = EnabledBy(author: node.EnabledBy, reference: reference);

        return new(EnabledAt: enabledAt, MergeMethod: mergeMethod, EnabledBy: enabledBy);
    }

    // A deleted account leaves no actor, which is reported as an empty author rather than refused; the names follow
    // the comment authors so a caller can compare them directly
    private static string EnabledBy(AuthorNode? author, string reference)
    {
        return author is null ? string.Empty : Format(author: author, reference: reference);
    }

    private static string Format(AuthorNode author, string reference)
    {
        string type = Required(value: author.TypeName, reference: reference);
        string login = Required(value: author.Login, reference: reference);

        return type switch
        {
            "User" => login,
            "Bot" => "app/" + login,
            _ => type.ToLowerInvariant() + "/" + login,
        };
    }

    // Values are printed one per line by callers, so anything that could forge or split a line is flattened
    private static string Required(string? value, string reference)
    {
        return string.IsNullOrEmpty(value)
            ? throw PullRequestViewFailure.Incomplete(reference)
            : UpstreamText.ReplaceLineBreaking(value);
    }
}
