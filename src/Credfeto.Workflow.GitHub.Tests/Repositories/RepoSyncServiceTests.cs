using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Repositories;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Repositories;

public sealed class RepoSyncServiceTests : GitHubClientTestBase
{
    private const string UPSTREAM = "credfeto/credfeto-workflow-mcp";
    private const string FORK = "agent/credfeto-workflow-mcp";
    private const string FORK_JSON =
        "{\"default_branch\":\"main\",\"fork\":true,\"parent\":{\"full_name\":\"" + UPSTREAM + "\"}}";
    private const string REPOSITORY_URI = GitHubServices.ApiBaseUrl + "repos/" + FORK;
    private const string COMPARE_MAIN_URI =
        GitHubServices.ApiBaseUrl + "repos/" + FORK + "/compare/main...credfeto:main?per_page=1";
    private const string MERGE_UPSTREAM_URI = GitHubServices.ApiBaseUrl + "repos/" + FORK + "/merge-upstream";
    private const string CANNOT_FAST_FORWARD =
        "the branch main of "
        + FORK
        + " has commits "
        + UPSTREAM
        + " does not have, so it cannot be fast-forwarded; nothing was changed";

    [Theory]
    [InlineData("", null, "repository")]
    [InlineData("agent", null, "repository")]
    [InlineData(FORK, "a..b", "branch")]
    public async Task InvalidInputIsRejectedWithoutRequestAsync(string repository, string? branch, string parameter)
    {
        using RecordingHttpMessageHandler upstream = Respond();

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.SyncAsync(upstream: upstream, repository: repository, branch: branch)
        );

        Assert.Equal(expected: parameter, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AForkThatIsBehindIsFastForwardedOnItsDefaultBranchAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            static () => Merged("fast-forward")
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.Synced,
                Message: "Fast-forwarded main of " + FORK + " from " + UPSTREAM,
                Branch: "main",
                Rule: null
            ),
            actual: result
        );
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertRequest(request: upstream.Requests[0], method: HttpMethod.Get, uri: REPOSITORY_URI);
        AssertRequest(request: upstream.Requests[1], method: HttpMethod.Get, uri: COMPARE_MAIN_URI);
        AssertRequest(request: upstream.Requests[2], method: HttpMethod.Post, uri: MERGE_UPSTREAM_URI);
        Assert.Equal(expected: "{\"branch\":\"main\"}", actual: upstream.Requests[2].Body);
    }

    [Fact]
    public async Task AGivenBranchIsSyncedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            static () => Merged("fast-forward")
        );

        RepoSyncResult result = await this.SyncAsync(upstream: upstream, branch: "release");

        Assert.Equal(expected: RepoSyncOutcome.Synced, actual: result.Outcome);
        Assert.Equal(expected: "release", actual: result.Branch);
        AssertRequest(
            request: upstream.Requests[1],
            method: HttpMethod.Get,
            uri: GitHubServices.ApiBaseUrl + "repos/" + FORK + "/compare/release...credfeto:release?per_page=1"
        );
        Assert.Equal(expected: "{\"branch\":\"release\"}", actual: upstream.Requests[2].Body);
    }

    [Fact]
    public async Task AForkThatIsUpToDateIsNotWrittenAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("identical")
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.UpToDate,
                Message: "main of " + FORK + " is already up to date with " + UPSTREAM,
                Branch: "main",
                Rule: null
            ),
            actual: result
        );
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ANoneMergeIsReportedAsNotUpdatedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            static () => Merged("none")
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(expected: RepoSyncOutcome.UpToDate, actual: result.Outcome);
    }

    [Theory]
    [InlineData("diverged")]
    [InlineData("behind")]
    public async Task AForkThatCannotBeFastForwardedIsRefusedWithoutWritingAsync(string status)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            () => Compare(status)
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.Refused,
                Message: CANNOT_FAST_FORWARD,
                Branch: "main",
                Rule: "not a fast-forward"
            ),
            actual: result
        );
        Assert.DoesNotContain(collection: upstream.Requests, filter: static r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ARepositoryThatIsNotAForkIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(static () =>
            Responses.Json("{\"default_branch\":\"main\",\"fork\":false,\"parent\":null}")
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.Refused,
                Message: FORK + " is not a fork, so there is no upstream to sync from; nothing was changed",
                Branch: null,
                Rule: "not a fork"
            ),
            actual: result
        );
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task AMergeUpstreamRefusalIsRefusedAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            () => Responses.Status(statusCode)
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.Refused,
                Message: "GitHub refused to sync the branch main of "
                    + FORK
                    + " from "
                    + UPSTREAM
                    + "; nothing was changed",
                Branch: "main",
                Rule: "conflict"
            ),
            actual: result
        );
    }

    [Fact]
    public async Task AMissingRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(static () => Responses.Status(HttpStatusCode.NotFound));

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.NotFound,
                Message: "the repository " + FORK + " was not found, or the caller cannot see it",
                Branch: null,
                Rule: null
            ),
            actual: result
        );
    }

    [Fact]
    public async Task AFailedRepositoryReadIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(static () =>
            Responses.Status(HttpStatusCode.InternalServerError)
        );

        await this.SyncFailedAsync(upstream: upstream, message: "could not read the repository " + FORK);
    }

    [Theory]
    [InlineData("{\"default_branch\":\"main\",\"fork\":true,\"parent\":null}")]
    [InlineData("{\"default_branch\":null,\"fork\":true,\"parent\":{\"full_name\":\"" + UPSTREAM + "\"}}")]
    public async Task AnInvalidForkIsAFailureAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(json));

        await this.SyncFailedAsync(upstream: upstream, message: "unexpected result for the repository " + FORK);
    }

    [Fact]
    public async Task AMissingBranchIsNotFoundWithoutWritingAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Responses.Status(HttpStatusCode.NotFound)
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.NotFound,
                Message: "the branch main was not found in both " + FORK + " and " + UPSTREAM,
                Branch: "main",
                Rule: null
            ),
            actual: result
        );
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    public async Task AFailedCompareIsAFailureAsync(HttpStatusCode statusCode, string json)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            () => Responses.StatusWithJson(statusCode: statusCode, json: json)
        );

        await this.SyncFailedAsync(upstream: upstream, message: "could not compare " + FORK + " with " + UPSTREAM);
    }

    [Fact]
    public async Task AFailedMergeUpstreamIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            static () => Responses.Status(HttpStatusCode.InternalServerError)
        );

        await this.SyncFailedAsync(
            upstream: upstream,
            message: "the sync request for " + FORK + " failed, and may still have reached GitHub"
        );
    }

    [Fact]
    public async Task AMergeThatIsNotAFastForwardIsReportedInTheMessageAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            static () => Merged("merge")
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(
            expected: new RepoSyncResult(
                Outcome: RepoSyncOutcome.Synced,
                Message: "Synced main of "
                    + FORK
                    + " from "
                    + UPSTREAM
                    + ", but GitHub reported merge_type merge rather than fast-forward",
                Branch: "main",
                Rule: null
            ),
            actual: result
        );
    }

    [Theory]
    [InlineData("{\"merge_type\":\"squash\"}")]
    [InlineData("{}")]
    public async Task AnUnknownMergeTypeIsNotEchoedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            () => Responses.Json(json)
        );

        RepoSyncResult result = await this.SyncAsync(upstream);

        Assert.Equal(expected: RepoSyncOutcome.Synced, actual: result.Outcome);
        Assert.Equal(
            expected: "Synced main of "
                + FORK
                + " from "
                + UPSTREAM
                + ", but GitHub did not report merge_type fast-forward",
            actual: result.Message
        );
    }

    private async Task SyncFailedAsync(RecordingHttpMessageHandler upstream, string message)
    {
        RepoSyncFailedException exception = await Assert.ThrowsAsync<RepoSyncFailedException>(() =>
            this.SyncAsync(upstream)
        );

        Assert.Equal(expected: message, actual: exception.Message);
    }

    private async Task<RepoSyncResult> SyncAsync(
        RecordingHttpMessageHandler upstream,
        string repository = FORK,
        string? branch = null
    )
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return await new RepoSyncService(rest).SyncAsync(
            repository: repository,
            branch: branch,
            cancellationToken: this.CancellationToken()
        );
    }

    private static HttpResponseMessage Compare(string status)
    {
        return Responses.Json("{\"status\":\"" + status + "\"}");
    }

    private static HttpResponseMessage Merged(string mergeType)
    {
        return Responses.Json("{\"merge_type\":\"" + mergeType + "\"}");
    }

    private static void AssertRequest(RecordedRequest request, HttpMethod method, string uri)
    {
        Assert.Equal(expected: method, actual: request.Method);
        Assert.Equal(expected: new Uri(uri), actual: request.RequestUri);
    }

    private static RecordingHttpMessageHandler Respond(params Func<HttpResponseMessage>[] responses)
    {
        return new(index =>
            index < responses.Length
                ? responses[index]()
                : throw new InvalidOperationException(
                    "Unexpected request " + index.ToString(CultureInfo.InvariantCulture)
                )
        );
    }
}
