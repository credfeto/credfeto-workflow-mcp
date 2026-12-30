using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Repositories;

namespace Credfeto.Workflow.GitHub.Board;

public sealed class WorkflowBoardOperations : IWorkflowBoardOperations
{
    // GitHub returns at most 100 projects or cards per page, so this allows 10,000 of each before giving up
    private const int MAX_PAGES = 100;

    private const string REPOSITORY_NOT_FOUND = "Could not resolve to a Repository";
    private const string ISSUE_NOT_FOUND = "Could not resolve to an Issue with the number";
    private const string PULL_REQUEST_NOT_FOUND = "Could not resolve to a PullRequest with the number";

    private const string CARDS_QUERY =
        "query($project:ID!,$c:String){node(id:$project){... on ProjectV2{items(first:100,after:$c){nodes{id type content{... on Issue{number repository{nameWithOwner}} ... on PullRequest{number repository{nameWithOwner}}} status:fieldValueByName(name:\"Status\"){... on ProjectV2ItemFieldSingleSelectValue{name}}} pageInfo{hasNextPage endCursor}}}}}";

    private const string PROJECTS_STATUS_QUERY =
        "query($o:String!,$r:String!){repository(owner:$o,name:$r){hasProjectsEnabled}}";

    private readonly IGitHubGraphQlClient _graphQlClient;

    public WorkflowBoardOperations(IGitHubGraphQlClient graphQlClient)
    {
        this._graphQlClient = graphQlClient;
    }

    public ValueTask<WorkflowProjectList> ListProjectsAsync(string repository, CancellationToken cancellationToken)
    {
        // Everything is checked before the first request is made
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        return this.ListProjectsOrFailAsync(repository: validRepository, cancellationToken: cancellationToken);
    }

    public ValueTask<WorkflowNodeIdResult> NodeIdAsync(
        string repository,
        int? issue,
        int? pr,
        int? project,
        CancellationToken cancellationToken
    )
    {
        // Everything is checked before the first request is made
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        (WorkflowNodeKind kind, int number) = Target(issue: issue, pr: pr, project: project);

        return this.NodeIdOrFailAsync(
            repository: validRepository,
            kind: kind,
            number: number,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<RepoProjectsStatusResult> ProjectsStatusAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        // Everything is checked before the first request is made
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        return this.ProjectsStatusOrFailAsync(repository: validRepository, cancellationToken: cancellationToken);
    }

    private async ValueTask<WorkflowProjectList> ListProjectsOrFailAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        try
        {
            IReadOnlyList<ProjectNode> nodes = await this.ReadProjectsAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );

            List<WorkflowProjectSummary> projects = [];

            foreach (ProjectNode node in nodes)
            {
                WorkflowProject project = WorkflowBoardResolver.ToProject(node: node, repository: repository);
                IReadOnlyList<WorkflowProjectCard> cards = await this.ReadCardsAsync(
                    project: project,
                    cancellationToken: cancellationToken
                );

                WorkflowProjectSummary summary = Summary(node: node, project: project, cards: cards);

                projects.Add(summary);
            }

            return new(Repository: repository, Projects: projects);
        }
        catch (GitHubGraphQlException exception) when (IsRepositoryNotFound(exception))
        {
            throw RepositoryNotFound(repository: repository, innerException: exception);
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new WorkflowProjectListFailedException(
                message: $"could not list the projects of {repository}",
                innerException: exception
            );
        }
    }

    private async ValueTask<WorkflowNodeIdResult> NodeIdOrFailAsync(
        string repository,
        WorkflowNodeKind kind,
        int number,
        CancellationToken cancellationToken
    )
    {
        try
        {
            string? nodeId =
                kind == WorkflowNodeKind.Project
                    ? await this.ProjectNodeIdAsync(
                        repository: repository,
                        number: number,
                        cancellationToken: cancellationToken
                    )
                    : await this.WorkItemNodeIdAsync(
                        repository: repository,
                        kind: kind,
                        number: number,
                        cancellationToken: cancellationToken
                    );

            return new(
                Repository: repository,
                Kind: kind,
                Number: number,
                NodeId: BoardMutations.IsNodeId(nodeId)
                    ? nodeId
                    : throw new GitHubInvalidResponseException("GitHub returned an invalid node id")
            );
        }
        catch (GitHubGraphQlException exception) when (IsRepositoryNotFound(exception))
        {
            throw RepositoryNotFound(repository: repository, innerException: exception);
        }
        catch (GitHubGraphQlException exception) when (IsWorkItemNotFound(exception))
        {
            throw WorkItemNotFound(repository: repository, kind: kind, number: number, innerException: exception);
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new WorkflowNodeIdFailedException(
                message: $"could not look up the node id of {Describe(repository: repository, kind: kind, number: number)}",
                innerException: exception
            );
        }
    }

    private async ValueTask<RepoProjectsStatusResult> ProjectsStatusOrFailAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        (string owner, string name) = Split(repository);

        try
        {
            RepoViewQueryVariables variables = new(Owner: owner, Name: name);
            JsonTypeInfo<RepoViewQueryVariables> variablesTypeInfo = GitHubJsonContext.Default.RepoViewQueryVariables;
            JsonTypeInfo<ProjectsStatusQueryData> dataTypeInfo = GitHubJsonContext.Default.ProjectsStatusQueryData;

            ProjectsStatusQueryData data = await this._graphQlClient.ExecuteAsync(
                query: PROJECTS_STATUS_QUERY,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );

            ProjectsStatusRepository found = data.Repository
                ?? throw RepositoryNotFound(repository: repository, innerException: null);

            return new(
                Repository: repository,
                Enabled: found.HasProjectsEnabled
                    ?? throw new GitHubInvalidResponseException(
                        "GitHub returned a repository without its Projects setting"
                    )
            );
        }
        catch (GitHubGraphQlException exception) when (IsRepositoryNotFound(exception))
        {
            throw RepositoryNotFound(repository: repository, innerException: exception);
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new RepoProjectsStatusFailedException(
                message: $"could not read whether Projects is enabled on {repository}",
                innerException: exception
            );
        }
    }

    private async ValueTask<string?> ProjectNodeIdAsync(
        string repository,
        int number,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<ProjectNode> nodes = await this.ReadProjectsAsync(
            repository: repository,
            cancellationToken: cancellationToken
        );

        ProjectNode match = nodes.FirstOrDefault(node => node.Number == number)
            ?? throw new WorkflowProjectNotFoundException(
                $"{Describe(repository: repository, kind: WorkflowNodeKind.Project, number: number)} was not found, or the caller cannot see it"
            );

        return match.Id;
    }

    private async ValueTask<string?> WorkItemNodeIdAsync(
        string repository,
        WorkflowNodeKind kind,
        int number,
        CancellationToken cancellationToken
    )
    {
        (string owner, string name) = Split(repository);

        string query =
            kind == WorkflowNodeKind.PullRequest
                ? BoardWriter.PULL_REQUEST_NODE_ID_QUERY
                : BoardWriter.ISSUE_NODE_ID_QUERY;
        StatusQueryVariables variables = new(Owner: owner, Name: name, Number: number);
        JsonTypeInfo<StatusQueryVariables> variablesTypeInfo = GitHubJsonContext.Default.StatusQueryVariables;
        JsonTypeInfo<NodeIdQueryData> dataTypeInfo = GitHubJsonContext.Default.NodeIdQueryData;

        NodeIdQueryData data = await this._graphQlClient.ExecuteAsync(
            query: query,
            variables: variables,
            variablesTypeInfo: variablesTypeInfo,
            dataTypeInfo: dataTypeInfo,
            cancellationToken: cancellationToken
        );

        NodeIdQueryRepository found = data.Repository
            ?? throw RepositoryNotFound(repository: repository, innerException: null);

        return (
            found.Item
            ?? throw WorkItemNotFound(repository: repository, kind: kind, number: number, innerException: null)
        ).Id;
    }

    private ValueTask<IReadOnlyList<ProjectNode>> ReadProjectsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        (string owner, string name) = Split(repository);

        return ReadAllPagesAsync<ProjectNode>(readPage: async after =>
        {
            ProjectsQueryVariables variables = new(Owner: owner, Name: name, After: after);
            JsonTypeInfo<ProjectsQueryVariables> variablesTypeInfo = GitHubJsonContext.Default.ProjectsQueryVariables;
            JsonTypeInfo<ProjectsQueryData> dataTypeInfo = GitHubJsonContext.Default.ProjectsQueryData;

            ProjectsQueryData data = await this._graphQlClient.ExecuteAsync(
                query: WorkflowBoardResolver.PROJECTS_QUERY,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );

            ProjectsQueryRepository found = data.Repository
                ?? throw RepositoryNotFound(repository: repository, innerException: null);
            ProjectsConnection connection = found.ProjectsV2 ?? throw Incomplete();

            return ([.. (connection.Nodes ?? []).OfType<ProjectNode>()], connection.PageInfo ?? throw Incomplete());
        });
    }

    private ValueTask<IReadOnlyList<WorkflowProjectCard>> ReadCardsAsync(
        WorkflowProject project,
        CancellationToken cancellationToken
    )
    {
        return ReadAllPagesAsync<WorkflowProjectCard>(readPage: async after =>
        {
            BoardItemsQueryVariables variables = new(Project: project.ProjectNodeId, After: after);
            JsonTypeInfo<BoardItemsQueryVariables> variablesTypeInfo = GitHubJsonContext
                .Default
                .BoardItemsQueryVariables;
            JsonTypeInfo<BoardItemsQueryData> dataTypeInfo = GitHubJsonContext.Default.BoardItemsQueryData;

            BoardItemsQueryData data = await this._graphQlClient.ExecuteAsync(
                query: CARDS_QUERY,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );

            BoardItemsConnection connection = data.Node?.Items ?? throw Incomplete();

            return (
                [.. (connection.Nodes ?? []).OfType<BoardItemNode>().Select(Card)],
                connection.PageInfo ?? throw Incomplete()
            );
        });
    }

    // Listing only some of the pages would silently hide the rest, so a page limit or a bad cursor is refused
    private static async ValueTask<IReadOnlyList<T>> ReadAllPagesAsync<T>(
        Func<string?, ValueTask<(IReadOnlyList<T> Items, ProjectsPageInfo PageInfo)>> readPage
    )
    {
        List<T> items = [];
        HashSet<string> seenCursors = [with(StringComparer.Ordinal)];
        string? after = null;

        for (int page = 0; page < MAX_PAGES; ++page)
        {
            (IReadOnlyList<T> pageItems, ProjectsPageInfo pageInfo) = await readPage(after);

            items.AddRange(pageItems);

            if (!pageInfo.HasNextPage)
            {
                return items;
            }

            // The cursor comes from the upstream, so a missing or repeated one must fail rather than loop forever
            after = pageInfo.EndCursor;

            if (after is null || !seenCursors.Add(after))
            {
                throw Incomplete();
            }
        }

        throw Incomplete();
    }

    private static WorkflowProjectSummary Summary(
        ProjectNode node,
        WorkflowProject project,
        IReadOnlyList<WorkflowProjectCard> cards
    )
    {
        string title = string.IsNullOrEmpty(node.Title)
            ? throw new GitHubInvalidResponseException("GitHub returned a project without a title")
            : UpstreamText.ReplaceLineBreaking(node.Title);

        return new(
            Id: project.ProjectNodeId,
            Number: project.Number,
            Title: title,
            Closed: node.Closed
                ?? throw new GitHubInvalidResponseException("GitHub returned a project without its closed flag"),
            Owner: project.Owner,
            Cards: cards
        );
    }

    private static WorkflowProjectCard Card(BoardItemNode node)
    {
        string itemId = BoardMutations.IsNodeId(node.Id)
            ? node.Id
            : throw new GitHubInvalidResponseException("GitHub returned a project card without a valid id");

        return new(
            ItemId: itemId,
            Kind: CardKind(node.Type),
            Repository: OptionalText(node.Content?.Repository?.NameWithOwner),
            Number: node.Content?.Number is int number and > 0 ? number : null,
            Status: OptionalText(node.Status?.Name)
        );
    }

    private static WorkflowProjectCardKind CardKind(string? type)
    {
        return type switch
        {
            "ISSUE" => WorkflowProjectCardKind.Issue,
            "PULL_REQUEST" => WorkflowProjectCardKind.PullRequest,
            "DRAFT_ISSUE" => WorkflowProjectCardKind.DraftIssue,
            "REDACTED" => WorkflowProjectCardKind.Redacted,
            _ => throw new GitHubInvalidResponseException("GitHub returned a project card of an unknown type"),
        };
    }

    private static string? OptionalText(string? value)
    {
        return string.IsNullOrEmpty(value) ? null : UpstreamText.ReplaceLineBreaking(value);
    }

    private static (WorkflowNodeKind Kind, int Number) Target(int? issue, int? pr, int? project)
    {
        int given = (issue is null ? 0 : 1) + (pr is null ? 0 : 1) + (project is null ? 0 : 1);

        if (given != 1)
        {
            throw ParameterValidationException.For(
                parameterName: nameof(issue),
                rule: "exactly one of issue, pr or project must be given"
            );
        }

        if (pr is { } pullRequest)
        {
            return (WorkflowNodeKind.PullRequest, Positive(value: pullRequest, parameterName: nameof(pr)));
        }

        if (project is { } projectNumber)
        {
            return (WorkflowNodeKind.Project, Positive(value: projectNumber, parameterName: nameof(project)));
        }

        return (WorkflowNodeKind.Issue, Positive(value: issue.GetValueOrDefault(), parameterName: nameof(issue)));
    }

    private static int Positive(int value, string parameterName)
    {
        return value > 0
            ? value
            : throw ParameterValidationException.For(parameterName: parameterName, rule: "must be above 0");
    }

    private static (string Owner, string Name) Split(string repository)
    {
        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        int separator = repository.IndexOf('/', StringComparison.Ordinal);

        return (repository[..separator], repository[(separator + 1)..]);
    }

    private static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubGraphQlException or GitHubInvalidResponseException or HttpRequestException;
    }

    private static bool IsRepositoryNotFound(GitHubGraphQlException exception)
    {
        return exception.Errors.Any(static error =>
            error.Contains(value: REPOSITORY_NOT_FOUND, comparisonType: StringComparison.Ordinal)
        );
    }

    private static bool IsWorkItemNotFound(GitHubGraphQlException exception)
    {
        return exception.Errors.Any(static error =>
            error.Contains(value: ISSUE_NOT_FOUND, comparisonType: StringComparison.Ordinal)
            || error.Contains(value: PULL_REQUEST_NOT_FOUND, comparisonType: StringComparison.Ordinal)
        );
    }

    private static RepositoryNotFoundException RepositoryNotFound(string repository, Exception? innerException)
    {
        return new(
            message: $"the repository {repository} was not found, or the caller cannot see it",
            innerException: innerException
        );
    }

    private static Exception WorkItemNotFound(
        string repository,
        WorkflowNodeKind kind,
        int number,
        Exception? innerException
    )
    {
        string message =
            $"{Describe(repository: repository, kind: kind, number: number)} was not found, or the caller cannot see it";

        return kind == WorkflowNodeKind.PullRequest
            ? new PullRequestNotFoundException(message: message, innerException: innerException)
            : new IssueNotFoundException(message: message, innerException: innerException);
    }

    private static string Describe(string repository, WorkflowNodeKind kind, int number)
    {
        string value = number.ToString(CultureInfo.InvariantCulture);

        return kind switch
        {
            WorkflowNodeKind.PullRequest => $"the pull request {repository}#{value}",
            WorkflowNodeKind.Project => $"project {value} linked to {repository}",
            _ => $"the issue {repository}#{value}",
        };
    }

    private static GitHubInvalidResponseException Incomplete()
    {
        return new("GitHub returned an incomplete list of projects or cards");
    }
}
