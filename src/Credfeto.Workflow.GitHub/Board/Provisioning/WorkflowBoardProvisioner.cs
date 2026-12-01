using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Json;
using Microsoft.Extensions.Options;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

// Creates a repository's Workflow board with the board token the first time one is needed and none is linked
internal sealed class WorkflowBoardProvisioner
{
    private const string REPOSITORY_IDS_QUERY =
        "query($o:String!,$r:String!){repository(owner:$o,name:$r){id owner{id}}}";

    private const string CREATE_PROJECT =
        "mutation($ownerId:ID!,$title:String!,$repoId:ID!){createProjectV2(input:{ownerId:$ownerId,title:$title,repositoryId:$repoId}){projectV2{id number resourcePath}}}";

    private const string SETUP_QUERY =
        "query($p:ID!){node(id:$p){... on ProjectV2{fields(first:50){nodes{... on ProjectV2SingleSelectField{id name options{id name color description}}}} workflows(first:30){nodes{id name enabled}}}}}";

    private const string UPDATE_FIELD =
        "mutation($f:ID!,$o:[ProjectV2SingleSelectFieldOptionInput!]!){updateProjectV2Field(input:{fieldId:$f,singleSelectOptions:$o}){projectV2Field{... on ProjectV2SingleSelectField{id name options{id name color description}}}}}";

    private const string DELETE_WORKFLOW =
        "mutation($w:ID!){deleteProjectV2Workflow(input:{workflowId:$w}){deletedWorkflowId}}";

    private const string UPDATE_PROJECT =
        "mutation($p:ID!,$d:String!){updateProjectV2(input:{projectId:$p,shortDescription:$d}){projectV2{id}}}";

    private const string USER_ID_QUERY = "query($l:String!){user(login:$l){id}}";

    private const string UPDATE_COLLABORATORS =
        "mutation($p:ID!,$c:[ProjectV2Collaborator!]!){updateProjectV2Collaborators(input:{projectId:$p,collaborators:$c}){clientMutationId}}";

    private const string STATUS_FIELD_NAME = "Status";

    // Left enabled, GitHub moves an issue on the board whenever a pull request is linked to it, outside the workflow
    private const string LINKED_PULL_REQUEST_WORKFLOW_NAME = "Pull request linked to issue";

    private const string WRITER_ROLE = "WRITER";

    private const string NOT_FOUND = "NOT_FOUND";

    private const string DEFAULT_COLOUR = "GRAY";

    // GitHub's default Status options are renamed rather than replaced, so they keep their ids
    private static readonly IReadOnlyDictionary<string, string> DefaultOptionRenames = new Dictionary<string, string>(
        StringComparer.Ordinal
    )
    {
        ["Todo"] = WorkflowStates.NOT_STARTED,
        ["In Progress"] = WorkflowStates.DEVELOPMENT,
        ["Done"] = WorkflowStates.COMPLETE,
    };

    private static readonly IReadOnlyDictionary<string, string> StateColours = new Dictionary<string, string>(
        StringComparer.Ordinal
    )
    {
        [WorkflowStates.NOT_STARTED] = "GRAY",
        [WorkflowStates.PLANNING] = "YELLOW",
        [WorkflowStates.APPROVED] = "BLUE",
        [WorkflowStates.DEVELOPMENT] = "PURPLE",
        [WorkflowStates.AI_SIMPLIFY] = "PURPLE",
        [WorkflowStates.AI_REVIEW] = "ORANGE",
        [WorkflowStates.AI_SECURITY_REVIEW] = "RED",
        [WorkflowStates.AI_COVERAGE] = "RED",
        [WorkflowStates.HUMAN_REVIEW] = "GREEN",
        [WorkflowStates.COMPLETE] = "PINK",
    };

    private readonly IWorkflowBoardResolver _boardResolver;
    private readonly IWorkflowBoardResolver _callerResolver;

    // A board created but not yet fully set up, so a retry finishes it rather than creating a second one
    private readonly Dictionary<string, WorkflowProject> _created = [with(StringComparer.OrdinalIgnoreCase)];

    // GitHub can take a moment to list a new board, so the boards made here are remembered rather than looked up again
    private readonly Dictionary<string, WorkflowProject> _configured = [with(StringComparer.OrdinalIgnoreCase)];

    private readonly IGitHubGraphQlClient _graphQlClient;
    private readonly Dictionary<string, SemaphoreSlim> _locks = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly IOptions<GitHubOptions> _options;

    // Guards the dictionaries above, which are shared by calls for every repository
    private readonly Lock _state = new();

    public WorkflowBoardProvisioner(
        IGitHubGraphQlClient graphQlClient,
        IWorkflowBoardResolver callerResolver,
        IWorkflowBoardResolver boardResolver,
        IOptions<GitHubOptions> options
    )
    {
        this._graphQlClient = graphQlClient;
        this._callerResolver = callerResolver;
        this._boardResolver = boardResolver;
        this._options = options;
    }

    public async ValueTask<ProvisionedBoard> ProvisionAsync(string repository, CancellationToken cancellationToken)
    {
        WorkflowProject? configured = this.Remembered(this._configured, repository);

        if (configured is not null)
        {
            return new(Project: configured, Created: false, UnknownWriters: []);
        }

        // Two calls for the same repository must never both create a board, so they take turns
        SemaphoreSlim gate = this.GateFor(repository);

        await gate.WaitAsync(cancellationToken);

        try
        {
            return await this.FindOrCreateAsync(repository: repository, cancellationToken: cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private SemaphoreSlim GateFor(string repository)
    {
        lock (this._state)
        {
            if (!this._locks.TryGetValue(key: repository, out SemaphoreSlim? gate))
            {
                gate = new(initialCount: 1, maxCount: 1);
                this._locks.Add(key: repository, value: gate);
            }

            return gate;
        }
    }

    private WorkflowProject? Remembered(Dictionary<string, WorkflowProject> boards, string repository)
    {
        lock (this._state)
        {
            return boards.GetValueOrDefault(repository);
        }
    }

    private void Remember(Dictionary<string, WorkflowProject> boards, string repository, WorkflowProject? project)
    {
        lock (this._state)
        {
            if (project is null)
            {
                boards.Remove(repository);
            }
            else
            {
                boards[repository] = project;
            }
        }
    }

    private async ValueTask<ProvisionedBoard> FindOrCreateAsync(string repository, CancellationToken cancellationToken)
    {
        WorkflowProject? configured = this.Remembered(this._configured, repository);

        if (configured is not null)
        {
            return new(Project: configured, Created: false, UnknownWriters: []);
        }

        WorkflowProject? project = this.Remembered(this._created, repository);

        if (project is null)
        {
            WorkflowProject? existing = await this.FindExistingAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );

            if (existing is not null)
            {
                return new(Project: existing, Created: false, UnknownWriters: []);
            }

            project = await this.CreateAsync(repository: repository, cancellationToken: cancellationToken);
        }

        IReadOnlyList<string> unknownWriters = await this.ConfigureAsync(
            repository: repository,
            project: project,
            cancellationToken: cancellationToken
        );

        this.Remember(boards: this._configured, repository: repository, project: project);
        this.Remember(boards: this._created, repository: repository, project: null);

        return new(Project: project, Created: true, UnknownWriters: unknownWriters);
    }

    // Another call may have linked a board since the first lookup failed, so both tokens look again before creating one
    private async ValueTask<WorkflowProject?> FindExistingAsync(string repository, CancellationToken cancellationToken)
    {
        WorkflowProject? callerProject = await TryResolveAsync(
            resolver: this._callerResolver,
            repository: repository,
            isMissing: BoardPermissionFailures.IsPermissionFailure,
            cancellationToken: cancellationToken
        );

        return callerProject
            ?? await TryResolveAsync(
                resolver: this._boardResolver,
                repository: repository,
                isMissing: static exception => exception is WorkflowBoardNotFoundException,
                cancellationToken: cancellationToken
            );
    }

    private static async ValueTask<WorkflowProject?> TryResolveAsync(
        IWorkflowBoardResolver resolver,
        string repository,
        Func<Exception, bool> isMissing,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await resolver.ResolveAsync(repository: repository, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (isMissing(exception))
        {
            return null;
        }
    }

    private async ValueTask<WorkflowProject> CreateAsync(string repository, CancellationToken cancellationToken)
    {
        RepositoryIdsNode ids = await RunStepAsync(repository: repository, step: "reading the repository", action: () =>
            this.ReadRepositoryIdsAsync(repository: repository, cancellationToken: cancellationToken)
        );

        WorkflowProject project = await RunStepAsync(repository: repository, step: "creating the project", action: () =>
            this.CreateProjectAsync(repository: repository, ids: ids, cancellationToken: cancellationToken)
        );

        // Remembered before it is set up, so a failure setting it up is retried on this board rather than a new one
        this.Remember(boards: this._created, repository: repository, project: project);

        return project;
    }

    private async ValueTask<IReadOnlyList<string>> ConfigureAsync(
        string repository,
        WorkflowProject project,
        CancellationToken cancellationToken
    )
    {
        ProjectSetupNode setup = await RunStepAsync(repository: repository, step: "reading the new board", action: () =>
            this.ReadSetupAsync(project: project, cancellationToken: cancellationToken)
        );

        await RunStepAsync(repository: repository, step: "converting the Status field", action: () =>
            this.ConvertStatusFieldAsync(setup: setup, cancellationToken: cancellationToken)
        );

        await RunStepAsync(
            repository: repository,
            step: "removing the 'Pull request linked to issue' workflow",
            action: () => this.DeleteLinkedPullRequestWorkflowAsync(setup: setup, cancellationToken: cancellationToken)
        );

        await RunStepAsync(repository: repository, step: "setting the description", action: () =>
            this.SetDescriptionAsync(repository: repository, project: project, cancellationToken: cancellationToken)
        );

        return await RunStepAsync(repository: repository, step: "granting the writers access", action: () =>
            this.GrantWritersAsync(project: project, cancellationToken: cancellationToken)
        );
    }

    private static async ValueTask<T> RunStepAsync<T>(string repository, string step, Func<ValueTask<T>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception exception) when (IsStepFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see which step failed
            throw new WorkflowBoardProvisionFailedException(
                message: $"could not create the Workflow board for {repository}: {step} failed",
                innerException: exception
            );
        }
    }

    private static ValueTask RunStepAsync(string repository, string step, Func<ValueTask> action)
    {
        return new(
            RunStepAsync(repository: repository, step: step, action: async () =>
                {
                    await action();

                    return true;
                })
                .AsTask()
        );
    }

    private static bool IsStepFailure(Exception exception)
    {
        return exception
            is GitHubGraphQlException
                or GitHubInvalidResponseException
                or HttpRequestException
                or WorkflowBoardInvalidException;
    }

    private async ValueTask<RepositoryIdsNode> ReadRepositoryIdsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        // The repository was validated by the caller, so it has exactly one separator between a non-empty owner and name
        int separator = repository.IndexOf('/', StringComparison.Ordinal);

        RepositoryIdsQueryData data = await this._graphQlClient.ExecuteAsync(
            query: REPOSITORY_IDS_QUERY,
            variables: new RepositoryIdsQueryVariables(
                Owner: repository[..separator],
                Name: repository[(separator + 1)..]
            ),
            variablesTypeInfo: GitHubJsonContext.Default.RepositoryIdsQueryVariables,
            dataTypeInfo: GitHubJsonContext.Default.RepositoryIdsQueryData,
            cancellationToken: cancellationToken
        );

        RepositoryIdsNode? ids = data.Repository;

        return ids is not null && BoardMutations.IsNodeId(ids.Id) && BoardMutations.IsNodeId(ids.Owner?.Id)
            ? ids
            : throw new GitHubInvalidResponseException("the repository ids were missing");
    }

    private async ValueTask<WorkflowProject> CreateProjectAsync(
        string repository,
        RepositoryIdsNode ids,
        CancellationToken cancellationToken
    )
    {
        CreateProjectMutationData data = await this._graphQlClient.ExecuteAsync(
            query: CREATE_PROJECT,
            variables: new CreateProjectMutationVariables(
                OwnerId: ids.Owner?.Id ?? string.Empty,
                Title: WorkflowBoardResolver.WORKFLOW_BOARD_TITLE,
                RepositoryId: ids.Id ?? string.Empty
            ),
            variablesTypeInfo: GitHubJsonContext.Default.CreateProjectMutationVariables,
            dataTypeInfo: GitHubJsonContext.Default.CreateProjectMutationData,
            cancellationToken: cancellationToken
        );

        ProjectNode node = data.CreateProjectV2?.ProjectV2
            ?? throw new GitHubInvalidResponseException("the created project was missing");

        return WorkflowBoardResolver.ToProject(node: node, repository: repository);
    }

    private async ValueTask<ProjectSetupNode> ReadSetupAsync(
        WorkflowProject project,
        CancellationToken cancellationToken
    )
    {
        ProjectSetupQueryData data = await this._graphQlClient.ExecuteAsync(
            query: SETUP_QUERY,
            variables: new ProjectSetupQueryVariables(project.ProjectNodeId),
            variablesTypeInfo: GitHubJsonContext.Default.ProjectSetupQueryVariables,
            dataTypeInfo: GitHubJsonContext.Default.ProjectSetupQueryData,
            cancellationToken: cancellationToken
        );

        return data.Node ?? throw new GitHubInvalidResponseException("the new board was missing");
    }

    private async ValueTask ConvertStatusFieldAsync(ProjectSetupNode setup, CancellationToken cancellationToken)
    {
        SetupFieldNode field = (setup.Fields?.Nodes ?? [])
            .OfType<SetupFieldNode>()
            .FirstOrDefault(static node =>
                StringComparer.Ordinal.Equals(x: node.Name, y: STATUS_FIELD_NAME) && BoardMutations.IsNodeId(node.Id)
            )
            ?? throw new GitHubInvalidResponseException("the new board has no Status field");

        UpdateFieldMutationData data = await this._graphQlClient.ExecuteAsync(
            query: UPDATE_FIELD,
            variables: new UpdateFieldMutationVariables(
                Field: field.Id ?? string.Empty,
                Options: BuildStatusOptions(field.Options)
            ),
            variablesTypeInfo: GitHubJsonContext.Default.UpdateFieldMutationVariables,
            dataTypeInfo: GitHubJsonContext.Default.UpdateFieldMutationData,
            cancellationToken: cancellationToken
        );

        if (data.UpdateProjectV2Field?.ProjectV2Field?.Id is null)
        {
            throw new GitHubInvalidResponseException("the updated Status field was missing");
        }
    }

    // The workflow states come first in board order, keeping the id of any option already standing for one, and any
    // other option is kept after them so nothing already set to it is lost
    private static IReadOnlyList<StatusOptionInput> BuildStatusOptions(IReadOnlyList<SetupOptionNode?>? options)
    {
        IReadOnlyList<SetupOptionNode> existing =
        [
            .. (options ?? [])
                .OfType<SetupOptionNode>()
                .Where(static option => option is { Id.Length: > 0, Name.Length: > 0 }),
        ];

        Dictionary<string, string> idsByState = [with(StringComparer.Ordinal)];

        // An option already named for a state wins over a default option renamed to it
        foreach (SetupOptionNode option in existing.Where(static option => IsWorkflowState(option.Name)))
        {
            idsByState.TryAdd(key: option.Name ?? string.Empty, value: option.Id ?? string.Empty);
        }

        foreach (SetupOptionNode option in existing)
        {
            if (DefaultOptionRenames.TryGetValue(key: option.Name ?? string.Empty, out string? state))
            {
                idsByState.TryAdd(key: state, value: option.Id ?? string.Empty);
            }
        }

        HashSet<string> usedIds = [with(StringComparer.Ordinal), .. idsByState.Values];

        IEnumerable<StatusOptionInput> states = WorkflowStates.All.Select(state => new StatusOptionInput(
            Id: idsByState.GetValueOrDefault(state),
            Name: state,
            Color: StateColours[state],
            Description: string.Empty
        ));

        IEnumerable<StatusOptionInput> others = existing
            .Where(option => !usedIds.Contains(option.Id ?? string.Empty) && !IsWorkflowState(option.Name))
            .Select(static option => new StatusOptionInput(
                Id: option.Id,
                Name: option.Name ?? string.Empty,
                Color: option.Color ?? DEFAULT_COLOUR,
                Description: option.Description ?? string.Empty
            ));

        return [.. states, .. others];
    }

    private static bool IsWorkflowState(string? name)
    {
        return WorkflowStates.All.Contains(value: name, comparer: StringComparer.Ordinal);
    }

    private async ValueTask DeleteLinkedPullRequestWorkflowAsync(
        ProjectSetupNode setup,
        CancellationToken cancellationToken
    )
    {
        IEnumerable<string> workflowIds = (setup.Workflows?.Nodes ?? [])
            .OfType<ProjectWorkflowNode>()
            .Where(static workflow =>
                workflow.Enabled == true
                && StringComparer.Ordinal.Equals(x: workflow.Name, y: LINKED_PULL_REQUEST_WORKFLOW_NAME)
            )
            .Select(static workflow => workflow.Id)
            .OfType<string>()
            .Where(BoardMutations.IsNodeId);

        foreach (string workflowId in workflowIds)
        {
            DeleteWorkflowMutationData data = await this._graphQlClient.ExecuteAsync(
                query: DELETE_WORKFLOW,
                variables: new DeleteWorkflowMutationVariables(workflowId),
                variablesTypeInfo: GitHubJsonContext.Default.DeleteWorkflowMutationVariables,
                dataTypeInfo: GitHubJsonContext.Default.DeleteWorkflowMutationData,
                cancellationToken: cancellationToken
            );

            if (data.DeleteProjectV2Workflow?.DeletedWorkflowId is null)
            {
                throw new GitHubInvalidResponseException("the deleted workflow was missing");
            }
        }
    }

    private async ValueTask SetDescriptionAsync(
        string repository,
        WorkflowProject project,
        CancellationToken cancellationToken
    )
    {
        UpdateProjectMutationData data = await this._graphQlClient.ExecuteAsync(
            query: UPDATE_PROJECT,
            variables: new UpdateProjectMutationVariables(
                Project: project.ProjectNodeId,
                Description: $"Workflow for {repository}"
            ),
            variablesTypeInfo: GitHubJsonContext.Default.UpdateProjectMutationVariables,
            dataTypeInfo: GitHubJsonContext.Default.UpdateProjectMutationData,
            cancellationToken: cancellationToken
        );

        if (data.UpdateProjectV2?.ProjectV2?.Id is null)
        {
            throw new GitHubInvalidResponseException("the updated project was missing");
        }
    }

    // A login GitHub does not know is skipped rather than failing the board, and is returned so it can be logged
    private async ValueTask<IReadOnlyList<string>> GrantWritersAsync(
        WorkflowProject project,
        CancellationToken cancellationToken
    )
    {
        List<CollaboratorInput> collaborators = [];
        List<string> unknownWriters = [];

        foreach (string login in this._options.Value.Board.Writers)
        {
            string? userId = await this.FindUserIdAsync(login: login, cancellationToken: cancellationToken);

            if (userId is null)
            {
                unknownWriters.Add(login);
            }
            else
            {
                collaborators.Add(new(UserId: userId, Role: WRITER_ROLE));
            }
        }

        if (collaborators.Count == 0)
        {
            return unknownWriters;
        }

        UpdateCollaboratorsMutationData data = await this._graphQlClient.ExecuteAsync(
            query: UPDATE_COLLABORATORS,
            variables: new UpdateCollaboratorsMutationVariables(
                Project: project.ProjectNodeId,
                Collaborators: collaborators
            ),
            variablesTypeInfo: GitHubJsonContext.Default.UpdateCollaboratorsMutationVariables,
            dataTypeInfo: GitHubJsonContext.Default.UpdateCollaboratorsMutationData,
            cancellationToken: cancellationToken
        );

        return data.UpdateProjectV2Collaborators is null
            ? throw new GitHubInvalidResponseException("the updated collaborators were missing")
            : unknownWriters;
    }

    private async ValueTask<string?> FindUserIdAsync(string login, CancellationToken cancellationToken)
    {
        try
        {
            UserIdQueryData data = await this._graphQlClient.ExecuteAsync(
                query: USER_ID_QUERY,
                variables: new UserIdQueryVariables(login),
                variablesTypeInfo: GitHubJsonContext.Default.UserIdQueryVariables,
                dataTypeInfo: GitHubJsonContext.Default.UserIdQueryData,
                cancellationToken: cancellationToken
            );

            return data.User switch
            {
                null => null,
                { Id: var id } when BoardMutations.IsNodeId(id) => id,
                _ => throw new GitHubInvalidResponseException("the writer's user id was missing"),
            };
        }
        catch (GitHubGraphQlException exception)
            when (exception.ErrorTypes.Contains(value: NOT_FOUND, comparer: StringComparer.Ordinal))
        {
            return null;
        }
    }
}
