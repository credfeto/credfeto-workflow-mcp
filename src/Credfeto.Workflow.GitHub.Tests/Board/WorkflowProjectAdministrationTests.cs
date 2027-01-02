using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Board.Administration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Board;

public sealed class WorkflowProjectAdministrationTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string REPOSITORY_ID = "R_kgDOA";
    private const string USER_ID = "U_kgDOA";
    private const string FORBIDDEN_MESSAGE = "Resource not accessible by integration";

    private static readonly WorkflowProject Project = new(ProjectNodeId: "PVT_a", Number: 1, Owner: "credfeto");
    private static readonly WorkflowProject FreshProject = new(ProjectNodeId: "PVT_b", Number: 2, Owner: "credfeto");

    private readonly IBoardFallbackWriter _boardFallbackWriter;
    private readonly IWorkflowBoardResolver _boardResolver;

    public WorkflowProjectAdministrationTests()
    {
        this._boardResolver = GetSubstitute<IWorkflowBoardResolver>();
        this._boardFallbackWriter = GetSubstitute<IBoardFallbackWriter>();
    }

    [Fact]
    public async Task ALinkedBoardIsReturnedWithoutCreatingOneAsync()
    {
        this.ResolvesTo(Project);
        using RecordingHttpMessageHandler upstream = NoRequests();

        WorkflowProjectCreateResult result = await this.CreateAdministration(upstream)
            .CreateAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());

        Assert.Equal(
            expected: new WorkflowProjectCreateResult(
                Repository: REPOSITORY,
                Owner: "credfeto",
                Number: 1,
                NodeId: "PVT_a",
                Created: false
            ),
            actual: result
        );
        await this.AssertNotProvisionedAsync();
    }

    [Fact]
    public async Task AStaleCachedBoardIsDroppedBeforeLookingForTheBoardAsync()
    {
        this.ResolvesTo(Project);
        using RecordingHttpMessageHandler upstream = NoRequests();

        _ = await this.CreateAdministration(upstream)
            .CreateAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());

        Received.InOrder(() =>
        {
            this._boardResolver.Invalidate(REPOSITORY);
            _ = this
                ._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
                .AsTask();
        });
    }

    [Fact]
    public async Task AMissingBoardIsCreatedByTheProvisionerAsync()
    {
        this._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(new WorkflowBoardNotFoundException("no project titled Workflow is linked to " + REPOSITORY));
        this._boardFallbackWriter.EnsureBoardAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(new EnsuredWorkflowBoard(Project: FreshProject, Created: true));
        using RecordingHttpMessageHandler upstream = NoRequests();

        WorkflowProjectCreateResult result = await this.CreateAdministration(upstream)
            .CreateAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());

        Assert.True(result.Created, userMessage: "the board was created");
        Assert.Equal(expected: 2, actual: result.Number);
        Assert.Equal(expected: "PVT_b", actual: result.NodeId);
    }

    [Fact]
    public async Task ABoardTheCallerIsRefusedIsLookedForWithTheBoardTokenAsync()
    {
        this._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(
                new WorkflowBoardInvalidException(
                    message: "could not read the projects of " + REPOSITORY,
                    innerException: new GitHubGraphQlException("refused") { ErrorTypes = ["FORBIDDEN"] }
                )
            );
        this._boardFallbackWriter.EnsureBoardAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(new EnsuredWorkflowBoard(Project: Project, Created: false));
        using RecordingHttpMessageHandler upstream = NoRequests();

        WorkflowProjectCreateResult result = await this.CreateAdministration(upstream)
            .CreateAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());

        Assert.False(result.Created, userMessage: "the board already existed");
    }

    [Fact]
    public async Task AnotherBoardFailureIsNotHiddenByProvisioningAsync()
    {
        WorkflowBoardAmbiguousException failure = new("more than one project titled Workflow is linked");
        this._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
        using RecordingHttpMessageHandler upstream = NoRequests();

        WorkflowBoardAmbiguousException exception = await Assert.ThrowsAsync<WorkflowBoardAmbiguousException>(() =>
            this.CreateAdministration(upstream)
                .CreateAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken())
                .AsTask()
        );

        Assert.Same(expected: failure, actual: exception);
        await this.AssertNotProvisionedAsync();
    }

    [Fact]
    public async Task NoBoardTokenToCreateTheBoardIsReportedAsync()
    {
        this._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(new WorkflowBoardNotFoundException("no project titled Workflow is linked to " + REPOSITORY));
        this._boardFallbackWriter.EnsureBoardAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new BoardTokenMissingException());
        using RecordingHttpMessageHandler upstream = NoRequests();

        WorkflowProjectAdminFailedException exception = await Assert.ThrowsAsync<WorkflowProjectAdminFailedException>(
            () =>
                this.CreateAdministration(upstream)
                    .CreateAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken())
                    .AsTask()
        );

        Assert.Equal(
            expected: "no Workflow board the caller can see is linked to "
                + REPOSITORY
                + ", and the server has no board token to create one",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AnInvalidRepositoryIsRefusedBeforeAnyRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = NoRequests();
        WorkflowProjectAdministration administration = this.CreateAdministration(upstream);

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            ConsumeAsync(administration.CreateAsync(repository: "nope", cancellationToken: this.CancellationToken()))
        );
        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            ConsumeAsync(
                administration.LinkAsync(repository: "nope", project: 1, cancellationToken: this.CancellationToken())
            )
        );
        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            ConsumeAsync(
                administration.LinkAsync(
                    repository: REPOSITORY,
                    project: 0,
                    cancellationToken: this.CancellationToken()
                )
            )
        );
        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            ConsumeAsync(
                administration.EnableProjectsAsync(repository: "nope", cancellationToken: this.CancellationToken())
            )
        );
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AProjectIsLinkedAndTheCachedBoardDroppedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index => index == 0 ? LinkTarget() : Linked());

        WorkflowProjectLinkResult result = await this.LinkAsync(upstream);

        Assert.Equal(
            expected: new WorkflowProjectLinkResult(
                Repository: REPOSITORY,
                Owner: "credfeto",
                Number: 7,
                NodeId: "PVT_l"
            ),
            actual: result
        );
        Assert.Equal(expected: 7, actual: Variables(upstream: upstream, index: 0).GetProperty("n").GetInt32());
        Assert.Equal(expected: "PVT_l", actual: Variables(upstream: upstream, index: 1).GetProperty("p").GetString());
        Assert.Equal(
            expected: REPOSITORY_ID,
            actual: Variables(upstream: upstream, index: 1).GetProperty("r").GetString()
        );
        this._boardResolver.Received(1).Invalidate(REPOSITORY);
    }

    [Fact]
    public async Task AnUnknownProjectIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Error(message: "Could not resolve to a ProjectV2 with the number 7.", type: "NOT_FOUND")
        );

        WorkflowProjectNotFoundException exception = await Assert.ThrowsAsync<WorkflowProjectNotFoundException>(() =>
            this.LinkAsync(upstream)
        );

        Assert.Equal(
            expected: "project 7 of the owner of " + REPOSITORY + " was not found, or the caller cannot see it",
            actual: exception.Message
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AProjectMissingFromTheAnswerIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Responses.Json("{\"data\":{\"repository\":{\"id\":\"" + REPOSITORY_ID + "\",\"owner\":{}}}}")
        );

        _ = await Assert.ThrowsAsync<WorkflowProjectNotFoundException>(() => this.LinkAsync(upstream));
    }

    [Fact]
    public async Task LinkingToAnUnknownRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => RepositoryError());

        _ = await Assert.ThrowsAsync<RepositoryNotFoundException>(() => this.LinkAsync(upstream));
        this._boardResolver.Received(1).Invalidate(REPOSITORY);
    }

    [Fact]
    public async Task ARefusedLinkIsAPermissionFailureAndStillDropsTheCachedBoardAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? LinkTarget() : Error(message: FORBIDDEN_MESSAGE, type: "FORBIDDEN")
        );

        WorkflowBoardPermissionException exception = await Assert.ThrowsAsync<WorkflowBoardPermissionException>(() =>
            this.LinkAsync(upstream)
        );

        Assert.Equal(
            expected: "GitHub refused the caller's token permission to link project 7 to " + REPOSITORY,
            actual: exception.Message
        );
        this._boardResolver.Received(1).Invalidate(REPOSITORY);
    }

    [Fact]
    public async Task AnUnconfirmedLinkIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? LinkTarget() : Responses.Json("""{"data":{"linkProjectV2ToRepository":null}}""")
        );

        WorkflowProjectAdminFailedException exception = await Assert.ThrowsAsync<WorkflowProjectAdminFailedException>(
            () =>
                this.LinkAsync(upstream)
        );

        Assert.Equal(expected: "could not link project 7 to " + REPOSITORY, actual: exception.Message);
    }

    [Theory]
    [InlineData("Writer", "WRITER", "Writer")]
    [InlineData(" reader ", "READER", "Reader")]
    public async Task ACollaboratorIsAddedToTheBoardAsync(string role, string expectedRole, string expectedName)
    {
        this.ResolvesTo(Project);
        using RecordingHttpMessageHandler upstream = new(index => index == 0 ? User() : CollaboratorsUpdated());

        WorkflowProjectInviteResult result = await this.InviteAsync(upstream: upstream, role: role);

        Assert.Equal(
            expected: new WorkflowProjectInviteResult(
                Repository: REPOSITORY,
                ProjectNumber: 1,
                Login: "octocat",
                Role: expectedName
            ),
            actual: result
        );
        JsonElement collaborator = Variables(upstream: upstream, index: 1).GetProperty("c")[0];
        Assert.Equal(expected: USER_ID, actual: collaborator.GetProperty("userId").GetString());
        Assert.Equal(expected: expectedRole, actual: collaborator.GetProperty("role").GetString());
        Assert.Equal(expected: "PVT_a", actual: Variables(upstream: upstream, index: 1).GetProperty("p").GetString());
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Owner")]
    [InlineData("")]
    public async Task AnyOtherRoleIsRefusedBeforeAnyRequestAsync(string role)
    {
        using RecordingHttpMessageHandler upstream = NoRequests();

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.InviteAsync(upstream: upstream, role: role)
        );
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AnUnknownUserIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            Error(message: "Could not resolve to a User with the login of 'octocat'.", type: "NOT_FOUND")
        );

        GitHubUserNotFoundException exception = await Assert.ThrowsAsync<GitHubUserNotFoundException>(() =>
            this.InviteAsync(upstream: upstream, role: "Writer")
        );

        Assert.Equal(
            expected: "no GitHub user has the login octocat, or the caller cannot see it",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AMissingUserIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json("""{"data":{"user":null}}"""));

        _ = await Assert.ThrowsAsync<GitHubUserNotFoundException>(() =>
            this.InviteAsync(upstream: upstream, role: "Writer")
        );
    }

    [Fact]
    public async Task AStaleCachedBoardIsResolvedAgainBeforeAddingTheCollaboratorAsync()
    {
        this._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(Project, FreshProject);
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => User(),
                1 => Error(message: "Could not resolve to a node with the global id of 'PVT_a'", type: "NOT_FOUND"),
                2 => CollaboratorsUpdated(),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );

        WorkflowProjectInviteResult result = await this.InviteAsync(upstream: upstream, role: "Writer");

        Assert.Equal(expected: 2, actual: result.ProjectNumber);
        Assert.Equal(expected: "PVT_b", actual: Variables(upstream: upstream, index: 2).GetProperty("p").GetString());
        this._boardResolver.Received(1).Invalidate(REPOSITORY);
    }

    [Fact]
    public async Task ARefusedCollaboratorChangeIsAPermissionFailureAsync()
    {
        this.ResolvesTo(Project);
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? User() : Error(message: FORBIDDEN_MESSAGE, type: "FORBIDDEN")
        );

        WorkflowBoardPermissionException exception = await Assert.ThrowsAsync<WorkflowBoardPermissionException>(() =>
            this.InviteAsync(upstream: upstream, role: "Writer")
        );

        Assert.Equal(
            expected: "GitHub refused the caller's token permission to add octocat to the Workflow board of "
                + REPOSITORY,
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AnUnconfirmedCollaboratorChangeIsAFailureAsync()
    {
        this.ResolvesTo(Project);
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? User() : Responses.Json("""{"data":{"updateProjectV2Collaborators":null}}""")
        );

        _ = await Assert.ThrowsAsync<WorkflowProjectAdminFailedException>(() =>
            this.InviteAsync(upstream: upstream, role: "Writer")
        );
    }

    [Fact]
    public async Task ProjectsAlreadyEnabledIsLeftAloneAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => ProjectsEnabled(enabled: true));

        RepoProjectsEnableResult result = await this.EnableAsync(upstream);

        Assert.Equal(
            expected: new RepoProjectsEnableResult(Repository: REPOSITORY, Enabled: true, Changed: false),
            actual: result
        );
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ProjectsAreEnabledWhenOffAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsEnabled(enabled: false) : RepositoryUpdated(enabled: true)
        );

        RepoProjectsEnableResult result = await this.EnableAsync(upstream);

        Assert.Equal(
            expected: new RepoProjectsEnableResult(Repository: REPOSITORY, Enabled: true, Changed: true),
            actual: result
        );
        Assert.Equal(
            expected: REPOSITORY_ID,
            actual: Variables(upstream: upstream, index: 1).GetProperty("r").GetString()
        );
    }

    [Fact]
    public async Task TheRepositoryIdIsReadAfreshOnEveryCallSoAStaleOneIsNeverUsedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => ProjectsEnabled(enabled: false),
                1 => RepositoryUpdated(enabled: true),
                2 => ProjectsEnabled(enabled: false, id: "R_recreated"),
                3 => RepositoryUpdated(enabled: true),
                _ => throw new InvalidOperationException("Unexpected request"),
            }
        );
        WorkflowProjectAdministration administration = this.CreateAdministration(upstream);

        _ = await administration.EnableProjectsAsync(
            repository: REPOSITORY,
            cancellationToken: this.CancellationToken()
        );
        _ = await administration.EnableProjectsAsync(
            repository: REPOSITORY,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: "R_recreated",
            actual: Variables(upstream: upstream, index: 3).GetProperty("r").GetString()
        );
    }

    [Fact]
    public async Task EnablingProjectsOnAnUnknownRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json("""{"data":{"repository":null}}"""));

        _ = await Assert.ThrowsAsync<RepositoryNotFoundException>(() => this.EnableAsync(upstream));
    }

    [Fact]
    public async Task EnablingProjectsOnAnUnknownRepositoryByErrorIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => RepositoryError());

        _ = await Assert.ThrowsAsync<RepositoryNotFoundException>(() => this.EnableAsync(upstream));
    }

    [Theory]
    [InlineData("FORBIDDEN")]
    [InlineData("INSUFFICIENT_SCOPES")]
    public async Task ARefusedEnableIsAPermissionFailureAsync(string type)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsEnabled(enabled: false) : Error(message: FORBIDDEN_MESSAGE, type: type)
        );

        WorkflowBoardPermissionException exception = await Assert.ThrowsAsync<WorkflowBoardPermissionException>(() =>
            this.EnableAsync(upstream)
        );

        Assert.Equal(
            expected: "GitHub refused the caller's token permission to enable Projects on " + REPOSITORY,
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task AnUnconfirmedEnableIsAFailureAsync(bool? enabled)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? ProjectsEnabled(enabled: false) : RepositoryUpdated(enabled: enabled)
        );

        WorkflowProjectAdminFailedException exception = await Assert.ThrowsAsync<WorkflowProjectAdminFailedException>(
            () =>
                this.EnableAsync(upstream)
        );

        Assert.Equal(expected: "could not enable Projects on " + REPOSITORY, actual: exception.Message);
    }

    [Fact]
    public async Task AnInvalidRepositoryIdIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => ProjectsEnabled(enabled: false, id: "bad id"));

        _ = await Assert.ThrowsAsync<WorkflowProjectAdminFailedException>(() => this.EnableAsync(upstream));
        _ = Assert.Single(upstream.Requests);
    }

    private static async Task ConsumeAsync<T>(ValueTask<T> task)
    {
        _ = await task;
    }

    private void ResolvesTo(WorkflowProject project)
    {
        this._boardResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(project);
    }

    private async Task AssertNotProvisionedAsync()
    {
        _ = await this
            ._boardFallbackWriter.DidNotReceiveWithAnyArgs()
            .EnsureBoardAsync(repository: default!, cancellationToken: this.CancellationToken());
    }

    private async Task<WorkflowProjectLinkResult> LinkAsync(RecordingHttpMessageHandler upstream)
    {
        return await this.CreateAdministration(upstream)
            .LinkAsync(repository: REPOSITORY, project: 7, cancellationToken: this.CancellationToken());
    }

    private async Task<WorkflowProjectInviteResult> InviteAsync(RecordingHttpMessageHandler upstream, string role)
    {
        return await this.CreateAdministration(upstream)
            .InviteCollaboratorAsync(
                repository: REPOSITORY,
                login: "octocat",
                role: role,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<RepoProjectsEnableResult> EnableAsync(RecordingHttpMessageHandler upstream)
    {
        return await this.CreateAdministration(upstream)
            .EnableProjectsAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());
    }

    private WorkflowProjectAdministration CreateAdministration(HttpMessageHandler upstream)
    {
        return new(
            graphQlClient: new GitHubGraphQlClient(
                httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
                options: GitHubOptionsWith(),
                logger: this.GetTypedLogger<GitHubGraphQlClient>()
            ),
            boardResolver: this._boardResolver,
            boardFallbackWriter: this._boardFallbackWriter
        );
    }

    private static RecordingHttpMessageHandler NoRequests()
    {
        return new(_ => throw new InvalidOperationException("no request"));
    }

    private static JsonElement Variables(RecordingHttpMessageHandler upstream, int index)
    {
        using JsonDocument body = JsonDocument.Parse(upstream.Requests[index].Body ?? string.Empty);

        return body.RootElement.GetProperty("variables").Clone();
    }

    private static HttpResponseMessage LinkTarget()
    {
        return Responses.Json(
            "{\"data\":{\"repository\":{\"id\":\""
                + REPOSITORY_ID
                + "\",\"owner\":{\"projectV2\":{\"id\":\"PVT_l\",\"number\":7,\"title\":\"Other\",\"closed\":false,\"resourcePath\":\"/users/credfeto/projects/7\"}}}}}"
        );
    }

    private static HttpResponseMessage Linked()
    {
        return Responses.Json(
            "{\"data\":{\"linkProjectV2ToRepository\":{\"repository\":{\"id\":\"" + REPOSITORY_ID + "\"}}}}"
        );
    }

    private static HttpResponseMessage User()
    {
        return Responses.Json("{\"data\":{\"user\":{\"id\":\"" + USER_ID + "\"}}}");
    }

    private static HttpResponseMessage CollaboratorsUpdated()
    {
        return Responses.Json("""{"data":{"updateProjectV2Collaborators":{"clientMutationId":null}}}""");
    }

    private static HttpResponseMessage ProjectsEnabled(bool enabled, string id = REPOSITORY_ID)
    {
        return Responses.Json(
            "{\"data\":{\"repository\":{\"id\":\""
                + id
                + "\",\"hasProjectsEnabled\":"
                + (enabled ? "true" : "false")
                + "}}}"
        );
    }

    private static HttpResponseMessage RepositoryUpdated(bool? enabled)
    {
        string value = enabled switch
        {
            true => "true",
            false => "false",
            null => "null",
        };

        return Responses.Json(
            "{\"data\":{\"updateRepository\":{\"repository\":{\"id\":\""
                + REPOSITORY_ID
                + "\",\"hasProjectsEnabled\":"
                + value
                + "}}}}"
        );
    }

    private static HttpResponseMessage RepositoryError()
    {
        return Error(
            message: "Could not resolve to a Repository with the name 'credfeto/credfeto-workflow-mcp'.",
            type: "NOT_FOUND"
        );
    }

    private static HttpResponseMessage Error(string message, string type)
    {
        return Responses.Json(
            "{\"errors\":[{\"type\":\"" + type + "\",\"message\":\"" + message + "\"}],\"data\":null}"
        );
    }
}
