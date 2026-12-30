using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.PullRequests;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class PrAutoMergeServiceTests : GitHubClientTestBase
{
    private const string OWNER = "credfeto";
    private const string REPOSITORY = OWNER + "/credfeto-workflow-mcp";
    private const int PR = 93;
    private const string HEAD_SHA = "0123456789abcdef0123456789abcdef01234567";
    private const string OTHER_SHA = "89abcdef0123456789abcdef0123456789abcdef";
    private const string NODE_ID = "PR_kwDO1";

    private const string MERGED = """{"data":{"mergePullRequest":{"pullRequest":{"merged":true}}}}""";

    private const string NOT_MERGED = """{"data":{"mergePullRequest":{"pullRequest":{"merged":false}}}}""";

    private const string QUEUED = """{"data":{"enqueuePullRequest":{"mergeQueueEntry":{"id":"MQE_1"}}}}""";
    private const string NOT_QUEUED = """{"data":{"enqueuePullRequest":{"mergeQueueEntry":null}}}""";

    private const string AUTO_MERGE_ON =
        """{"data":{"enablePullRequestAutoMerge":{"pullRequest":{"autoMergeRequest":{"enabledAt":"2026-11-07T00:00:00Z"}}}}}""";

    private const string GRAPHQL_ERROR = """{"errors":[{"message":"Not found"}],"data":null}""";

    private static readonly Uri PullUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/pulls/93");

    private static readonly Uri GraphQlUri = new(GitHubServices.ApiBaseUrl + "graphql");

    private readonly IPrChecksService _prChecks;

    public PrAutoMergeServiceTests()
    {
        this._prChecks = GetSubstitute<IPrChecksService>();
        this.Checks(verdict: PrChecksVerdict.Passed, sha: HEAD_SHA);
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private static RecordingHttpMessageHandler Flow(params Func<HttpResponseMessage>[] responses)
    {
        return new(index => index < responses.Length ? responses[index]() : Unexpected(index));
    }

    private static HttpResponseMessage PullRequest(
        bool draft = false,
        string state = "open",
        string sha = HEAD_SHA,
        string labels = ""
    )
    {
        string draftText = draft ? "true" : "false";

        return Responses.Json(
            "{\"node_id\":\""
                + NODE_ID
                + "\",\"state\":\""
                + state
                + "\",\"draft\":"
                + draftText
                + ",\"labels\":["
                + labels
                + "],\"user\":{\"login\":\"credfeto\",\"type\":\"User\"},\"head\":{\"ref\":\"feat/x\",\"sha\":\""
                + sha
                + "\",\"repo\":{\"full_name\":\""
                + REPOSITORY
                + "\"}},\"base\":{\"ref\":\"main\",\"sha\":\""
                + OTHER_SHA
                + "\",\"repo\":{\"full_name\":\""
                + REPOSITORY
                + "\"}}}"
        );
    }

    private static HttpResponseMessage MergeState(
        string status,
        bool queue = false,
        bool inQueue = false,
        bool autoMergeAllowed = true,
        string sha = HEAD_SHA
    )
    {
        return Responses.Json(
            "{\"data\":{\"node\":{\"headRefOid\":\""
                + sha
                + "\",\"mergeStateStatus\":\""
                + status
                + "\",\"isMergeQueueEnabled\":"
                + Bool(queue)
                + ",\"isInMergeQueue\":"
                + Bool(inQueue)
                + ",\"repository\":{\"autoMergeAllowed\":"
                + Bool(autoMergeAllowed)
                + "}}}}"
        );
    }

    private static string Bool(bool value)
    {
        return value ? "true" : "false";
    }

    private static HttpResponseMessage Json(string json)
    {
        return Responses.Json(json);
    }

    private static HttpResponseMessage TransportFails()
    {
        throw new HttpRequestException("connection reset");
    }

    private void Checks(PrChecksVerdict verdict, string sha)
    {
        this._prChecks.ReadAsync(
                repository: REPOSITORY,
                pullRequest: PR,
                sha: null,
                branch: null,
                all: false,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(
                new PrChecksResponse(
                    Repo: REPOSITORY,
                    Sha: sha,
                    Verdict: verdict,
                    Passed: 0,
                    Failed: 0,
                    Pending: 0,
                    NotReported: 0,
                    RunningCheckRuns: 0,
                    Checks: []
                )
            );
    }

    private PrAutoMergeService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        GitHubGraphQlClient graphQl = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubGraphQlClient>()
        );

        return new(restClient: rest, graphQlClient: graphQl, prChecks: this._prChecks);
    }

    private Task<PrAutoMergeResult> EnableAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        int pullRequest = PR,
        string headSha = HEAD_SHA
    )
    {
        return this.CreateService(upstream)
            .EnableAsync(
                repository: repository,
                pullRequest: pullRequest,
                expectedHeadSha: headSha,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private static void AssertRefused(PrAutoMergeResult result, string rule)
    {
        Assert.Equal(expected: PrAutoMergeOutcome.Refused, actual: result.Outcome);
        Assert.Equal(expected: rule, actual: result.Rule);
        Assert.Equal(expected: "auto-merge refused: " + rule, actual: result.Message);
        Assert.Null(result.HeadSha);
        Assert.Null(result.MergeQueue);
    }

    private static void AssertNotArmed(PrAutoMergeResult result, string reason)
    {
        Assert.Equal(expected: PrAutoMergeOutcome.NotArmed, actual: result.Outcome);
        Assert.Equal(expected: REPOSITORY + "#93 was not armed: " + reason, actual: result.Message);
        Assert.Null(result.Rule);
        Assert.Null(result.HeadSha);
        Assert.Null(result.MergeQueue);
    }

    // The merge state is read with a GraphQL POST, so only a request that is neither a GET nor that query writes
    private static void AssertNothingWritten(RecordingHttpMessageHandler upstream)
    {
        Assert.DoesNotContain(upstream.Requests, request =>
            request.Method != HttpMethod.Get && !IsMergeStateRead(request)
        );
    }

    private static bool IsMergeStateRead(RecordedRequest request)
    {
        return request.RequestUri == GraphQlUri
            && request.Body is { } body
            && body.Contains(value: "mergeStateStatus", comparisonType: StringComparison.Ordinal)
            && !body.Contains(value: "mutation", comparisonType: StringComparison.Ordinal);
    }

    private static void AssertWrote(RecordingHttpMessageHandler upstream, string mutation)
    {
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        RecordedRequest write = upstream.Requests[2];
        Assert.Equal(expected: HttpMethod.Post, actual: write.Method);
        Assert.Equal(expected: GraphQlUri, actual: write.RequestUri);
        AssertHas(expected: mutation, actual: write.Body);
        AssertHas(expected: "expectedHeadOid", actual: write.Body);
        AssertHas(expected: HEAD_SHA, actual: write.Body);
        AssertHas(expected: NODE_ID, actual: write.Body);
    }

    private static void AssertHas(string expected, string? actual)
    {
        Assert.NotNull(actual);
        Assert.Contains(expectedSubstring: expected, actualString: actual, comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMovedHeadIsRefusedBeforeTheMergeStateIsReadAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(sha: OTHER_SHA));

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: "head changed");
        RecordedRequest read = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Get, actual: read.Method);
        Assert.Equal(expected: PullUri, actual: read.RequestUri);
    }

    [Fact]
    public async Task AHeadThatMovesBeforeTheMergeStateIsReadIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "CLEAN", sha: OTHER_SHA)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: "head changed");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task ChecksReadForAnotherHeadAreRefusedAsync()
    {
        this.Checks(verdict: PrChecksVerdict.Passed, sha: OTHER_SHA);
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest());

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: "head changed");
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData(PrChecksVerdict.Failed, "required checks failed")]
    [InlineData(PrChecksVerdict.Pending, "required checks pending")]
    public async Task ChecksThatHaveNotPassedAreRefusedAsync(PrChecksVerdict verdict, string rule)
    {
        this.Checks(verdict: verdict, sha: HEAD_SHA);
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest());

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: rule);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ADraftIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(draft: true));

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: "draft");
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AClosedPullRequestIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(state: "closed"));

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: "not open");
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AHeldPullRequestIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(labels: "{\"name\":\"blocked\"}"));

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: "Blocked label");
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("DIRTY", "merge conflicts")]
    [InlineData("DRAFT", "draft")]
    public async Task AMergeStateThatCannotMergeIsRefusedAsync(string status, string rule)
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(), () => MergeState(status: status));

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertRefused(result: result, rule: rule);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AnUnknownMergeStateIsNotArmedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "UNKNOWN")
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertNotArmed(result: result, reason: "GitHub has not worked out the merge state yet; try again");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData("CLEAN")]
    [InlineData("HAS_HOOKS")]
    [InlineData("UNSTABLE")]
    public async Task ACleanPullRequestOnABranchWithoutAQueueIsMergedAtTheHeadAsync(string status)
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            () => MergeState(status: status),
            static () => Json(MERGED)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.Merged, actual: result.Outcome);
        Assert.Equal(expected: REPOSITORY + "#93 was merged at " + HEAD_SHA, actual: result.Message);
        Assert.Equal(expected: HEAD_SHA, actual: result.HeadSha);
        Assert.Equal(expected: false, actual: result.MergeQueue);
        Assert.Null(result.Rule);
        AssertWrote(upstream: upstream, mutation: "mergePullRequest");
    }

    [Theory]
    [InlineData("BLOCKED")]
    [InlineData("BEHIND")]
    public async Task APullRequestThatMustWaitOnABranchWithoutAQueueHasAutoMergeTurnedOnAsync(string status)
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            () => MergeState(status: status),
            static () => Json(AUTO_MERGE_ON)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.AutoMergeOn, actual: result.Outcome);
        Assert.Equal(expected: REPOSITORY + "#93 has auto-merge on at " + HEAD_SHA, actual: result.Message);
        Assert.Equal(expected: HEAD_SHA, actual: result.HeadSha);
        Assert.Equal(expected: false, actual: result.MergeQueue);
        AssertWrote(upstream: upstream, mutation: "enablePullRequestAutoMerge");
    }

    [Fact]
    public async Task ARepositoryThatDoesNotAllowAutoMergeIsNotArmedWithoutAQueueAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "BLOCKED", autoMergeAllowed: false)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertNotArmed(result: result, reason: "the repository does not allow auto-merge");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData("CLEAN")]
    [InlineData("HAS_HOOKS")]
    [InlineData("UNSTABLE")]
    public async Task ACleanPullRequestOnAQueueBranchIsQueuedAtTheHeadAsync(string status)
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            () => MergeState(status: status, queue: true),
            static () => Json(QUEUED)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.Queued, actual: result.Outcome);
        Assert.Equal(expected: REPOSITORY + "#93 is in the merge queue at " + HEAD_SHA, actual: result.Message);
        Assert.Equal(expected: HEAD_SHA, actual: result.HeadSha);
        Assert.Equal(expected: true, actual: result.MergeQueue);
        AssertWrote(upstream: upstream, mutation: "enqueuePullRequest");
    }

    [Fact]
    public async Task APullRequestThatMustWaitOnAQueueBranchHasAutoMergeTurnedOnAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "BLOCKED", queue: true, autoMergeAllowed: false),
            static () => Json(AUTO_MERGE_ON)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.AutoMergeOn, actual: result.Outcome);
        Assert.Equal(expected: HEAD_SHA, actual: result.HeadSha);
        Assert.Equal(expected: true, actual: result.MergeQueue);
        AssertWrote(upstream: upstream, mutation: "enablePullRequestAutoMerge");
    }

    [Fact]
    public async Task APullRequestAlreadyInTheQueueIsReportedQueuedWithoutAWriteAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "CLEAN", queue: true, inQueue: true)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.Queued, actual: result.Outcome);
        Assert.Equal(expected: HEAD_SHA, actual: result.HeadSha);
        Assert.Equal(expected: true, actual: result.MergeQueue);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task InTheQueueOnABranchWithoutAQueueIsMergedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "CLEAN", inQueue: true),
            static () => Json(MERGED)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.Merged, actual: result.Outcome);
        AssertWrote(upstream: upstream, mutation: "mergePullRequest");
    }

    [Fact]
    public async Task AMissingPullRequestIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => Responses.Status(HttpStatusCode.NotFound));

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.NotFound, actual: result.Outcome);
        Assert.Equal(
            expected: "the pull request " + REPOSITORY + "#93 was not found, or the caller cannot see it",
            actual: result.Message
        );
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task APullRequestThatCannotBeReadIsNotArmedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () =>
            Responses.Status(HttpStatusCode.InternalServerError)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertNotArmed(result: result, reason: "could not read the pull request");
    }

    [Fact]
    public async Task AMergeStateThatCannotBeReadIsNotArmedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(), static () => Json(GRAPHQL_ERROR));

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertNotArmed(result: result, reason: "could not read the merge state");
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AMissingMergeStateNodeIsNotArmedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Json("""{"data":{"node":null}}""")
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertNotArmed(result: result, reason: "could not read the merge state");
    }

    [Fact]
    public async Task AWriteGitHubRefusesIsNotArmedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "CLEAN"),
            static () => Json(GRAPHQL_ERROR)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        AssertNotArmed(result: result, reason: "step failed: merged (GitHub refused the change)");
    }

    [Fact]
    public async Task AWriteWhoseAnswerIsLostMayHaveBeenWrittenAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "CLEAN", queue: true),
            TransportFails
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.MayHaveBeenWritten, actual: result.Outcome);
        AssertHas(
            expected: "could not confirm the step added to the merge queue for " + REPOSITORY + "#93",
            actual: result.Message
        );
        Assert.Null(result.HeadSha);
    }

    [Fact]
    public async Task AMergeGitHubDoesNotConfirmMayHaveBeenWrittenAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "CLEAN"),
            static () => Json(NOT_MERGED)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.MayHaveBeenWritten, actual: result.Outcome);
        AssertHas(expected: "could not confirm the step merged for " + REPOSITORY + "#93", actual: result.Message);
    }

    [Fact]
    public async Task AnEnqueueGitHubDoesNotConfirmMayHaveBeenWrittenAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "CLEAN", queue: true),
            static () => Json(NOT_QUEUED)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream);

        Assert.Equal(expected: PrAutoMergeOutcome.MayHaveBeenWritten, actual: result.Outcome);
        AssertHas(
            expected: "could not confirm the step added to the merge queue for " + REPOSITORY + "#93",
            actual: result.Message
        );
        AssertHas(expected: "(the answer from GitHub could not be read)", actual: result.Message);
    }

    [Fact]
    public async Task AnUpperCaseHeadIsMatchedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => MergeState(status: "BLOCKED"),
            static () => Json(AUTO_MERGE_ON)
        );

        PrAutoMergeResult result = await this.EnableAsync(upstream: upstream, headSha: HEAD_SHA.ToUpperInvariant());

        Assert.Equal(expected: PrAutoMergeOutcome.AutoMergeOn, actual: result.Outcome);
    }

    [Theory]
    [InlineData("not-a-repo", PR, HEAD_SHA)]
    [InlineData(REPOSITORY, 0, HEAD_SHA)]
    [InlineData(REPOSITORY, -1, HEAD_SHA)]
    [InlineData(REPOSITORY, PR, "not-a-sha")]
    [InlineData(REPOSITORY, PR, "")]
    public async Task InvalidArgumentsAreRefusedBeforeAnyRequestAsync(
        string repository,
        int pullRequest,
        string headSha
    )
    {
        using RecordingHttpMessageHandler upstream = Flow();

        await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EnableAsync(upstream: upstream, repository: repository, pullRequest: pullRequest, headSha: headSha)
        );

        Assert.Empty(upstream.Requests);
    }
}
