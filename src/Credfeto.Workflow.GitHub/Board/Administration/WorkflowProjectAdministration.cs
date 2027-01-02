using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Board.Provisioning;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Board.Administration;

// Only the restricted mode's tools use this. Every write uses the caller's token, except that a missing Workflow
// board is created by the existing provisioner with the board token, as any first board write would. Nothing here
// sets a field on an item, so it cannot move one to any workflow state
public sealed class WorkflowProjectAdministration : IWorkflowProjectAdministration
{
    private const string LINK_TARGET_QUERY =
        "query($o:String!,$r:String!,$n:Int!){repository(owner:$o,name:$r){id owner{... on ProjectV2Owner{projectV2(number:$n){id number title closed resourcePath}}}}}";

    private const string LINK_PROJECT =
        "mutation($p:ID!,$r:ID!){linkProjectV2ToRepository(input:{projectId:$p,repositoryId:$r}){repository{id}}}";

    private const string USER_ID_QUERY = "query($l:String!){user(login:$l){id}}";

    private const string UPDATE_COLLABORATORS =
        "mutation($p:ID!,$c:[ProjectV2Collaborator!]!){updateProjectV2Collaborators(input:{projectId:$p,collaborators:$c}){clientMutationId}}";

    private const string PROJECTS_ENABLED_QUERY =
        "query($o:String!,$r:String!){repository(owner:$o,name:$r){id hasProjectsEnabled}}";

    private const string ENABLE_PROJECTS =
        "mutation($r:ID!){updateRepository(input:{repositoryId:$r,hasProjectsEnabled:true}){repository{id hasProjectsEnabled}}}";

    private const string PROJECT_NOT_FOUND = "Could not resolve to a ProjectV2";

    // Admin is deliberately not offered: a collaborator added here can change the board, never its settings
    private static readonly IReadOnlyDictionary<string, string> Roles = new Dictionary<string, string>(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["Reader"] = "READER",
        ["Writer"] = "WRITER",
    };

    private readonly IBoardFallbackWriter _boardFallbackWriter;
    private readonly IWorkflowBoardResolver _boardResolver;
    private readonly IGitHubGraphQlClient _graphQlClient;

    public WorkflowProjectAdministration(
        IGitHubGraphQlClient graphQlClient,
        IWorkflowBoardResolver boardResolver,
        IBoardFallbackWriter boardFallbackWriter
    )
    {
        this._graphQlClient = graphQlClient;
        this._boardResolver = boardResolver;
        this._boardFallbackWriter = boardFallbackWriter;
    }

    public ValueTask<WorkflowProjectCreateResult> CreateAsync(string repository, CancellationToken cancellationToken)
    {
        // Everything is checked before the first request is made
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        return this.CreateOrFailAsync(repository: validRepository, cancellationToken: cancellationToken);
    }

    public ValueTask<WorkflowProjectLinkResult> LinkAsync(
        string repository,
        int project,
        CancellationToken cancellationToken
    )
    {
        // Everything is checked before the first request is made
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        int validProject =
            project > 0
                ? project
                : throw ParameterValidationException.For(parameterName: nameof(project), rule: "must be above 0");

        return this.LinkOrFailAsync(
            repository: validRepository,
            number: validProject,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<WorkflowProjectInviteResult> InviteCollaboratorAsync(
        string repository,
        string login,
        string role,
        CancellationToken cancellationToken
    )
    {
        // Everything is checked before the first request is made
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validLogin = GitHubNames.Login(value: login, parameterName: nameof(login));
        (string roleName, string roleValue) = ValidRole(role);

        return this.InviteOrFailAsync(
            repository: validRepository,
            login: validLogin,
            roleName: roleName,
            roleValue: roleValue,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<RepoProjectsEnableResult> EnableProjectsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        // Everything is checked before the first request is made
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        return this.EnableOrFailAsync(repository: validRepository, cancellationToken: cancellationToken);
    }

    private async ValueTask<WorkflowProjectCreateResult> CreateOrFailAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        // A cached board may since have been deleted, so the caller's view is always read afresh here
        this._boardResolver.Invalidate(repository);

        try
        {
            WorkflowProject linked = await this._boardResolver.ResolveAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );

            return Created(repository: repository, project: linked, created: false);
        }
        catch (Exception exception) when (BoardPermissionFailures.IsPermissionFailure(exception))
        {
            // No board the caller can see: found or created exactly as the first board write would, with the board
            // token
            return await this.EnsureAsync(repository: repository, cancellationToken: cancellationToken);
        }
    }

    private async ValueTask<WorkflowProjectCreateResult> EnsureAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        try
        {
            EnsuredWorkflowBoard board = await this._boardFallbackWriter.EnsureBoardAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );

            return Created(repository: repository, project: board.Project, created: board.Created);
        }
        catch (BoardTokenMissingException exception)
        {
            throw new WorkflowProjectAdminFailedException(
                message: $"no Workflow board the caller can see is linked to {repository}, and the server has no board token to create one",
                innerException: exception
            );
        }
    }

    private async ValueTask<WorkflowProjectLinkResult> LinkOrFailAsync(
        string repository,
        int number,
        CancellationToken cancellationToken
    )
    {
        string action = $"link project {Text(number)} to {repository}";

        try
        {
            (string repositoryId, WorkflowProject project) = await this.ReadLinkTargetAsync(
                repository: repository,
                number: number,
                cancellationToken: cancellationToken
            );

            LinkProjectMutationVariables variables = new(Project: project.ProjectNodeId, Repository: repositoryId);
            JsonTypeInfo<LinkProjectMutationVariables> variablesTypeInfo = GitHubJsonContext
                .Default
                .LinkProjectMutationVariables;
            JsonTypeInfo<LinkProjectMutationData> dataTypeInfo = GitHubJsonContext.Default.LinkProjectMutationData;

            LinkProjectMutationData data = await this._graphQlClient.ExecuteAsync(
                query: LINK_PROJECT,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );

            _ = data.LinkProjectV2ToRepository?.Repository?.Id
                ?? throw new GitHubInvalidResponseException("the linked repository was missing");

            return new(
                Repository: repository,
                Owner: project.Owner,
                Number: project.Number,
                NodeId: project.ProjectNodeId
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw Failure(repository: repository, action: action, exception: exception);
        }
        finally
        {
            // Whatever happened, the repository's linked boards may have changed, so none of them is served from cache
            this._boardResolver.Invalidate(repository);
        }
    }

    private async ValueTask<(string RepositoryId, WorkflowProject Project)> ReadLinkTargetAsync(
        string repository,
        int number,
        CancellationToken cancellationToken
    )
    {
        (string owner, string name) = Split(repository);

        LinkTargetQueryData data;

        try
        {
            LinkTargetQueryVariables variables = new(Owner: owner, Name: name, Number: number);
            JsonTypeInfo<LinkTargetQueryVariables> variablesTypeInfo = GitHubJsonContext
                .Default
                .LinkTargetQueryVariables;
            JsonTypeInfo<LinkTargetQueryData> dataTypeInfo = GitHubJsonContext.Default.LinkTargetQueryData;

            data = await this._graphQlClient.ExecuteAsync(
                query: LINK_TARGET_QUERY,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );
        }
        catch (GitHubGraphQlException exception) when (IsProjectNotFound(exception))
        {
            throw ProjectNotFound(repository: repository, number: number, innerException: exception);
        }

        LinkTargetRepository found = data.Repository ?? throw RepositoryNotFound(repository, innerException: null);
        ProjectNode node = found.Owner?.ProjectV2
            ?? throw ProjectNotFound(repository: repository, number: number, innerException: null);

        return BoardMutations.IsNodeId(found.Id)
            ? (found.Id, WorkflowBoardResolver.ToProject(node: node, repository: repository))
            : throw new GitHubInvalidResponseException("GitHub returned an invalid repository id");
    }

    private async ValueTask<WorkflowProjectInviteResult> InviteOrFailAsync(
        string repository,
        string login,
        string roleName,
        string roleValue,
        CancellationToken cancellationToken
    )
    {
        string action = $"add {login} to the Workflow board of {repository}";

        try
        {
            string userId = await this.ReadUserIdAsync(login: login, cancellationToken: cancellationToken);
            CollaboratorInput collaborator = new(UserId: userId, Role: roleValue);
            WorkflowProject project = await this.UpdateCollaboratorAsync(
                repository: repository,
                collaborator: collaborator,
                cancellationToken: cancellationToken
            );

            return new(Repository: repository, ProjectNumber: project.Number, Login: login, Role: roleName);
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw Failure(repository: repository, action: action, exception: exception);
        }
    }

    private async ValueTask<string> ReadUserIdAsync(string login, CancellationToken cancellationToken)
    {
        try
        {
            UserIdQueryVariables variables = new(login);
            JsonTypeInfo<UserIdQueryVariables> variablesTypeInfo = GitHubJsonContext.Default.UserIdQueryVariables;
            JsonTypeInfo<UserIdQueryData> dataTypeInfo = GitHubJsonContext.Default.UserIdQueryData;

            UserIdQueryData data = await this._graphQlClient.ExecuteAsync(
                query: USER_ID_QUERY,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );

            GraphQlNode user = data.User ?? throw UserNotFound(login: login, innerException: null);

            return BoardMutations.IsNodeId(user.Id)
                ? user.Id
                : throw new GitHubInvalidResponseException("GitHub returned an invalid user id");
        }
        catch (GitHubGraphQlException exception) when (BoardGraphQlErrors.IsUserNotFound(exception))
        {
            throw UserNotFound(login: login, innerException: exception);
        }
    }

    private async ValueTask<WorkflowProject> UpdateCollaboratorAsync(
        string repository,
        CollaboratorInput collaborator,
        CancellationToken cancellationToken
    )
    {
        WorkflowProject project = await this._boardResolver.ResolveAsync(
            repository: repository,
            cancellationToken: cancellationToken
        );

        try
        {
            await this.UpdateCollaboratorsAsync(
                project: project,
                collaborator: collaborator,
                cancellationToken: cancellationToken
            );

            return project;
        }
        catch (GitHubGraphQlException exception) when (BoardGraphQlErrors.IsStale(exception))
        {
            // The cached board was deleted or replaced, so it is looked up again once; a further failure is reported
            this._boardResolver.Invalidate(repository);
        }

        project = await this._boardResolver.ResolveAsync(repository: repository, cancellationToken: cancellationToken);

        await this.UpdateCollaboratorsAsync(
            project: project,
            collaborator: collaborator,
            cancellationToken: cancellationToken
        );

        return project;
    }

    private async ValueTask UpdateCollaboratorsAsync(
        WorkflowProject project,
        CollaboratorInput collaborator,
        CancellationToken cancellationToken
    )
    {
        UpdateCollaboratorsMutationVariables variables = new(
            Project: project.ProjectNodeId,
            Collaborators: [collaborator]
        );
        JsonTypeInfo<UpdateCollaboratorsMutationVariables> variablesTypeInfo = GitHubJsonContext
            .Default
            .UpdateCollaboratorsMutationVariables;
        JsonTypeInfo<UpdateCollaboratorsMutationData> dataTypeInfo = GitHubJsonContext
            .Default
            .UpdateCollaboratorsMutationData;

        UpdateCollaboratorsMutationData data = await this._graphQlClient.ExecuteAsync(
            query: UPDATE_COLLABORATORS,
            variables: variables,
            variablesTypeInfo: variablesTypeInfo,
            dataTypeInfo: dataTypeInfo,
            cancellationToken: cancellationToken
        );

        if (data.UpdateProjectV2Collaborators is null)
        {
            throw new GitHubInvalidResponseException("the updated collaborators were missing");
        }
    }

    private async ValueTask<RepoProjectsEnableResult> EnableOrFailAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        string action = $"enable Projects on {repository}";
        (string owner, string name) = Split(repository);

        try
        {
            // The repository id is read on every call rather than cached, so a recreated repository is never missed
            RepositoryIdsQueryVariables variables = new(Owner: owner, Name: name);
            JsonTypeInfo<RepositoryIdsQueryVariables> variablesTypeInfo = GitHubJsonContext
                .Default
                .RepositoryIdsQueryVariables;
            JsonTypeInfo<ProjectsEnableQueryData> dataTypeInfo = GitHubJsonContext.Default.ProjectsEnableQueryData;

            ProjectsEnableQueryData current = await this._graphQlClient.ExecuteAsync(
                query: PROJECTS_ENABLED_QUERY,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );

            ProjectsEnableRepository found = current.Repository
                ?? throw RepositoryNotFound(repository, innerException: null);

            if (found.HasProjectsEnabled == true)
            {
                return new(Repository: repository, Enabled: true, Changed: false);
            }

            await this.EnableAsync(found: found, cancellationToken: cancellationToken);

            return new(Repository: repository, Enabled: true, Changed: true);
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw Failure(repository: repository, action: action, exception: exception);
        }
    }

    private async ValueTask EnableAsync(ProjectsEnableRepository found, CancellationToken cancellationToken)
    {
        string repositoryId = BoardMutations.IsNodeId(found.Id)
            ? found.Id
            : throw new GitHubInvalidResponseException("GitHub returned an invalid repository id");

        UpdateRepositoryMutationVariables variables = new(repositoryId);
        JsonTypeInfo<UpdateRepositoryMutationVariables> variablesTypeInfo = GitHubJsonContext
            .Default
            .UpdateRepositoryMutationVariables;
        JsonTypeInfo<UpdateRepositoryMutationData> dataTypeInfo = GitHubJsonContext
            .Default
            .UpdateRepositoryMutationData;

        UpdateRepositoryMutationData data = await this._graphQlClient.ExecuteAsync(
            query: ENABLE_PROJECTS,
            variables: variables,
            variablesTypeInfo: variablesTypeInfo,
            dataTypeInfo: dataTypeInfo,
            cancellationToken: cancellationToken
        );

        if (data.UpdateRepository?.Repository?.HasProjectsEnabled != true)
        {
            throw new GitHubInvalidResponseException("GitHub did not confirm Projects is enabled");
        }
    }

    private static WorkflowProjectCreateResult Created(string repository, WorkflowProject project, bool created)
    {
        return new(
            Repository: repository,
            Owner: project.Owner,
            Number: project.Number,
            NodeId: project.ProjectNodeId,
            Created: created
        );
    }

    private static (string Name, string Value) ValidRole(string role)
    {
        string trimmed = role?.Trim() ?? string.Empty;

        foreach ((string name, string value) in Roles)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(x: name, y: trimmed))
            {
                return (name, value);
            }
        }

        throw ParameterValidationException.For(parameterName: nameof(role), rule: "must be Reader or Writer");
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

    private static bool IsProjectNotFound(GitHubGraphQlException exception)
    {
        return exception.Errors.Any(error =>
            error.Contains(value: PROJECT_NOT_FOUND, comparisonType: StringComparison.Ordinal)
        );
    }

    // Each message is fixed text or validated caller input; the upstream detail stays in the inner exception
    private static Exception Failure(string repository, string action, Exception exception)
    {
        if (exception is GitHubGraphQlException graphQl)
        {
            if (BoardGraphQlErrors.IsRepositoryNotFound(graphQl))
            {
                return RepositoryNotFound(repository: repository, innerException: exception);
            }

            if (BoardGraphQlErrors.IsRefused(graphQl))
            {
                return new WorkflowBoardPermissionException(
                    message: $"GitHub refused the caller's token permission to {action}",
                    innerException: exception
                );
            }
        }

        return new WorkflowProjectAdminFailedException(message: $"could not {action}", innerException: exception);
    }

    private static RepositoryNotFoundException RepositoryNotFound(string repository, Exception? innerException)
    {
        return new(
            message: $"the repository {repository} was not found, or the caller cannot see it",
            innerException: innerException
        );
    }

    private static WorkflowProjectNotFoundException ProjectNotFound(
        string repository,
        int number,
        Exception? innerException
    )
    {
        return new(
            message: $"project {Text(number)} of the owner of {repository} was not found, or the caller cannot see it",
            innerException: innerException
        );
    }

    private static GitHubUserNotFoundException UserNotFound(string login, Exception? innerException)
    {
        return new(
            message: $"no GitHub user has the login {login}, or the caller cannot see it",
            innerException: innerException
        );
    }

    private static string Text(int number)
    {
        return number.ToString(CultureInfo.InvariantCulture);
    }
}
