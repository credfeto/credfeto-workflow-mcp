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
        "the branch of "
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
                Fork: FORK,
                Upstream: UPSTREAM,
                Branch: "main",
                Updated: true,
                Message: "Fast-forwarded main of " + FORK + " from " + UPSTREAM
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

        Assert.False(condition: result.Updated, userMessage: "An up to date fork is not updated");
        Assert.Equal(expected: "main of " + FORK + " is already up to date with " + UPSTREAM, actual: result.Message);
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

        Assert.False(condition: result.Updated, userMessage: "GitHub changed nothing");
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

        RepoSyncRefusedException exception = await Assert.ThrowsAsync<RepoSyncRefusedException>(() =>
            this.SyncAsync(upstream)
        );

        Assert.Equal(expected: CANNOT_FAST_FORWARD, actual: exception.Message);
        Assert.DoesNotContain(collection: upstream.Requests, filter: static r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ARepositoryThatIsNotAForkIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(static () =>
            Responses.Json("{\"default_branch\":\"main\",\"fork\":false,\"parent\":null}")
        );

        RepoSyncRefusedException exception = await Assert.ThrowsAsync<RepoSyncRefusedException>(() =>
            this.SyncAsync(upstream)
        );

        Assert.Equal(
            expected: FORK + " is not a fork, so there is no upstream to sync from",
            actual: exception.Message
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

        RepoSyncRefusedException exception = await Assert.ThrowsAsync<RepoSyncRefusedException>(() =>
            this.SyncAsync(upstream)
        );

        Assert.Equal(
            expected: "GitHub refused to sync the branch of " + FORK + " from " + UPSTREAM + "; nothing was changed",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AMissingRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(static () => Responses.Status(HttpStatusCode.NotFound));

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.SyncAsync(upstream)
        );

        Assert.Equal(
            expected: "the repository " + FORK + " was not found, or the caller cannot see it",
            actual: exception.Message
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
    public async Task AMissingBranchIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Responses.Status(HttpStatusCode.NotFound)
        );

        await this.SyncFailedAsync(
            upstream: upstream,
            message: "the branch was not found in both " + FORK + " and " + UPSTREAM
        );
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
    public async Task AMergeThatIsNotAFastForwardIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => Responses.Json(FORK_JSON),
            static () => Compare("ahead"),
            static () => Merged("merge")
        );

        await this.SyncFailedAsync(
            upstream: upstream,
            message: "unexpected result for the sync of " + FORK + ", whose branch may not have been fast-forwarded"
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
