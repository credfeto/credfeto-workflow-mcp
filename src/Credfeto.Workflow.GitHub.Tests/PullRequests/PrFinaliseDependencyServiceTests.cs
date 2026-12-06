using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.PullRequests;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class PrFinaliseDependencyServiceTests : GitHubClientTestBase
{
    private const string OWNER = "credfeto";
    private const string REPOSITORY = OWNER + "/credfeto-workflow-mcp";
    private const int PR = 93;
    private const string HEAD_SHA = "0123456789abcdef0123456789abcdef01234567";
    private const string OTHER_SHA = "89abcdef0123456789abcdef0123456789abcdef";
    private const string NODE_ID = "PR_kwDO1";
    private const string BRANCH = "dependabot/nuget/xunit-2.9.3";
    private const string BOT = "dependabot[bot]";

    private const string READY = """{"data":{"markPullRequestReadyForReview":{"pullRequest":{"isDraft":false}}}}""";

    private const string AUTO_MERGE_ON =
        """{"data":{"enablePullRequestAutoMerge":{"pullRequest":{"autoMergeRequest":{"enabledAt":"2026-11-07T00:00:00Z"}}}}}""";

    private const string GRAPHQL_ERROR = """{"errors":[{"message":"Not found"}],"data":null}""";

    private static readonly Uri PullUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/pulls/93");

    private static readonly Uri GraphQlUri = new(GitHubServices.ApiBaseUrl + "graphql");

    private readonly IPrChecksService _prChecks;

    public PrFinaliseDependencyServiceTests()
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

    private static string Repo(string? fullName)
    {
        return fullName is null ? "null" : "{\"full_name\":\"" + fullName + "\"}";
    }

    private static HttpResponseMessage PullRequest(
        bool draft = true,
        string state = "open",
        string sha = HEAD_SHA,
        string labels = "",
        string branch = BRANCH,
        string? headRepository = REPOSITORY,
        string login = BOT,
        string type = "Bot"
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
                + "],\"user\":{\"login\":\""
                + login
                + "\",\"type\":\""
                + type
                + "\"},\"head\":{\"ref\":\""
                + branch
                + "\",\"sha\":\""
                + sha
                + "\",\"repo\":"
                + Repo(headRepository)
                + "},\"base\":{\"ref\":\"main\",\"sha\":\""
                + OTHER_SHA
                + "\",\"repo\":"
                + Repo(REPOSITORY)
                + "}}"
        );
    }

    private static string Commit(string sha, string? login)
    {
        string author = login is null ? "null" : "{\"login\":\"" + login + "\",\"type\":\"Bot\"}";

        return "{\"sha\":\"" + sha + "\",\"author\":" + author + "}";
    }

    // One Dependabot commit, the head, unless told otherwise
    private static HttpResponseMessage Commits(params string[] commits)
    {
        return Responses.Json(
            "["
                + string.Join(separator: ',', value: commits is [] ? [Commit(sha: HEAD_SHA, login: BOT)] : commits)
                + "]"
        );
    }

    private static HttpResponseMessage AllowsAutoMerge(bool allowed = true)
    {
        return Responses.Json(allowed ? "{\"allow_auto_merge\":true}" : "{\"allow_auto_merge\":false}");
    }

    private static HttpResponseMessage BaseBranch(bool isProtected)
    {
        return Responses.Json(isProtected ? "{\"protected\":true}" : "{\"protected\":false}");
    }

    private static HttpResponseMessage Json(string json)
    {
        return Responses.Json(json);
    }

    private static HttpResponseMessage TransportFails()
    {
        throw new HttpRequestException("connection reset");
    }

    // A draft on a protected base that allows auto-merge: both writes are made
    private static RecordingHttpMessageHandler FullFlow()
    {
        return Flow(
            static () => PullRequest(),
            static () => Commits(),
            static () => AllowsAutoMerge(),
            static () => BaseBranch(isProtected: true),
            static () => Json(READY),
            static () => PullRequest(),
            static () => Json(AUTO_MERGE_ON)
        );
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

    private PrFinaliseDependencyService CreateService(RecordingHttpMessageHandler upstream)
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

    private Task<PrFinaliseDependencyResult> FinaliseAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        int pullRequest = PR
    )
    {
        return this.CreateService(upstream)
            .FinaliseAsync(
                repository: repository,
                pullRequest: pullRequest,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private static int IndexOf(RecordingHttpMessageHandler upstream, HttpMethod method, Uri uri, int after = -1)
    {
        IReadOnlyList<RecordedRequest> requests = upstream.Requests;

        for (int index = after + 1; index < requests.Count; index++)
        {
            if (requests[index].Method == method && requests[index].RequestUri == uri)
            {
                return index;
            }
        }

        return -1;
    }

    private static void AssertNothingWritten(RecordingHttpMessageHandler upstream)
    {
        Assert.DoesNotContain(upstream.Requests, request => request.Method != HttpMethod.Get);
    }

    private static void AssertRefused(PrFinaliseDependencyResult result, string rule)
    {
        Assert.Equal(expected: PrFinaliseDependencyOutcome.Refused, actual: result.Outcome);
        Assert.Equal(expected: rule, actual: result.Rule);
        Assert.Equal(expected: "finalise-dependency refused: " + rule, actual: result.Message);
        Assert.Null(result.HeadSha);
        Assert.Null(result.AutoMerge);
        Assert.Null(result.StepsDone);
    }

    private static void AssertHas(string expected, string? actual)
    {
        Assert.Contains(expectedSubstring: expected, actualString: actual, comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADraftIsMarkedReadyThenAutoMergeIsTurnedOnAsync()
    {
        using RecordingHttpMessageHandler upstream = FullFlow();

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.Finalised, actual: result.Outcome);
        Assert.Equal(expected: PrHandOffAutoMerge.On, actual: result.AutoMerge);
        Assert.Null(result.AutoMergeReason);
        Assert.Equal(expected: HEAD_SHA, actual: result.HeadSha);
        Assert.Null(result.StepsDone);
        Assert.Equal(expected: REPOSITORY + "#93 was finalised; auto-merge on", actual: result.Message);

        int ready = IndexOf(upstream: upstream, method: HttpMethod.Post, uri: GraphQlUri);
        int reRead = IndexOf(upstream: upstream, method: HttpMethod.Get, uri: PullUri, after: ready);
        int autoMerge = IndexOf(upstream: upstream, method: HttpMethod.Post, uri: GraphQlUri, after: ready);

        Assert.Equal(expected: 7, actual: upstream.Requests.Count);
        Assert.True(reRead > ready, userMessage: "the head is read again after ready");
        Assert.True(autoMerge > reRead, userMessage: "auto-merge follows the second read");
        AssertHas(expected: "markPullRequestReadyForReview", actual: upstream.Requests[ready].Body);
        AssertHas(expected: "mergeMethod:MERGE", actual: upstream.Requests[autoMerge].Body);
        AssertHas(expected: HEAD_SHA, actual: upstream.Requests[autoMerge].Body);
    }

    [Fact]
    public async Task NothingButReadyAndAutoMergeIsWrittenAsync()
    {
        using RecordingHttpMessageHandler upstream = FullFlow();

        await this.FinaliseAsync(upstream);

        Assert.DoesNotContain(upstream.Requests, request =>
            request.Method != HttpMethod.Get && request.RequestUri != GraphQlUri
        );
    }

    [Fact]
    public async Task AReadyPullRequestIsNotMarkedReadyAgainAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(draft: false),
            static () => Commits(),
            static () => AllowsAutoMerge(),
            static () => BaseBranch(isProtected: true),
            static () => PullRequest(draft: false),
            static () => Json(AUTO_MERGE_ON)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.Finalised, actual: result.Outcome);
        Assert.Equal(expected: PrHandOffAutoMerge.On, actual: result.AutoMerge);
        Assert.Single(upstream.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ARepositoryWithoutAutoMergeIsLeftReadyAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(),
            static () => AllowsAutoMerge(allowed: false),
            static () => Json(READY)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.Finalised, actual: result.Outcome);
        Assert.Equal(expected: PrHandOffAutoMerge.Unavailable, actual: result.AutoMerge);
        Assert.Equal(expected: "the repository does not allow auto-merge", actual: result.AutoMergeReason);
        Assert.Equal(
            expected: REPOSITORY
                + "#93 was finalised; auto-merge not turned on: the repository does not allow auto-merge, so it is left ready for a human",
            actual: result.Message
        );
        Assert.Equal(expected: 4, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ABaseThatNeedsNothingIsLeftReadyAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(),
            static () => AllowsAutoMerge(),
            static () => BaseBranch(isProtected: false),
            static () => Json("[]"),
            static () => Json(READY)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.Finalised, actual: result.Outcome);
        Assert.Equal(expected: PrHandOffAutoMerge.NotArmed, actual: result.AutoMerge);
        Assert.Equal(expected: "the base branch requires no check and no review", actual: result.AutoMergeReason);
        Assert.Equal(expected: 6, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData("feat/55-something")]
    [InlineData("depends/update-xunit/2.9.3")]
    [InlineData("Dependabot/nuget/xunit-2.9.3")]
    [InlineData("dependabot")]
    [InlineData("my-dependabot/update")]
    public async Task ABranchThatIsNotDependabotsIsRefusedAsync(string branch)
    {
        using RecordingHttpMessageHandler upstream = Flow(() => PullRequest(branch: branch));

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "the head branch is not a Dependabot branch (dependabot/)");
        AssertNothingWritten(upstream);
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("someone/credfeto-workflow-mcp")]
    [InlineData(null)]
    public async Task AHeadInAnotherRepositoryIsRefusedAsync(string? headRepository)
    {
        using RecordingHttpMessageHandler upstream = Flow(() => PullRequest(headRepository: headRepository));

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "the head branch is not in the repository itself");
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task TheHeadRepositoryIgnoresCaseAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(headRepository: "Credfeto/Credfeto-Workflow-MCP"),
            static () => Commits(),
            static () => AllowsAutoMerge(allowed: false),
            static () => Json(READY)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.Finalised, actual: result.Outcome);
    }

    [Theory]
    [InlineData("octocat", "User")]
    [InlineData("prpixie", "User")]
    [InlineData("renovate[bot]", "Bot")]
    public async Task AnAuthorThatIsNotDependabotIsRefusedAsync(string login, string type)
    {
        using RecordingHttpMessageHandler upstream = Flow(() => PullRequest(login: login, type: type));

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "the pull request was not opened by Dependabot");
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task ACommitByAnotherAuthorIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(Commit(sha: OTHER_SHA, login: BOT), Commit(sha: HEAD_SHA, login: "octocat"))
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "the pull request has commits not authored by Dependabot");
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task ACommitGitHubMatchedToNoAccountIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(Commit(sha: OTHER_SHA, login: null), Commit(sha: HEAD_SHA, login: BOT))
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "the pull request has commits not authored by Dependabot");
    }

    // A Dependabot rebase replaces its commits with new ones, still its own
    [Fact]
    public async Task SeveralDependabotCommitsAreFinalisedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(Commit(sha: OTHER_SHA, login: BOT), Commit(sha: HEAD_SHA, login: "Dependabot[bot]")),
            static () => AllowsAutoMerge(allowed: false),
            static () => Json(READY)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.Finalised, actual: result.Outcome);
    }

    [Fact]
    public async Task CommitsEndingAtAnotherHeadAreRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(Commit(sha: OTHER_SHA, login: BOT))
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "head changed");
        AssertNothingWritten(upstream);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"author\":{\"login\":\"dependabot[bot]\"}}]")]
    public async Task CommitsThatCannotBeReadAreNotFinalisedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(), () => Json(json));

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFinalised, actual: result.Outcome);
        Assert.Equal(
            expected: REPOSITORY + "#93 was not finalised: could not read the pull request's commits",
            actual: result.Message
        );
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task ACommitsReadThatFailsIsNotFinalisedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Responses.Status(HttpStatusCode.InternalServerError)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFinalised, actual: result.Outcome);
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task AClosedPullRequestIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(state: "closed"),
            static () => Commits()
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "not open");
        AssertNothingWritten(upstream);
    }

    [Theory]
    [InlineData("Blocked", "Blocked label")]
    [InlineData("on hold", "On Hold label")]
    public async Task AHeldPullRequestIsRefusedAsync(string label, string rule)
    {
        using RecordingHttpMessageHandler upstream = Flow(
            () => PullRequest(labels: "{\"name\":\"dependencies\"},{\"name\":\"" + label + "\"}"),
            static () => Commits()
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: rule);
        AssertNothingWritten(upstream);
    }

    [Theory]
    [InlineData(PrChecksVerdict.Failed, "required checks failed")]
    [InlineData(PrChecksVerdict.Pending, "required checks pending")]
    [InlineData(PrChecksVerdict.NoChecks, "no checks")]
    public async Task RequiredChecksThatHaveNotPassedAreRefusedAsync(PrChecksVerdict verdict, string rule)
    {
        this.Checks(verdict: verdict, sha: HEAD_SHA);
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(), static () => Commits());

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: rule);
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task ChecksForAnotherHeadAreRefusedAsync()
    {
        this.Checks(verdict: PrChecksVerdict.Passed, sha: OTHER_SHA);
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(), static () => Commits());

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "head changed");
        AssertNothingWritten(upstream);
    }

    [Fact]
    public async Task TheDependencyChecksComeBeforeTheRequiredChecksAsync()
    {
        this.Checks(verdict: PrChecksVerdict.Failed, sha: HEAD_SHA);
        using RecordingHttpMessageHandler upstream = Flow(static () => PullRequest(branch: "feat/1-x"));

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        AssertRefused(result: result, rule: "the head branch is not a Dependabot branch (dependabot/)");
        await this
            ._prChecks.DidNotReceiveWithAnyArgs()
            .ReadAsync(
                repository: default!,
                pullRequest: default,
                sha: default,
                branch: default,
                all: default,
                cancellationToken: this.CancellationToken()
            );
    }

    [Fact]
    public async Task AMissingPullRequestIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => Responses.Status(HttpStatusCode.NotFound));

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFound, actual: result.Outcome);
        Assert.Contains(
            expectedSubstring: REPOSITORY + "#93",
            actualString: result.Message,
            comparisonType: StringComparison.Ordinal
        );
        AssertNothingWritten(upstream);
    }

    [Theory]
    [InlineData("{\"state\":\"open\"}")]
    [InlineData("null")]
    [InlineData(
        "{\"node_id\":\"PR_1\",\"state\":\"open\",\"draft\":true,\"head\":{\"ref\":\"depends/x\",\"sha\":\"0123456789abcdef0123456789abcdef01234567\"},\"base\":{\"ref\":\"main\",\"repo\":{\"full_name\":\"credfeto/credfeto-workflow-mcp\"}}}"
    )]
    public async Task AnIncompletePullRequestIsNotFinalisedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = Flow(() => Json(json));

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFinalised, actual: result.Outcome);
        Assert.Equal(
            expected: REPOSITORY + "#93 was not finalised: could not read the pull request",
            actual: result.Message
        );
        Assert.Equal(expected: [], actual: result.StepsDone);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task APullRequestReadThatCannotReachGitHubIsNotFinalisedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => TransportFails());

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFinalised, actual: result.Outcome);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ARefusedMarkReadyIsNotFinalisedAndLeavesAutoMergeOffAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(),
            static () => AllowsAutoMerge(),
            static () => BaseBranch(isProtected: true),
            static () => Json(GRAPHQL_ERROR)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFinalised, actual: result.Outcome);
        Assert.Equal(
            expected: REPOSITORY
                + "#93 was not finalised: step failed: marked ready for review (GitHub refused the change)",
            actual: result.Message
        );
        Assert.Equal(expected: [], actual: result.StepsDone);
        Assert.Equal(expected: 5, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AMarkReadyThatCannotReachGitHubMayHaveBeenFinalisedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(),
            static () => AllowsAutoMerge(),
            static () => BaseBranch(isProtected: true),
            static () => TransportFails()
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.MayHaveBeenFinalised, actual: result.Outcome);
        Assert.Equal(expected: [], actual: result.StepsDone);
    }

    [Fact]
    public async Task AMovedHeadLeavesAutoMergeOffAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(),
            static () => AllowsAutoMerge(),
            static () => BaseBranch(isProtected: true),
            static () => Json(READY),
            static () => PullRequest(sha: OTHER_SHA)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFinalised, actual: result.Outcome);
        Assert.Equal(
            expected: REPOSITORY
                + "#93 was not finalised: the head changed or could not be read again, so auto-merge was not turned on",
            actual: result.Message
        );
        Assert.Equal(expected: ["marked ready for review"], actual: result.StepsDone);
        Assert.Equal(expected: 6, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ARefusedAutoMergeIsNotFinalisedWithReadyDoneAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => PullRequest(),
            static () => Commits(),
            static () => AllowsAutoMerge(),
            static () => BaseBranch(isProtected: true),
            static () => Json(READY),
            static () => PullRequest(),
            static () => Json(GRAPHQL_ERROR)
        );

        PrFinaliseDependencyResult result = await this.FinaliseAsync(upstream);

        Assert.Equal(expected: PrFinaliseDependencyOutcome.NotFinalised, actual: result.Outcome);
        Assert.Equal(
            expected: REPOSITORY
                + "#93 was not finalised: step failed: auto-merge turned on (GitHub refused the change)",
            actual: result.Message
        );
        Assert.Equal(expected: ["marked ready for review"], actual: result.StepsDone);
    }

    [Theory]
    [InlineData("not-a-repository", PR)]
    [InlineData(REPOSITORY, 0)]
    public async Task InvalidArgumentsAreRefusedBeforeAnyRequestAsync(string repository, int pullRequest)
    {
        using RecordingHttpMessageHandler upstream = Flow();

        await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.FinaliseAsync(upstream: upstream, repository: repository, pullRequest: pullRequest)
        );

        Assert.Empty(upstream.Requests);
    }
}
