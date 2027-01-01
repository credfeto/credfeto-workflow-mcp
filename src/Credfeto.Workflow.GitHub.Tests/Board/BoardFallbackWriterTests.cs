using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Board;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Board;

public sealed class BoardFallbackWriterTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string PROJECT_ID = "PVT_kwDOA";
    private const string FIELD_ID = "PVTSSF_status";
    private const string NOT_STARTED_OPTION_ID = "opt_not_started";
    private const string CONTENT_ID = "I_kwDOABCDEF";
    private const string ITEM_ID = "PVTI_lADOA";
    private const string ISSUE_URL = "https://github.com/" + REPOSITORY + "/issues/42";
    private const string COULD_NOT_ADD =
        "could not add " + ISSUE_URL + " to the Workflow board as Not Started with the board token";

    private const string PROJECTS =
        """{"data":{"repository":{"projectsV2":{"nodes":[{"id":"PVT_kwDOA","number":7,"title":"Workflow","closed":false,"resourcePath":"/users/credfeto/projects/7"}],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}""";

    private const string STATUS_FIELDS =
        """{"data":{"node":{"fields":{"nodes":[{"id":"PVTSSF_status","name":"Status","options":[{"id":"opt_dev","name":"Development"},{"id":"opt_not_started","name":"Not Started"},{"id":"opt_review","name":"AI Review"},{"id":"opt_complete","name":"Complete"}]}]}}}}""";

    private const string STATUS_FIELDS_WITHOUT_NOT_STARTED =
        """{"data":{"node":{"fields":{"nodes":[{"id":"PVTSSF_status","name":"Status","options":[{"id":"opt_dev","name":"Development"},{"id":"opt_complete","name":"Complete"}]}]}}}}""";

    private const string ADDED = """{"data":{"addProjectV2ItemById":{"item":{"id":"PVTI_lADOA"}}}}""";

    private const string UPDATED =
        """{"data":{"updateProjectV2ItemFieldValue":{"projectV2Item":{"id":"PVTI_lADOA"}}}}""";

    private const string FORBIDDEN =
        """{"errors":[{"type":"FORBIDDEN","message":"Resource not accessible by integration"}],"data":null}""";

    private const string NO_PROJECTS =
        """{"data":{"repository":{"projectsV2":{"nodes":[],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}""";

    private const string WRITER = "steward";

    private const string REPOSITORY_IDS = """{"data":{"repository":{"id":"R_x","owner":{"id":"U_x"}}}}""";

    private const string CREATED =
        """{"data":{"createProjectV2":{"projectV2":{"id":"PVT_kwDOA","number":7,"resourcePath":"/users/credfeto/projects/7"}}}}""";

    private const string SETUP =
        """{"data":{"node":{"fields":{"nodes":[{},{"id":"PVTSSF_status","name":"Status","options":[{"id":"o1","name":"Todo","color":"GRAY","description":""},{"id":"o2","name":"In Progress","color":"YELLOW","description":""},{"id":"o3","name":"Done","color":"PURPLE","description":""}]}]},"workflows":{"nodes":[{"id":"W_1","name":"Pull request linked to issue","enabled":true},{"id":"W_2","name":"Item closed","enabled":true},{"id":"W_3","name":"Pull request linked to issue","enabled":false}]}}}}""";

    private const string SETUP_WITH_EXTRA_OPTIONS =
        """{"data":{"node":{"fields":{"nodes":[{"id":"PVTSSF_status","name":"Status","options":[{"id":"o1","name":"Todo","color":"GRAY","description":""},{"id":"o2","name":"In Progress","color":"YELLOW","description":""},{"id":"o_dev","name":"Development","color":"PURPLE","description":""},{"id":"o4","name":"Blocked","color":"BLUE","description":"waiting"},{"id":"o5","name":"Parked"}]}]},"workflows":{"nodes":[{"id":"W_1","name":"Pull request linked to issue","enabled":true}]}}}}""";

    private const string FIELD_UPDATED =
        """{"data":{"updateProjectV2Field":{"projectV2Field":{"id":"PVTSSF_status"}}}}""";

    private const string WORKFLOW_DELETED = """{"data":{"deleteProjectV2Workflow":{"deletedWorkflowId":"W_1"}}}""";

    private const string PROJECT_UPDATED = """{"data":{"updateProjectV2":{"projectV2":{"id":"PVT_kwDOA"}}}}""";

    private const string USER = """{"data":{"user":{"id":"U_w"}}}""";

    private const string COLLABORATORS_UPDATED =
        """{"data":{"updateProjectV2Collaborators":{"clientMutationId":null}}}""";

    private static readonly Uri IssueUrl = new(ISSUE_URL);

    private readonly IWorkflowBoardResolver _callerResolver;

    public BoardFallbackWriterTests()
    {
        // By default the caller's token cannot see a board either, so a missing board is created
        this._callerResolver = GetSubstitute<IWorkflowBoardResolver>();
        this._callerResolver.ResolveAsync(
                repository: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new WorkflowBoardNotFoundException("no Workflow board"));
    }

    [Fact]
    public async Task AddsTheItemAndSetsItToNotStartedOnlyAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index => Success(index));

        await this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID);

        Assert.Equal(expected: 4, actual: upstream.Requests.Count);
        AssertQueryContains(request: upstream.Requests[0], expected: "projectsV2");
        AssertQueryContains(request: upstream.Requests[1], expected: "fields");
        AssertQueryContains(request: upstream.Requests[2], expected: "addProjectV2ItemById");
        AssertQueryContains(request: upstream.Requests[3], expected: "updateProjectV2ItemFieldValue");

        JsonElement add = Variables(upstream.Requests[2]);
        Assert.Equal(expected: PROJECT_ID, actual: add.GetProperty("p").GetString());
        Assert.Equal(expected: CONTENT_ID, actual: add.GetProperty("c").GetString());

        JsonElement update = Variables(upstream.Requests[3]);
        Assert.Equal(expected: PROJECT_ID, actual: update.GetProperty("p").GetString());
        Assert.Equal(expected: ITEM_ID, actual: update.GetProperty("i").GetString());
        Assert.Equal(expected: FIELD_ID, actual: update.GetProperty("f").GetString());
        Assert.Equal(expected: NOT_STARTED_OPTION_ID, actual: update.GetProperty("o").GetString());
    }

    [Fact]
    public async Task CheckOnlyReadsTheProjectAndItsStatusFieldAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index => Success(index));

        await this.CreateWriter(upstream)
            .CheckNotStartedAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        AssertQueryContains(request: upstream.Requests[0], expected: "projectsV2");
        AssertQueryContains(request: upstream.Requests[1], expected: "fields");
        Assert.All(collection: upstream.Requests, action: static request => AssertIsNotAMutation(request));
    }

    [Fact]
    public async Task CheckFailsWhenTheBoardHasNoNotStartedStatusAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 0 ? Responses.Json(PROJECTS) : Responses.Json(STATUS_FIELDS_WITHOUT_NOT_STARTED)
        );

        _ = await Assert.ThrowsAsync<StatusOptionMissingException>(() =>
            this.CreateWriter(upstream)
                .CheckNotStartedAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken())
                .AsTask()
        );

        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task CheckLeavesAMissingBoardToBeCreatedWhenTheItemIsAddedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index => Provisioning(index));

        await this.CreateWriter(upstream: upstream, writers: [WRITER])
            .CheckNotStartedAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());

        RecordedRequest request = Assert.Single(upstream.Requests);
        AssertQueryContains(request: request, expected: "projectsV2");
        AssertIsNotAMutation(request);
    }

    [Fact]
    public async Task AddCreatesAndSetsUpAMissingBoardThenAddsTheItemAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index => Provisioning(index));

        await this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: [WRITER]);

        Assert.Equal(expected: 13, actual: upstream.Requests.Count);
        AssertQueryContains(request: upstream.Requests[0], expected: "projectsV2");
        AssertQueryContains(request: upstream.Requests[1], expected: "projectsV2");

        JsonElement ids = Variables(upstream.Requests[2]);
        Assert.Equal(expected: "credfeto", actual: ids.GetProperty("o").GetString());
        Assert.Equal(expected: "credfeto-workflow-mcp", actual: ids.GetProperty("r").GetString());

        AssertQueryContains(request: upstream.Requests[3], expected: "createProjectV2");
        JsonElement create = Variables(upstream.Requests[3]);
        Assert.Equal(expected: "U_x", actual: create.GetProperty("ownerId").GetString());
        Assert.Equal(expected: "Workflow", actual: create.GetProperty("title").GetString());
        Assert.Equal(expected: "R_x", actual: create.GetProperty("repoId").GetString());

        Assert.Equal(expected: PROJECT_ID, actual: Variables(upstream.Requests[4]).GetProperty("p").GetString());

        AssertQueryContains(request: upstream.Requests[5], expected: "updateProjectV2Field");
        AssertStatusOptions(Variables(upstream.Requests[5]));

        AssertQueryContains(request: upstream.Requests[6], expected: "deleteProjectV2Workflow");
        Assert.Equal(expected: "W_1", actual: Variables(upstream.Requests[6]).GetProperty("w").GetString());

        AssertQueryContains(request: upstream.Requests[7], expected: "updateProjectV2(");
        JsonElement description = Variables(upstream.Requests[7]);
        Assert.Equal(expected: PROJECT_ID, actual: description.GetProperty("p").GetString());
        Assert.Equal(expected: "Workflow for " + REPOSITORY, actual: description.GetProperty("d").GetString());

        Assert.Equal(expected: WRITER, actual: Variables(upstream.Requests[8]).GetProperty("l").GetString());

        AssertQueryContains(request: upstream.Requests[9], expected: "updateProjectV2Collaborators");
        JsonElement collaborators = Variables(upstream.Requests[9]);
        Assert.Equal(expected: PROJECT_ID, actual: collaborators.GetProperty("p").GetString());
        JsonElement collaborator = Assert.Single(collaborators.GetProperty("c").EnumerateArray());
        Assert.Equal(expected: "U_w", actual: collaborator.GetProperty("userId").GetString());
        Assert.Equal(expected: "WRITER", actual: collaborator.GetProperty("role").GetString());

        AssertQueryContains(request: upstream.Requests[10], expected: "fields");
        AssertIsNotAMutation(upstream.Requests[10]);

        AssertQueryContains(request: upstream.Requests[11], expected: "addProjectV2ItemById");
        Assert.Equal(expected: PROJECT_ID, actual: Variables(upstream.Requests[11]).GetProperty("p").GetString());
        AssertQueryContains(request: upstream.Requests[12], expected: "updateProjectV2ItemFieldValue");
    }

    [Fact]
    public async Task ABoardTheCallerCanSeeIsUsedRatherThanCreatedAsync()
    {
        this._callerResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(new WorkflowProject(ProjectNodeId: PROJECT_ID, Number: 7, Owner: "credfeto"));
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json(NO_PROJECTS),
                1 => Responses.Json(STATUS_FIELDS),
                2 => Responses.Json(ADDED),
                _ => Responses.Json(UPDATED),
            }
        );

        await this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: [WRITER]);

        Assert.Equal(expected: 4, actual: upstream.Requests.Count);
        AssertIsNotAMutation(upstream.Requests[0]);
        AssertIsNotAMutation(upstream.Requests[1]);
        AssertQueryContains(request: upstream.Requests[2], expected: "addProjectV2ItemById");
        AssertNeverCreated(upstream);
    }

    [Fact]
    public async Task ABoardTheCallerCannotReadIsLookedForWithTheBoardTokenAsync()
    {
        this._callerResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubGraphQlException("forbidden") { ErrorTypes = ["FORBIDDEN"] });
        using RecordingHttpMessageHandler upstream = new(static index => Provisioning(index));

        await this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: [WRITER]);

        Assert.Equal(expected: 13, actual: upstream.Requests.Count);
        AssertQueryContains(request: upstream.Requests[3], expected: "createProjectV2");
    }

    [Fact]
    public async Task ConcurrentAddsCreateOnlyOneBoardAsync()
    {
        RecordingHttpMessageHandler? upstream = null;

        // Answered by query rather than order, as the calls interleave; the delay keeps them overlapping
        using RecordingHttpMessageHandler handler = new(
            respond: index => ByQuery(upstream?.Requests[index]),
            responseDelay: TimeSpan.FromMilliseconds(20)
        );
        upstream = handler;
        BoardFallbackWriter writer = this.CreateWriter(upstream: handler, writers: [WRITER]);

        await Task.WhenAll(
            Enumerable
                .Range(start: 0, count: 4)
                .Select(_ =>
                    writer
                        .AddAsNotStartedAsync(
                            repository: REPOSITORY,
                            contentNodeId: CONTENT_ID,
                            url: IssueUrl,
                            cancellationToken: this.CancellationToken()
                        )
                        .AsTask()
                )
        );

        AssertCreatedOnce(handler);
        Assert.Equal(
            expected: 4,
            actual: handler.Requests.Count(static request =>
                Query(request).Contains(value: "addProjectV2ItemById", comparisonType: StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public async Task AnUnexpectedCallerFailureIsNotTreatedAsAMissingBoardAsync()
    {
        InvalidOperationException failure = new("unexpected");
        this._callerResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
        using RecordingHttpMessageHandler upstream = new(static index => Provisioning(index));

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: [WRITER])
        );

        Assert.Same(expected: failure, actual: exception);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task NoWritersMeansNoOneIsGrantedAccessAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index => Provisioning(index >= 8 ? index + 2 : index));

        await this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: []);

        Assert.Equal(expected: 11, actual: upstream.Requests.Count);
        Assert.DoesNotContain(collection: upstream.Requests, filter: static request =>
            Query(request).Contains(value: "updateProjectV2Collaborators", comparisonType: StringComparison.Ordinal)
            || Query(request).Contains(value: "user(login", comparisonType: StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("""{"data":{"user":null}}""")]
    [InlineData("""{"errors":[{"type":"NOT_FOUND","message":"Could not resolve to a User"}],"data":{"user":null}}""")]
    public async Task AnUnknownWriterIsSkippedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                8 => Responses.Json(json),
                9 => Responses.Json(STATUS_FIELDS),
                10 => Responses.Json(ADDED),
                11 => Responses.Json(UPDATED),
                _ => Provisioning(index),
            }
        );
        RecordingLogger<BoardFallbackWriter> logger = new();

        await this.CreateWriter(upstream: upstream, writers: ["ghost"], logger: logger)
            .AddAsNotStartedAsync(
                repository: REPOSITORY,
                contentNodeId: CONTENT_ID,
                url: IssueUrl,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: 12, actual: upstream.Requests.Count);
        Assert.DoesNotContain(collection: upstream.Requests, filter: static request =>
            Query(request).Contains(value: "updateProjectV2Collaborators", comparisonType: StringComparison.Ordinal)
        );

        // The unknown writer is only logged; the caller is not told, as the board itself was created
        string warning = Assert.Single(
            logger.Entries.Where(static entry => entry.Level == LogLevel.Warning).Select(static entry => entry.Message)
        );
        Assert.Contains(expectedSubstring: "ghost", actualString: warning, comparisonType: StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, "reading the repository")]
    [InlineData(3, "creating the project")]
    [InlineData(4, "reading the new board")]
    [InlineData(5, "converting the Status field")]
    [InlineData(6, "removing the 'Pull request linked to issue' workflow")]
    [InlineData(7, "setting the description")]
    [InlineData(8, "granting the writers access")]
    [InlineData(9, "granting the writers access")]
    public async Task AFailedStepNamesTheStepAsync(int failingRequest, string step)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == failingRequest ? Responses.Json(FORBIDDEN) : Provisioning(index)
        );

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: [WRITER])
        );

        Assert.Equal(
            expected: "could not create the Workflow board for " + REPOSITORY + ": " + step + " failed",
            actual: exception.Message
        );
        WorkflowBoardProvisionFailedException inner = Assert.IsType<WorkflowBoardProvisionFailedException>(
            exception.InnerException
        );
        _ = Assert.IsType<GitHubGraphQlException>(inner.InnerException);
        Assert.Equal(expected: failingRequest + 1, actual: upstream.Requests.Count);
        Assert.DoesNotContain(
            expectedSubstring: "github_pat_board",
            actualString: exception.ToString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(2, """{"data":{"repository":null}}""")]
    [InlineData(3, """{"data":{"createProjectV2":null}}""")]
    [InlineData(4, """{"data":{"node":null}}""")]
    [InlineData(4, """{"data":{"node":{"fields":{"nodes":[]},"workflows":{"nodes":[]}}}}""")]
    [InlineData(5, """{"data":{"updateProjectV2Field":null}}""")]
    [InlineData(6, """{"data":{"deleteProjectV2Workflow":null}}""")]
    [InlineData(7, """{"data":{"updateProjectV2":null}}""")]
    [InlineData(8, """{"data":{"user":{"id":"bad id"}}}""")]
    [InlineData(9, """{"data":{"updateProjectV2Collaborators":null}}""")]
    public async Task AMissingResponseFailsTheStepAsync(int failingRequest, string json)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == failingRequest ? Responses.Json(json) : Provisioning(index)
        );

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: [WRITER])
        );

        WorkflowBoardProvisionFailedException inner = Assert.IsType<WorkflowBoardProvisionFailedException>(
            exception.InnerException
        );
        _ = Assert.IsType<GitHubInvalidResponseException>(inner.InnerException);
    }

    [Fact]
    public async Task ABoardAlreadySetUpIsReusedWithoutCreatingAnotherAsync()
    {
        // GitHub may not list the new board yet, so the second lookup still finds nothing
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                13 => Responses.Json(NO_PROJECTS),
                14 => Responses.Json(STATUS_FIELDS),
                15 => Responses.Json(ADDED),
                _ => Provisioning(index),
            }
        );
        BoardFallbackWriter writer = this.CreateWriter(upstream: upstream, writers: [WRITER]);

        await this.AddAsync(writer);
        await this.AddAsync(writer);

        Assert.Equal(expected: 17, actual: upstream.Requests.Count);
        AssertCreatedOnce(upstream);
    }

    [Fact]
    public async Task AFailureAfterCreatingFinishesTheSameBoardOnRetryAsync()
    {
        // The first attempt fails converting the Status field; the retry carries on from reading the new board
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                5 => Responses.Json(FORBIDDEN),
                6 => Responses.Json(NO_PROJECTS),
                > 6 => Provisioning(index - 3),
                _ => Provisioning(index),
            }
        );
        BoardFallbackWriter writer = this.CreateWriter(upstream: upstream, writers: [WRITER]);

        _ = await Assert.ThrowsAsync<BoardWriteException>(() => this.AddAsync(writer));

        await this.AddAsync(writer);

        Assert.Equal(expected: 16, actual: upstream.Requests.Count);
        AssertCreatedOnce(upstream);
        Assert.Equal(expected: PROJECT_ID, actual: Variables(upstream.Requests[7]).GetProperty("p").GetString());
        AssertQueryContains(request: upstream.Requests[8], expected: "updateProjectV2Field");
    }

    [Fact]
    public async Task OtherStatusOptionsAreKeptAfterTheWorkflowStatesAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 4 ? Responses.Json(SETUP_WITH_EXTRA_OPTIONS) : Provisioning(index)
        );

        await this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID, writers: [WRITER]);

        JsonElement[] options = [.. Variables(upstream.Requests[5]).GetProperty("o").EnumerateArray()];
        Assert.Equal(expected: 13, actual: options.Length);

        // An option already named for a state keeps its id ahead of the renamed default, which is kept as another option
        Assert.Equal(expected: "o_dev", actual: options[3].GetProperty("id").GetString());
        Assert.Equal(expected: "o2", actual: options[10].GetProperty("id").GetString());
        Assert.Equal(expected: "In Progress", actual: options[10].GetProperty("name").GetString());
        Assert.Equal(expected: "Blocked", actual: options[11].GetProperty("name").GetString());
        Assert.Equal(expected: "BLUE", actual: options[11].GetProperty("color").GetString());
        Assert.Equal(expected: "waiting", actual: options[11].GetProperty("description").GetString());
        Assert.Equal(expected: "Parked", actual: options[12].GetProperty("name").GetString());
        Assert.Equal(expected: "GRAY", actual: options[12].GetProperty("color").GetString());
    }

    [Fact]
    public async Task NothingIsAddedWhenTheBoardHasNoNotStartedStatusAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 0 ? Responses.Json(PROJECTS) : Responses.Json(STATUS_FIELDS_WITHOUT_NOT_STARTED)
        );

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID)
        );

        Assert.Equal(expected: COULD_NOT_ADD, actual: exception.Message);
        _ = Assert.IsType<StatusOptionMissingException>(exception.InnerException);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        Assert.All(collection: upstream.Requests, action: static request => AssertIsNotAMutation(request));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad id")]
    [InlineData("I_kwDOA\n")]
    [InlineData("I_kwDOA\"}")]
    public async Task UnexpectedNodeIdIsRefusedBeforeAnyRequestAsync(string contentNodeId)
    {
        using RecordingHttpMessageHandler upstream = new(static index => Success(index));

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: contentNodeId)
        );

        Assert.Equal(expected: "unexpected node id for " + ISSUE_URL, actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task RefusedAddIsWrappedAndNotUpdatedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 2 ? Responses.Json(FORBIDDEN) : Success(index)
        );

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID)
        );

        Assert.Equal(expected: COULD_NOT_ADD, actual: exception.Message);
        GitHubGraphQlException inner = Assert.IsType<GitHubGraphQlException>(exception.InnerException);
        Assert.Equal(expected: ["FORBIDDEN"], actual: inner.ErrorTypes);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task HttpFailureIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.BadGateway));

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID)
        );

        Assert.Equal(expected: COULD_NOT_ADD, actual: exception.Message);
        WorkflowBoardInvalidException inner = Assert.IsType<WorkflowBoardInvalidException>(exception.InnerException);
        _ = Assert.IsType<HttpRequestException>(inner.InnerException);
    }

    [Theory]
    [InlineData("""{"data":{"addProjectV2ItemById":null}}""")]
    [InlineData("""{"data":{"addProjectV2ItemById":{"item":{"id":"bad id"}}}}""")]
    public async Task MissingAddedItemIsWrappedAndNotUpdatedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(index => index == 2 ? Responses.Json(json) : Success(index));

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID)
        );

        Assert.Equal(expected: COULD_NOT_ADD, actual: exception.Message);
        GitHubInvalidResponseException inner = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Equal(expected: "the added project item was missing", actual: inner.Message);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task MissingUpdatedItemIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 3 ? Responses.Json("""{"data":{"updateProjectV2ItemFieldValue":null}}""") : Success(index)
        );

        BoardWriteException exception = await Assert.ThrowsAsync<BoardWriteException>(() =>
            this.AddAsync(upstream: upstream, contentNodeId: CONTENT_ID)
        );

        Assert.Equal(expected: COULD_NOT_ADD, actual: exception.Message);
        GitHubInvalidResponseException inner = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Equal(expected: "the updated project item was missing", actual: inner.Message);
    }

    [Fact]
    public async Task MalformedRepositoryIsRefusedBeforeAnyRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index => Success(index));

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateWriter(upstream)
                .CheckNotStartedAsync(repository: "credfeto", cancellationToken: this.CancellationToken())
                .AsTask()
        );

        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("github_pat_board", true)]
    public void IsConfiguredFollowsTheBoardToken(string? token, bool expected)
    {
        using RecordingHttpMessageHandler upstream = new(static index => Success(index));

        BoardFallbackWriter writer = this.CreateWriter(upstream: upstream, token: token);

        Assert.Equal(expected: expected, actual: writer.IsConfigured);
    }

    private static HttpResponseMessage Success(int index)
    {
        return index switch
        {
            0 => Responses.Json(PROJECTS),
            1 => Responses.Json(STATUS_FIELDS),
            2 => Responses.Json(ADDED),
            _ => Responses.Json(UPDATED),
        };
    }

    // A board created then set up with one writer, then the item added to it and set to Not Started
    private static HttpResponseMessage Provisioning(int index)
    {
        return index switch
        {
            0 or 1 => Responses.Json(NO_PROJECTS),
            2 => Responses.Json(REPOSITORY_IDS),
            3 => Responses.Json(CREATED),
            4 => Responses.Json(SETUP),
            5 => Responses.Json(FIELD_UPDATED),
            6 => Responses.Json(WORKFLOW_DELETED),
            7 => Responses.Json(PROJECT_UPDATED),
            8 => Responses.Json(USER),
            9 => Responses.Json(COLLABORATORS_UPDATED),
            10 => Responses.Json(STATUS_FIELDS),
            11 => Responses.Json(ADDED),
            _ => Responses.Json(UPDATED),
        };
    }

    // The same provisioning answers, chosen by the request's query so calls made at once can interleave
    private static HttpResponseMessage ByQuery(RecordedRequest? request)
    {
        string query = request is null ? string.Empty : Query(request);

        string json = query switch
        {
            _ when Contains(query: query, value: "createProjectV2") => CREATED,
            _ when Contains(query: query, value: "updateProjectV2Field(") => FIELD_UPDATED,
            _ when Contains(query: query, value: "deleteProjectV2Workflow") => WORKFLOW_DELETED,
            _ when Contains(query: query, value: "updateProjectV2Collaborators") => COLLABORATORS_UPDATED,
            _ when Contains(query: query, value: "updateProjectV2ItemFieldValue") => UPDATED,
            _ when Contains(query: query, value: "updateProjectV2(") => PROJECT_UPDATED,
            _ when Contains(query: query, value: "addProjectV2ItemById") => ADDED,
            _ when Contains(query: query, value: "user(login") => USER,
            _ when Contains(query: query, value: "projectsV2") => NO_PROJECTS,
            _ when Contains(query: query, value: "workflows") => SETUP,
            _ when Contains(query: query, value: "fields") => STATUS_FIELDS,
            _ => REPOSITORY_IDS,
        };

        return Responses.Json(json);
    }

    private static bool Contains(string query, string value)
    {
        return query.Contains(value: value, comparisonType: StringComparison.Ordinal);
    }

    private static void AssertStatusOptions(JsonElement variables)
    {
        Assert.Equal(expected: FIELD_ID, actual: variables.GetProperty("f").GetString());

        (string? Id, string Name, string Color)[] actual =
        [
            .. variables
                .GetProperty("o")
                .EnumerateArray()
                .Select(static option =>
                    (
                        option.TryGetProperty(propertyName: "id", value: out JsonElement id) ? id.GetString() : null,
                        option.GetProperty("name").GetString() ?? string.Empty,
                        option.GetProperty("color").GetString() ?? string.Empty
                    )
                ),
        ];

        // The renamed defaults keep their ids; the workflow states replace them, so no default is left over
        (string? Id, string Name, string Color)[] expected =
        [
            ("o1", "Not Started", "GRAY"),
            (null, "Planning", "YELLOW"),
            (null, "Approved", "BLUE"),
            ("o2", "Development", "PURPLE"),
            (null, "AI Simplify", "PURPLE"),
            (null, "AI Review", "ORANGE"),
            (null, "AI Security Review", "RED"),
            (null, "AI Coverage", "RED"),
            (null, "Human Review", "GREEN"),
            ("o3", "Complete", "PINK"),
        ];

        Assert.Equal(expected: expected, actual: actual);
    }

    [Fact]
    public async Task EnsureCreatesAMissingBoardOnceAsync()
    {
        // Only the provisioner's own lookup runs before the create, so the script starts at its second request
        using RecordingHttpMessageHandler upstream = new(static index => Provisioning(index + 1));
        BoardFallbackWriter writer = this.CreateWriter(upstream: upstream, writers: [WRITER]);

        EnsuredWorkflowBoard first = await writer.EnsureBoardAsync(
            repository: REPOSITORY,
            cancellationToken: this.CancellationToken()
        );
        EnsuredWorkflowBoard second = await writer.EnsureBoardAsync(
            repository: REPOSITORY,
            cancellationToken: this.CancellationToken()
        );

        Assert.True(first.Created, userMessage: "the first call creates the board");
        Assert.False(second.Created, userMessage: "the second call finds the board it made");
        Assert.Equal(expected: first.Project, actual: second.Project);
        AssertCreatedOnce(upstream);
    }

    [Fact]
    public async Task EnsureReturnsABoardTheCallerCanSeeWithoutCreatingOneAsync()
    {
        WorkflowProject linked = new(ProjectNodeId: "PVT_linked", Number: 3, Owner: "credfeto");
        this._callerResolver.ResolveAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(linked);
        using RecordingHttpMessageHandler upstream = new(static index => Provisioning(index));

        EnsuredWorkflowBoard board = await this.CreateWriter(upstream: upstream, writers: [WRITER])
            .EnsureBoardAsync(repository: REPOSITORY, cancellationToken: this.CancellationToken());

        Assert.False(board.Created, userMessage: "a linked board is never created again");
        Assert.Same(expected: linked, actual: board.Project);
        AssertNeverCreated(upstream);
    }

    private static void AssertCreatedOnce(RecordingHttpMessageHandler upstream)
    {
        _ = Assert.Single(collection: upstream.Requests, predicate: static request =>
            Query(request).Contains(value: "createProjectV2", comparisonType: StringComparison.Ordinal)
        );
    }

    private static void AssertNeverCreated(RecordingHttpMessageHandler upstream)
    {
        Assert.DoesNotContain(collection: upstream.Requests, filter: static request =>
            Contains(query: Query(request), value: "createProjectV2")
        );
    }

    private static void AssertQueryContains(RecordedRequest request, string expected)
    {
        Assert.Contains(
            expectedSubstring: expected,
            actualString: Query(request),
            comparisonType: StringComparison.Ordinal
        );
    }

    private static void AssertIsNotAMutation(RecordedRequest request)
    {
        Assert.DoesNotContain(
            expectedSubstring: "mutation",
            actualString: Query(request),
            comparisonType: StringComparison.Ordinal
        );
    }

    private static string Query(RecordedRequest request)
    {
        using JsonDocument document = JsonDocument.Parse(request.Body ?? string.Empty);

        return document.RootElement.GetProperty("query").GetString() ?? string.Empty;
    }

    private static JsonElement Variables(RecordedRequest request)
    {
        using JsonDocument document = JsonDocument.Parse(request.Body ?? string.Empty);

        return document.RootElement.GetProperty("variables").Clone();
    }

    private Task AddAsync(HttpMessageHandler upstream, string contentNodeId, IReadOnlyList<string>? writers = null)
    {
        return this.CreateWriter(upstream: upstream, writers: writers)
            .AddAsNotStartedAsync(
                repository: REPOSITORY,
                contentNodeId: contentNodeId,
                url: IssueUrl,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private Task AddAsync(BoardFallbackWriter writer)
    {
        return writer
            .AddAsNotStartedAsync(
                repository: REPOSITORY,
                contentNodeId: CONTENT_ID,
                url: IssueUrl,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private BoardFallbackWriter CreateWriter(
        HttpMessageHandler upstream,
        string? token = "github_pat_board",
        IReadOnlyList<string>? writers = null,
        ILogger<BoardFallbackWriter>? logger = null
    )
    {
        IOptions<GitHubOptions> options = Options.Create(
            new GitHubOptions
            {
                Board = new GitHubBoardOptions { Token = token, Writers = writers ?? [] },
            }
        );

        GitHubGraphQlClient client = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(
                upstream: upstream,
                httpClientName: GitHubSetup.BoardHttpClientName
            ),
            options: options,
            httpClientName: GitHubSetup.BoardHttpClientName,
            logger: this.GetTypedLogger<GitHubGraphQlClient>()
        );

        return new(
            graphQlClient: client,
            callerResolver: this._callerResolver,
            options: options,
            logger: logger ?? this.GetTypedLogger<BoardFallbackWriter>()
        );
    }
}
