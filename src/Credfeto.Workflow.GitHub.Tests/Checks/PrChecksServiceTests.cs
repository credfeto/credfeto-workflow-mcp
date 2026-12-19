using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Checks;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Checks;

public sealed class PrChecksServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string SHA = "0123456789abcdef0123456789abcdef01234567";
    private const string BASE_SHA = "fedcba9876543210fedcba9876543210fedcba98";
    private const long APP_ID = 15368;
    private const long OTHER_APP_ID = 999;
    private const string COMPLETED_AT = "2026-01-01T00:00:00Z";
    private const string UPDATED_AT = "2026-01-02T00:00:00Z";
    private const string REPOSITORY_JSON = """{"full_name":"credfeto/credfeto-workflow-mcp","default_branch":"main"}""";
    private const string NO_RUNS = """{"check_runs":[]}""";
    private const string NO_STATUSES = """{"statuses":[]}""";
    private const string ACTIONS_JOB_URL = "https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456";

    private static readonly IReadOnlyList<RequiredCheck> NothingRequired = [];

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(1, SHA, null)]
    [InlineData(1, null, "main")]
    [InlineData(null, SHA, "main")]
    [InlineData(1, SHA, "main")]
    public async Task ReadAsyncRejectsAnythingButExactlyOneTargetAsync(int? pullRequest, string? sha, string? branch)
    {
        ParameterValidationException exception = await this.AssertInvalidAsync(
            repository: REPOSITORY,
            pullRequest: pullRequest,
            sha: sha,
            branch: branch
        );

        Assert.Equal(expected: "pr", actual: exception.ParameterName);
        Assert.Equal(expected: "exactly one of pr, sha or branch must be given", actual: exception.Rule);
    }

    [Fact]
    public async Task ReadRequiredOnlyAsyncReturnsTheBranchRequiredCheckNamesWithoutJudgingAnythingAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond();
        BranchRequiredChecksResponse expected = new(Repo: REPOSITORY, Branch: "main", Checks: ["build", "lint"]);
        IRequiredChecksReader reader = RequiredNamesReader(expected);

        BranchRequiredChecksResponse actual = await this.ReadRequiredOnlyAsync(
            upstream: upstream,
            reader: reader,
            repository: REPOSITORY,
            pullRequest: null,
            sha: null,
            branch: "main",
            all: false
        );

        Assert.Same(expected: expected, actual: actual);
        Assert.Empty(upstream.Requests);
        await reader
            .DidNotReceiveWithAnyArgs()
            .ReadRequiredChecksAsync(
                repository: default!,
                branch: default!,
                cancellationToken: this.CancellationToken()
            );
        await reader
            .DidNotReceiveWithAnyArgs()
            .ReadBranchAsync(repository: default!, branch: default!, cancellationToken: this.CancellationToken());
    }

    [Fact]
    public async Task ReadRequiredOnlyAsyncPassesOnTheReadersFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond();
        BranchNotFoundException failure = new("the branch main was not found in " + REPOSITORY);
        IRequiredChecksReader reader = GetSubstitute<IRequiredChecksReader>();
        Configure(
            call: reader.ReadRequiredCheckNamesAsync(
                repository: REPOSITORY,
                branch: "main",
                cancellationToken: Arg.Any<CancellationToken>()
            ),
            result: ValueTask.FromException<BranchRequiredChecksResponse>(failure)
        );

        BranchNotFoundException exception = await Assert.ThrowsAsync<BranchNotFoundException>(() =>
            this.ReadRequiredOnlyAsync(
                    upstream: upstream,
                    reader: reader,
                    repository: REPOSITORY,
                    pullRequest: null,
                    sha: null,
                    branch: "main",
                    all: false
                )
                .AsTask()
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Theory]
    [InlineData(1, null, false)]
    [InlineData(null, SHA, false)]
    [InlineData(null, null, true)]
    public async Task ReadRequiredOnlyAsyncRejectsAnythingButABranchAsync(int? pullRequest, string? sha, bool all)
    {
        ParameterValidationException exception = await this.AssertRequiredOnlyInvalidAsync(
            repository: REPOSITORY,
            pullRequest: pullRequest,
            sha: sha,
            branch: "main",
            all: all
        );

        Assert.Equal(expected: "requiredOnly", actual: exception.ParameterName);
        Assert.Equal(
            expected: "only a branch can be given with requiredOnly, not pr, sha or all",
            actual: exception.Rule
        );
    }

    [Fact]
    public async Task ReadRequiredOnlyAsyncRejectsAMissingBranchAsync()
    {
        ParameterValidationException exception = await this.AssertRequiredOnlyInvalidAsync(
            repository: REPOSITORY,
            pullRequest: null,
            sha: null,
            branch: null,
            all: false
        );

        Assert.Equal(expected: "branch", actual: exception.ParameterName);
        Assert.Equal(expected: "must be given with requiredOnly", actual: exception.Rule);
    }

    [Fact]
    public async Task ReadRequiredOnlyAsyncRejectsAnInvalidRepositoryBeforeTheTargetAsync()
    {
        ParameterValidationException exception = await this.AssertRequiredOnlyInvalidAsync(
            repository: "not-a-repository",
            pullRequest: 1,
            sha: null,
            branch: null,
            all: false
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ReadAsyncRejectsAPullRequestNumberThatIsNotAboveZeroAsync(int pullRequest)
    {
        ParameterValidationException exception = await this.AssertInvalidAsync(
            repository: REPOSITORY,
            pullRequest: pullRequest,
            sha: null,
            branch: null
        );

        Assert.Equal(expected: "pullRequest", actual: exception.ParameterName);
        Assert.Equal(expected: "must be above 0", actual: exception.Rule);
    }

    [Fact]
    public async Task ReadAsyncRejectsAnInvalidShaAsync()
    {
        ParameterValidationException exception = await this.AssertInvalidAsync(
            repository: REPOSITORY,
            pullRequest: null,
            sha: "not-a-sha",
            branch: null
        );

        Assert.Equal(expected: "sha", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData("-bad")]
    [InlineData("HEAD")]
    public async Task ReadAsyncRejectsAnInvalidBranchAsync(string branch)
    {
        ParameterValidationException exception = await this.AssertInvalidAsync(
            repository: REPOSITORY,
            pullRequest: null,
            sha: null,
            branch: branch
        );

        Assert.Equal(expected: "branch", actual: exception.ParameterName);
    }

    [Fact]
    public async Task ReadAsyncRejectsAnInvalidRepositoryAsync()
    {
        ParameterValidationException exception = await this.AssertInvalidAsync(
            repository: "not-a-repository",
            pullRequest: null,
            sha: SHA,
            branch: null
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
    }

    [Fact]
    public async Task ReadAsyncJudgesAPullRequestByTheRulesOfItsBaseBranchAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(PullRequestJson(headSha: "\"" + SHA + "\"", baseRef: "\"main\"")),
            () => Responses.Json(Runs(Run(id: 1, name: "build", conclusion: "success"))),
            () => Responses.Json(NO_STATUSES)
        );
        IRequiredChecksReader reader = Reader(NothingRequired);

        PrChecksResponse response = await this.CreateService(upstream: upstream, reader: reader)
            .ReadAsync(
                repository: REPOSITORY,
                pullRequest: 80,
                sha: null,
                branch: null,
                all: false,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: REPOSITORY, actual: response.Repo);
        Assert.Equal(expected: SHA, actual: response.Sha);
        Assert.Equal(expected: PrChecksVerdict.Passed, actual: response.Verdict);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertRequested(upstream: upstream, index: 0, relativeUri: "repos/" + REPOSITORY + "/pulls/80");
        AssertChecksRequested(upstream: upstream, sha: SHA, firstIndex: 1);
        await reader
            .Received(1)
            .ReadRequiredChecksAsync(
                repository: REPOSITORY,
                branch: "main",
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task ReadAsyncJudgesACommitByTheRulesOfTheDefaultBranchAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(REPOSITORY_JSON),
            () => Responses.Json(NO_RUNS),
            () => Responses.Json(NO_STATUSES)
        );
        IRequiredChecksReader reader = Reader(NothingRequired);

        PrChecksResponse response = await this.CreateService(upstream: upstream, reader: reader)
            .ReadAsync(
                repository: REPOSITORY,
                pullRequest: null,
                sha: SHA.ToUpperInvariant(),
                branch: null,
                all: false,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: SHA, actual: response.Sha);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertRequested(upstream: upstream, index: 0, relativeUri: "repos/" + REPOSITORY);
        AssertChecksRequested(upstream: upstream, sha: SHA, firstIndex: 1);
        await reader
            .Received(1)
            .ReadRequiredChecksAsync(
                repository: REPOSITORY,
                branch: "main",
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task ReadAsyncJudgesABranchByItsOwnRulesAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(NO_RUNS),
            () => Responses.Json(NO_STATUSES)
        );
        IRequiredChecksReader reader = Reader(NothingRequired);
        ConfigureBranch(reader: reader, sha: SHA);

        PrChecksResponse response = await this.CreateService(upstream: upstream, reader: reader)
            .ReadAsync(
                repository: REPOSITORY,
                pullRequest: null,
                sha: null,
                branch: "feature/checks",
                all: false,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: SHA, actual: response.Sha);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        AssertChecksRequested(upstream: upstream, sha: SHA, firstIndex: 0);
        await reader
            .Received(1)
            .ReadBranchAsync(
                repository: REPOSITORY,
                branch: "feature/checks",
                cancellationToken: Arg.Any<CancellationToken>()
            );
        await reader
            .Received(1)
            .ReadRequiredChecksAsync(
                repository: REPOSITORY,
                branch: "feature/checks",
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task ReadAsyncReportsAPullRequestThatWasNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Status(HttpStatusCode.NotFound));

        PullRequestNotFoundException exception = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.CreateService(upstream: upstream, reader: Reader(NothingRequired))
                .ReadAsync(
                    repository: REPOSITORY,
                    pullRequest: 80,
                    sha: null,
                    branch: null,
                    all: false,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: "pull request " + REPOSITORY + "#80 was not found", actual: exception.Message);
        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task ReadAsyncReportsARepositoryThatWasNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Status(HttpStatusCode.NotFound));

        RepositoryNotFoundException exception = await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.CreateService(upstream: upstream, reader: Reader(NothingRequired))
                .ReadAsync(
                    repository: REPOSITORY,
                    pullRequest: null,
                    sha: SHA,
                    branch: null,
                    all: false,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the repository " + REPOSITORY + " was not found, or the caller cannot see it",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task ReadAsyncReportsACommitThatWasNotFoundAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(REPOSITORY_JSON),
            () => Responses.Status(statusCode)
        );

        CommitNotFoundException exception = await Assert.ThrowsAsync<CommitNotFoundException>(() =>
            this.ReadCommitAsync(upstream: upstream, required: NothingRequired).AsTask()
        );

        Assert.Equal(expected: "the commit " + SHA + " was not found in " + REPOSITORY, actual: exception.Message);
    }

    [Fact]
    public async Task ReadAsyncReportsAFailedCheckRunsReadAsUnreadableAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(REPOSITORY_JSON),
            () => Responses.Status(HttpStatusCode.Unauthorized)
        );

        PrChecksUnreadableException exception = await this.AssertUnreadableAsync(
            upstream: upstream,
            required: NothingRequired
        );

        Assert.Equal(
            expected: "could not read the checks of " + REPOSITORY + " commit " + SHA,
            actual: exception.Message
        );
        HttpRequestException inner = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(expected: HttpStatusCode.Unauthorized, actual: inner.StatusCode);
    }

    [Fact]
    public async Task ReadAsyncReportsAFailedStatusReadAsUnreadableAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(REPOSITORY_JSON),
            () => Responses.Json(NO_RUNS),
            () => Responses.Status(HttpStatusCode.InternalServerError)
        );

        PrChecksUnreadableException exception = await this.AssertUnreadableAsync(
            upstream: upstream,
            required: NothingRequired
        );

        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task ReadAsyncReportsAPullRequestReadThatFailedAsUnreadableAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Status(HttpStatusCode.Unauthorized));

        PrChecksUnreadableException exception = await Assert.ThrowsAsync<PrChecksUnreadableException>(() =>
            this.CreateService(upstream: upstream, reader: Reader(NothingRequired))
                .ReadAsync(
                    repository: REPOSITORY,
                    pullRequest: 80,
                    sha: null,
                    branch: null,
                    all: false,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "could not read the checks of " + REPOSITORY + " pull request #80",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task ReadAsyncReportsAResponseThatIsNotJsonAsUnreadableAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Html("<html></html>"));

        PrChecksUnreadableException exception = await this.AssertUnreadableAsync(
            upstream: upstream,
            required: NothingRequired
        );

        Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Theory]
    [InlineData("\"ABCDEF0123456789ABCDEF0123456789ABCDEF01\"")]
    [InlineData("\"0123\"")]
    [InlineData("null")]
    public async Task ReadAsyncRejectsAPullRequestWithAnInvalidHeadAsync(string headSha)
    {
        using RecordingHttpMessageHandler upstream = Respond(() =>
            Responses.Json(PullRequestJson(headSha: headSha, baseRef: "\"main\""))
        );

        PrChecksUnreadableException exception = await this.AssertPullRequestUnreadableAsync(upstream);

        AssertInnerMessage(exception: exception, expected: "GitHub returned an invalid head commit");
    }

    [Fact]
    public async Task ReadAsyncRejectsAPullRequestWithNoHeadAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json("""{"base":{"ref":"main"}}"""));

        PrChecksUnreadableException exception = await this.AssertPullRequestUnreadableAsync(upstream);

        AssertInnerMessage(exception: exception, expected: "GitHub returned an invalid head commit");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    public async Task ReadAsyncRejectsAPullRequestWithNoBaseBranchAsync(string baseRef)
    {
        using RecordingHttpMessageHandler upstream = Respond(() =>
            Responses.Json(PullRequestJson(headSha: "\"" + SHA + "\"", baseRef: baseRef))
        );

        PrChecksUnreadableException exception = await this.AssertPullRequestUnreadableAsync(upstream);

        AssertInnerMessage(exception: exception, expected: "GitHub returned no branch to read the required checks of");
    }

    [Fact]
    public async Task ReadAsyncRejectsAPullRequestWithNoBaseAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() =>
            Responses.Json("{\"head\":{\"sha\":\"" + SHA + "\"}}")
        );

        PrChecksUnreadableException exception = await this.AssertPullRequestUnreadableAsync(upstream);

        AssertInnerMessage(exception: exception, expected: "GitHub returned no branch to read the required checks of");
    }

    [Fact]
    public async Task ReadAsyncRejectsAPullRequestWithAnInvalidBaseBranchAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() =>
            Responses.Json(PullRequestJson(headSha: "\"" + SHA + "\"", baseRef: "\"-bad\""))
        );

        PrChecksUnreadableException exception = await this.AssertPullRequestUnreadableAsync(upstream);

        GitHubInvalidResponseException inner = AssertInnerMessage(
            exception: exception,
            expected: "GitHub returned an invalid branch to read the required checks of"
        );
        Assert.IsType<ParameterValidationException>(inner.InnerException);
    }

    [Theory]
    [InlineData(
        """{"full_name":"credfeto/credfeto-workflow-mcp"}""",
        "GitHub returned no branch to read the required checks of"
    )]
    [InlineData(
        """{"full_name":"credfeto/credfeto-workflow-mcp","default_branch":""}""",
        "GitHub returned no branch to read the required checks of"
    )]
    [InlineData(
        """{"full_name":"credfeto/credfeto-workflow-mcp","default_branch":"HEAD"}""",
        "GitHub returned an invalid branch to read the required checks of"
    )]
    public async Task ReadAsyncRejectsARepositoryWithAnInvalidDefaultBranchAsync(string repositoryJson, string expected)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(repositoryJson));

        PrChecksUnreadableException exception = await this.AssertUnreadableAsync(
            upstream: upstream,
            required: NothingRequired
        );

        AssertInnerMessage(exception: exception, expected: expected);
    }

    [Fact]
    public async Task ReadAsyncRejectsABranchWithAnInvalidHeadAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond();
        IRequiredChecksReader reader = Reader(NothingRequired);
        ConfigureBranch(reader: reader, sha: "not-a-sha");

        PrChecksUnreadableException exception = await Assert.ThrowsAsync<PrChecksUnreadableException>(() =>
            this.CreateService(upstream: upstream, reader: reader)
                .ReadAsync(
                    repository: REPOSITORY,
                    pullRequest: null,
                    sha: null,
                    branch: "main",
                    all: false,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "could not read the checks of " + REPOSITORY + " branch main",
            actual: exception.Message
        );
        AssertInnerMessage(exception: exception, expected: "GitHub returned an invalid head commit");
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("""{"check_runs":[null]}""", NO_STATUSES, "GitHub returned an empty check run")]
    [InlineData(NO_RUNS, """{"statuses":[null]}""", "GitHub returned an empty commit status")]
    [InlineData("""{"check_runs":[{"id":1}]}""", NO_STATUSES, "GitHub returned a check run without a name")]
    [InlineData("""{"check_runs":[{"id":1,"name":""}]}""", NO_STATUSES, "GitHub returned a check run without a name")]
    [InlineData("""{"check_runs":[{"name":"build"}]}""", NO_STATUSES, "GitHub returned a check run without an id")]
    [InlineData(
        NO_RUNS,
        """{"statuses":[{"id":1,"state":"success"}]}""",
        "GitHub returned a commit status without a name"
    )]
    [InlineData(
        NO_RUNS,
        """{"statuses":[{"context":"build","state":"success"}]}""",
        "GitHub returned a commit status without an id"
    )]
    [InlineData("""{"check_runs":null}""", NO_STATUSES, "GitHub returned a page with no items list")]
    [InlineData(NO_RUNS, """{"statuses":null}""", "GitHub returned a page with no items list")]
    public async Task ReadAsyncRejectsAnInvalidCheckAsync(string runs, string statuses, string expected)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(REPOSITORY_JSON),
            () => Responses.Json(runs),
            () => Responses.Json(statuses)
        );

        PrChecksUnreadableException exception = await this.AssertUnreadableAsync(
            upstream: upstream,
            required: NothingRequired
        );

        AssertInnerMessage(exception: exception, expected: expected);
    }

    [Fact]
    public async Task ReadAsyncJudgesEveryReportedCheckWhenNothingIsRequiredAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(
                Run(id: 1, name: "build", conclusion: "success"),
                Run(id: 2, name: "test", conclusion: "failure"),
                Run(id: 3, name: "lint", conclusion: null),
                Run(id: 4, name: "docs", conclusion: "skipped"),
                Run(id: 5, name: "format", conclusion: "neutral"),
                Run(id: 6, name: "deploy", conclusion: "cancelled"),
                Run(id: 7, name: "coverage", conclusion: "")
            ),
            statuses: Statuses(
                Status(id: 11, context: "ci/passed", state: "success"),
                Status(id: 12, context: "ci/pending", state: "pending"),
                Status(id: 13, context: "ci/error", state: "error"),
                Status(id: 14, context: "ci/failure", state: "failure")
            ),
            all: false
        );

        PrCheckResult[] expected =
        [
            RunResult(name: "build", verdict: PrChecksVerdict.Passed, runId: 1),
            StatusResult(name: "ci/error", verdict: PrChecksVerdict.Failed, runId: 13),
            StatusResult(name: "ci/failure", verdict: PrChecksVerdict.Failed, runId: 14),
            StatusResult(name: "ci/passed", verdict: PrChecksVerdict.Passed, runId: 11),
            StatusResult(name: "ci/pending", verdict: PrChecksVerdict.Pending, runId: null),
            RunResult(name: "coverage", verdict: PrChecksVerdict.Pending, runId: null),
            RunResult(name: "deploy", verdict: PrChecksVerdict.Failed, runId: 6),
            RunResult(name: "docs", verdict: PrChecksVerdict.Passed, runId: 4),
            RunResult(name: "format", verdict: PrChecksVerdict.Passed, runId: 5),
            RunResult(name: "lint", verdict: PrChecksVerdict.Pending, runId: null, status: "in_progress"),
            RunResult(name: "test", verdict: PrChecksVerdict.Failed, runId: 2),
        ];

        Assert.Equal(expected: PrChecksVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: expected, actual: response.Checks);
        Assert.Equal(expected: 4, actual: response.Passed);
        Assert.Equal(expected: 4, actual: response.Failed);
        Assert.Equal(expected: 3, actual: response.Pending);
        Assert.Equal(expected: 0, actual: response.NotReported);
        Assert.Equal(expected: 1, actual: response.RunningCheckRuns);
    }

    [Fact]
    public async Task ReadAsyncTellsARequiredCheckThatHasNotReportedFromOneStillRunningAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: null), new(Name: "deploy", AppId: null)],
            runs: Runs(Run(id: 1, name: "build", conclusion: null)),
            statuses: NO_STATUSES,
            all: false
        );

        PrCheckResult[] expected =
        [
            new(
                Name: "build",
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: true,
                Reported: true,
                Kind: PrCheckKind.CheckRun,
                AppId: APP_ID,
                Status: "in_progress"
            ),
            new(
                Name: "deploy",
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: true,
                Reported: false,
                Kind: null
            ),
        ];

        Assert.Equal(expected: expected, actual: response.Checks);
        Assert.Equal(expected: 2, actual: response.Pending);
        Assert.Equal(expected: 1, actual: response.NotReported);
        Assert.Equal(expected: 1, actual: response.RunningCheckRuns);
    }

    [Fact]
    public async Task ReadAsyncCountsEveryCheckRunStillRunningOnTheCommitAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: null)],
            runs: Runs(
                RunWithStatus(id: 1, name: "build", status: "queued"),
                RunWithStatus(id: 2, name: "build", status: "in_progress"),
                RunWithStatus(id: 3, name: "push-only", status: "waiting"),
                RunWithStatus(id: 4, name: "push-only", status: "pending"),
                RunWithStatus(id: 5, name: "other", status: "requested"),
                RunWithStatus(id: 6, name: "other", status: "completed"),
                RunWithStatus(id: 7, name: "other", status: "unknown"),
                Run(id: 8, name: "lint", conclusion: "success"),
                """{"id":9,"name":"done","status":"in_progress","conclusion":"failure","app":{"id":15368}}""",
                """{"id":10,"name":"nostatus","conclusion":null,"app":{"id":15368}}"""
            ),
            statuses: Statuses(Status(id: 11, context: "ci/pending", state: "pending")),
            all: false
        );

        Assert.Equal(expected: 5, actual: response.RunningCheckRuns);
        Assert.Equal(expected: 0, actual: response.NotReported);
    }

    [Fact]
    public async Task ReadAsyncIsPendingWhenNothingFailedButSomethingIsPendingAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(Run(id: 1, name: "build", conclusion: "success"), Run(id: 2, name: "test", conclusion: null)),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(expected: PrChecksVerdict.Pending, actual: response.Verdict);
    }

    [Fact]
    public async Task ReadAsyncReportsNoChecksWhenNothingReportedEvenIfChecksAreRequiredAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: null)],
            runs: NO_RUNS,
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(expected: PrChecksVerdict.NoChecks, actual: response.Verdict);
        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(
            expected: new PrCheckResult(
                Name: "build",
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: true,
                Reported: false,
                Kind: null
            ),
            actual: check
        );
        Assert.Equal(expected: 1, actual: response.Pending);
    }

    [Fact]
    public async Task ReadAsyncOnlyJudgesTheRequiredChecksAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: null), new(Name: "deploy", AppId: null)],
            runs: Runs(
                Run(id: 1, name: "build", conclusion: "success"),
                Run(id: 2, name: "extra", conclusion: "failure")
            ),
            statuses: NO_STATUSES,
            all: false
        );

        PrCheckResult[] expected =
        [
            new(
                Name: "build",
                Verdict: PrChecksVerdict.Passed,
                CompletedAt: COMPLETED_AT,
                RunId: 1,
                Required: true,
                Reported: true,
                Kind: PrCheckKind.CheckRun,
                AppId: APP_ID,
                Status: "completed"
            ),
            new(
                Name: "deploy",
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: true,
                Reported: false,
                Kind: null
            ),
        ];

        Assert.Equal(expected: PrChecksVerdict.Pending, actual: response.Verdict);
        Assert.Equal(expected: expected, actual: response.Checks);
    }

    [Fact]
    public async Task ReadAsyncJudgesTheRequiredAndEveryOtherReportedCheckWhenAllAreAskedForAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: APP_ID)],
            runs: Runs(
                Run(id: 1, name: "build", conclusion: "success"),
                Run(id: 2, name: "build", conclusion: "failure", appId: OTHER_APP_ID),
                Run(id: 3, name: "extra", conclusion: "failure", appId: OTHER_APP_ID)
            ),
            statuses: NO_STATUSES,
            all: true
        );

        Assert.Equal(expected: PrChecksVerdict.Failed, actual: response.Verdict);
        Assert.Equal(
            expected:
            [
                new(
                    Name: "build (app 15368)",
                    Verdict: PrChecksVerdict.Passed,
                    CompletedAt: COMPLETED_AT,
                    RunId: 1,
                    Required: true,
                    Reported: true,
                    Kind: PrCheckKind.CheckRun,
                    AppId: APP_ID,
                    Status: "completed"
                ),
                new PrCheckResult(
                    Name: "extra",
                    Verdict: PrChecksVerdict.Failed,
                    CompletedAt: COMPLETED_AT,
                    RunId: 3,
                    Required: false,
                    Reported: true,
                    Kind: PrCheckKind.CheckRun,
                    AppId: OTHER_APP_ID,
                    Status: "completed"
                ),
            ],
            actual: response.Checks
        );
    }

    [Fact]
    public async Task ReadAsyncOnlyMeetsAPinnedCheckWithTheRunsOfItsAppAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: APP_ID)],
            runs: Runs(Run(id: 1, name: "build", conclusion: "success", appId: OTHER_APP_ID)),
            statuses: Statuses(Status(id: 2, context: "build", state: "success")),
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(
            expected: new PrCheckResult(
                Name: "build (app 15368)",
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: true,
                Reported: false,
                Kind: null
            ),
            actual: check
        );
    }

    [Fact]
    public async Task ReadAsyncFailsAPinnedCheckWhenAStatusOfTheSameNameFailedAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: APP_ID)],
            runs: Runs(Run(id: 1, name: "build", conclusion: "success")),
            statuses: Statuses(Status(id: 2, context: "build", state: "failure")),
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(
            expected: new PrCheckResult(
                Name: "build (app 15368)",
                Verdict: PrChecksVerdict.Failed,
                CompletedAt: UPDATED_AT,
                RunId: 2,
                Required: true,
                Reported: true,
                Kind: PrCheckKind.Status
            ),
            actual: check
        );
    }

    [Fact]
    public async Task ReadAsyncJudgesAnUnpinnedCheckByItsWorstReportAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: null)],
            runs: Runs(
                Run(id: 1, name: "build", conclusion: "success"),
                Run(id: 2, name: "build", conclusion: "failure", appId: OTHER_APP_ID),
                Run(id: 3, name: "build", conclusion: "failure", appId: 7)
            ),
            statuses: Statuses(Status(id: 4, context: "build", state: "pending")),
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(
            expected: new PrCheckResult(
                Name: "build",
                Verdict: PrChecksVerdict.Failed,
                CompletedAt: COMPLETED_AT,
                RunId: 3,
                Required: true,
                Reported: true,
                Kind: PrCheckKind.CheckRun,
                AppId: 7,
                Status: "completed"
            ),
            actual: check
        );
    }

    [Fact]
    public async Task ReadAsyncJudgesAnUnpinnedCheckAsPendingWhenItsWorstReportIsPendingAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: null)],
            runs: Runs(Run(id: 1, name: "build", conclusion: "success")),
            statuses: Statuses(Status(id: 2, context: "build", state: "pending")),
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(
            expected: new PrCheckResult(
                Name: "build",
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: true,
                Reported: true,
                Kind: PrCheckKind.Status
            ),
            actual: check
        );
    }

    [Theory]
    [InlineData("failure", "success", PrChecksVerdict.Passed, 2)]
    [InlineData("failure", "skipped", PrChecksVerdict.Failed, 1)]
    [InlineData("success", "skipped", PrChecksVerdict.Passed, 1)]
    [InlineData("cancelled", "skipped", PrChecksVerdict.Failed, 1)]
    [InlineData("cancelled", "success", PrChecksVerdict.Passed, 2)]
    [InlineData("skipped", "cancelled", PrChecksVerdict.Failed, 2)]
    [InlineData("skipped", "skipped", PrChecksVerdict.Passed, 2)]
    [InlineData("success", "failure", PrChecksVerdict.Failed, 2)]
    public async Task ReadAsyncJudgesARepeatedRunByItsNewestReportAsync(
        string first,
        string second,
        PrChecksVerdict expectedVerdict,
        long expectedRunId
    )
    {
        // The newer run is listed first so the order of the response is shown not to matter
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(Run(id: 2, name: "build", conclusion: second), Run(id: 1, name: "build", conclusion: first)),
            statuses: NO_STATUSES,
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(expected: expectedVerdict, actual: check.Verdict);
        Assert.Equal(expected: expectedRunId, actual: check.RunId);
    }

    // The status is the newest run's, so a cancelled run newer than the one still going keeps its completed status
    [Theory]
    [InlineData(1, 2, "queued")]
    [InlineData(2, 1, "completed")]
    public async Task ReadAsyncJudgesACancelledRunAsPendingWhileARunOfTheSameCheckIsGoingAsync(
        long cancelledId,
        long runningId,
        string expectedStatus
    )
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "lint", AppId: APP_ID)],
            runs: Runs(
                Run(id: cancelledId, name: "lint", conclusion: "cancelled"),
                RunWithStatus(id: runningId, name: "lint", status: "queued")
            ),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(
            expected: new(
                Name: "lint (app 15368)",
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: true,
                Reported: true,
                Kind: PrCheckKind.CheckRun,
                AppId: APP_ID,
                Status: expectedStatus
            ),
            actual: Assert.Single(response.Checks)
        );
        Assert.Equal(expected: PrChecksVerdict.Pending, actual: response.Verdict);
    }

    [Fact]
    public async Task ReadAsyncJudgesACancelledRunThenASkippedRunAsPendingWhileARunOfTheSameCheckIsGoingAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(
                RunWithStatus(id: 1, name: "lint", status: "in_progress"),
                Run(id: 2, name: "lint", conclusion: "cancelled"),
                Run(id: 3, name: "lint", conclusion: "skipped")
            ),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(expected: PrChecksVerdict.Pending, actual: Assert.Single(response.Checks).Verdict);
    }

    [Fact]
    public async Task ReadAsyncFailsACancelledRunWhenNothingElseOfTheSameCheckIsGoingAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "lint", AppId: null)],
            runs: Runs(Run(id: 1, name: "lint", conclusion: "cancelled")),
            statuses: NO_STATUSES,
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(expected: PrChecksVerdict.Failed, actual: check.Verdict);
        Assert.Equal(expected: 1, actual: check.RunId);
        Assert.Equal(expected: PrChecksVerdict.Failed, actual: response.Verdict);
    }

    [Theory]
    [InlineData("lint", OTHER_APP_ID)]
    [InlineData("build", APP_ID)]
    public async Task ReadAsyncFailsACancelledRunWhileOnlyARunOfAnotherCheckIsGoingAsync(string name, long appId)
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(
                Run(id: 1, name: "lint", conclusion: "cancelled"),
                Run(id: 2, name: name, conclusion: null, appId: appId)
            ),
            statuses: NO_STATUSES,
            all: true
        );

        PrCheckResult lint = Assert.Single(collection: response.Checks, predicate: entry =>
            StringComparer.Ordinal.Equals(x: entry.Name, y: "lint")
        );
        Assert.Equal(expected: PrChecksVerdict.Failed, actual: lint.Verdict);
        Assert.Equal(expected: 1, actual: lint.RunId);
        Assert.Equal(expected: PrChecksVerdict.Failed, actual: response.Verdict);
    }

    [Fact]
    public async Task ReadAsyncKeepsCheckNamesOnOneLineAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build\u2028one", AppId: APP_ID)],
            runs: """{"check_runs":[{"id":1,"name":"build\u2028one","status":"completed","conclusion":"success","app":{"id":15368}}]}""",
            statuses: NO_STATUSES,
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(expected: "build one (app 15368)", actual: check.Name);
        Assert.Equal(expected: PrChecksVerdict.Passed, actual: check.Verdict);
    }

    [Fact]
    public async Task ReadAsyncTreatsARunWithNoAppAsUnpinnedAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: [new(Name: "build", AppId: APP_ID)],
            runs: """{"check_runs":[{"id":1,"name":"build","status":"completed","conclusion":"success"}]}""",
            statuses: NO_STATUSES,
            all: false
        );

        PrCheckResult check = Assert.Single(response.Checks);
        Assert.Equal(expected: PrChecksVerdict.Pending, actual: check.Verdict);
    }

    [Fact]
    public async Task ReadAsyncGivesTheAppAndStatusOfEveryCheckRunAndCountsThoseStillGoingAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(
                RunWithStatus(id: 1, name: "build", status: "queued"),
                Run(id: 2, name: "lint", conclusion: "success", appId: OTHER_APP_ID),
                RunWithStatus(id: 3, name: "deploy", status: "waiting")
            ),
            statuses: Statuses(Status(id: 4, context: "ci/legacy", state: "success")),
            all: true
        );

        PrCheckResult[] expected =
        [
            RunResult(name: "build", verdict: PrChecksVerdict.Pending, runId: null, status: "queued"),
            StatusResult(name: "ci/legacy", verdict: PrChecksVerdict.Passed, runId: 4),
            RunResult(name: "deploy", verdict: PrChecksVerdict.Pending, runId: null, status: "waiting"),
            Unrequired(
                name: "lint",
                verdict: PrChecksVerdict.Passed,
                runId: 2,
                completedAt: COMPLETED_AT,
                kind: PrCheckKind.CheckRun,
                appId: OTHER_APP_ID,
                status: "completed"
            ),
        ];

        Assert.Equal(expected: expected, actual: response.Checks);
        Assert.Equal(expected: 2, actual: response.RunningCheckRuns);
    }

    [Fact]
    public async Task ReadAsyncKeepsCheckRunStatusesOnOneLineAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: """{"check_runs":[{"id":1,"name":"build","status":"in\u2028progress","conclusion":null,"app":{"id":15368}}]}""",
            statuses: NO_STATUSES,
            all: true
        );

        Assert.Equal(expected: "in progress", actual: Assert.Single(response.Checks).Status);
    }

    [Theory]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456", 123, 456)]
    [InlineData("https://github.com/Credfeto/Credfeto-Workflow-MCP/actions/runs/9876543210/job/1", 9876543210, 1)]
    public async Task ReadAsyncGivesTheWorkflowRunAndJobOfAFinishedActionsCheckRunOfTheRepositoryAsync(
        string detailsUrl,
        long expectedWorkflowRunId,
        long expectedJobId
    )
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(Run(id: 7, name: "build", conclusion: "failure", detailsUrl: detailsUrl)),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(
            expected: new(
                Name: "build",
                Verdict: PrChecksVerdict.Failed,
                CompletedAt: COMPLETED_AT,
                RunId: 7,
                Required: false,
                Reported: true,
                Kind: PrCheckKind.CheckRun,
                WorkflowRunId: expectedWorkflowRunId,
                JobId: expectedJobId,
                AppId: APP_ID,
                Status: "completed"
            ),
            actual: Assert.Single(response.Checks)
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456")]
    [InlineData("https://example.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456")]
    [InlineData("https://github.com.example.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456")]
    [InlineData(" https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456")]
    [InlineData("https://github.com/credfeto/other-repository/actions/runs/123/job/456")]
    [InlineData("https://github.com/someone-else/credfeto-workflow-mcp/actions/runs/123/job/456")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp-fork/actions/runs/123/job/456")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456/summary")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456?pr=80")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/456\n")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/attempts/2/job/456")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/0/job/456")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/0")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/-123/job/456")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/99999999999999999999/job/456")]
    [InlineData("https://github.com/credfeto/credfeto-workflow-mcp/actions/runs/123/job/99999999999999999999")]
    [InlineData("https://ci.example.com/builds/123")]
    public async Task ReadAsyncGivesNoWorkflowRunOrJobForAFinishedCheckRunThatIsNotAnActionsJobOfTheRepositoryAsync(
        string? detailsUrl
    )
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(Run(id: 7, name: "build", conclusion: "failure", detailsUrl: detailsUrl)),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(
            expected: RunResult(name: "build", verdict: PrChecksVerdict.Failed, runId: 7),
            actual: Assert.Single(response.Checks)
        );
    }

    [Fact]
    public async Task ReadAsyncGivesNoWorkflowRunOrJobForACheckRunWithNoDetailsLinkAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(Run(id: 7, name: "build", conclusion: "success")),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(
            expected: RunResult(name: "build", verdict: PrChecksVerdict.Passed, runId: 7),
            actual: Assert.Single(response.Checks)
        );
    }

    [Fact]
    public async Task ReadAsyncGivesNoWorkflowRunOrJobForAnActionsCheckRunStillRunningAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(Run(id: 7, name: "build", conclusion: null, detailsUrl: ACTIONS_JOB_URL)),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(
            expected: RunResult(name: "build", verdict: PrChecksVerdict.Pending, runId: null, status: "in_progress"),
            actual: Assert.Single(response.Checks)
        );
    }

    [Fact]
    public async Task ReadAsyncGivesNoWorkflowRunOrJobForACancelledActionsCheckRunWhileARunOfTheSameCheckIsGoingAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: Runs(
                Run(id: 1, name: "build", conclusion: "cancelled", detailsUrl: ACTIONS_JOB_URL),
                RunWithStatus(id: 2, name: "build", status: "queued")
            ),
            statuses: NO_STATUSES,
            all: false
        );

        Assert.Equal(
            expected: RunResult(name: "build", verdict: PrChecksVerdict.Pending, runId: null, status: "queued"),
            actual: Assert.Single(response.Checks)
        );
    }

    [Fact]
    public async Task ReadAsyncGivesNoWorkflowRunOrJobForACommitStatusAsync()
    {
        PrChecksResponse response = await this.ReadCommitAsync(
            required: NothingRequired,
            runs: NO_RUNS,
            statuses: Statuses(Status(id: 7, context: "ci/legacy", state: "failure")),
            all: false
        );

        Assert.Equal(
            expected: StatusResult(name: "ci/legacy", verdict: PrChecksVerdict.Failed, runId: 7),
            actual: Assert.Single(response.Checks)
        );
    }

    [Fact]
    public async Task ReadAsyncReadsEveryPageOfCheckRunsAsync()
    {
        string secondPage =
            GitHubServices.ApiBaseUrl
            + "repos/"
            + REPOSITORY
            + "/commits/"
            + SHA
            + "/check-runs?per_page=100&filter=all&page=2";
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(REPOSITORY_JSON),
            () =>
                Responses.Json(
                    json: Runs(Run(id: 1, name: "build", conclusion: "success")),
                    nextLink: "<" + secondPage + ">; rel=\"next\""
                ),
            () => Responses.Json(Runs(Run(id: 2, name: "test", conclusion: "failure"))),
            () => Responses.Json(NO_STATUSES)
        );

        PrChecksResponse response = await this.ReadCommitAsync(upstream: upstream, required: NothingRequired);

        Assert.Equal(expected: 2, actual: response.Checks.Count);
        Assert.Equal(expected: PrChecksVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: new Uri(secondPage), actual: upstream.Requests[2].RequestUri);
    }

    private async Task<ParameterValidationException> AssertInvalidAsync(
        string repository,
        int? pullRequest,
        string? sha,
        string? branch
    )
    {
        using RecordingHttpMessageHandler upstream = Respond();
        IRequiredChecksReader reader = Reader(NothingRequired);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateService(upstream: upstream, reader: reader)
                .ReadAsync(
                    repository: repository,
                    pullRequest: pullRequest,
                    sha: sha,
                    branch: branch,
                    all: false,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Empty(upstream.Requests);
        await reader
            .DidNotReceive()
            .ReadRequiredChecksAsync(
                repository: Arg.Any<string>(),
                branch: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            );

        return exception;
    }

    private Task<PrChecksUnreadableException> AssertUnreadableAsync(
        RecordingHttpMessageHandler upstream,
        IReadOnlyList<RequiredCheck> required
    )
    {
        return Assert.ThrowsAsync<PrChecksUnreadableException>(() =>
            this.ReadCommitAsync(upstream: upstream, required: required).AsTask()
        );
    }

    private Task<PrChecksUnreadableException> AssertPullRequestUnreadableAsync(RecordingHttpMessageHandler upstream)
    {
        return Assert.ThrowsAsync<PrChecksUnreadableException>(() =>
            this.CreateService(upstream: upstream, reader: Reader(NothingRequired))
                .ReadAsync(
                    repository: REPOSITORY,
                    pullRequest: 80,
                    sha: null,
                    branch: null,
                    all: false,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );
    }

    private static GitHubInvalidResponseException AssertInnerMessage(
        PrChecksUnreadableException exception,
        string expected
    )
    {
        GitHubInvalidResponseException inner = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Equal(expected: expected, actual: inner.Message);

        return inner;
    }

    private async ValueTask<PrChecksResponse> ReadCommitAsync(
        IReadOnlyList<RequiredCheck> required,
        string runs,
        string statuses,
        bool all
    )
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(REPOSITORY_JSON),
            () => Responses.Json(runs),
            () => Responses.Json(statuses)
        );

        return await this.ReadCommitAsync(upstream: upstream, required: required, all: all);
    }

    private ValueTask<PrChecksResponse> ReadCommitAsync(
        RecordingHttpMessageHandler upstream,
        IReadOnlyList<RequiredCheck> required,
        bool all = false
    )
    {
        return this.CreateService(upstream: upstream, reader: Reader(required))
            .ReadAsync(
                repository: REPOSITORY,
                pullRequest: null,
                sha: SHA,
                branch: null,
                all: all,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<ParameterValidationException> AssertRequiredOnlyInvalidAsync(
        string repository,
        int? pullRequest,
        string? sha,
        string? branch,
        bool all
    )
    {
        using RecordingHttpMessageHandler upstream = Respond();
        IRequiredChecksReader reader = GetSubstitute<IRequiredChecksReader>();

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ReadRequiredOnlyAsync(
                    upstream: upstream,
                    reader: reader,
                    repository: repository,
                    pullRequest: pullRequest,
                    sha: sha,
                    branch: branch,
                    all: all
                )
                .AsTask()
        );

        Assert.Empty(upstream.Requests);
        await reader
            .DidNotReceiveWithAnyArgs()
            .ReadRequiredCheckNamesAsync(repository: default!, branch: default!, cancellationToken: default);

        return exception;
    }

    private ValueTask<BranchRequiredChecksResponse> ReadRequiredOnlyAsync(
        RecordingHttpMessageHandler upstream,
        IRequiredChecksReader reader,
        string repository,
        int? pullRequest,
        string? sha,
        string? branch,
        bool all
    )
    {
        return this.CreateService(upstream: upstream, reader: reader)
            .ReadRequiredOnlyAsync(
                repository: repository,
                pullRequest: pullRequest,
                sha: sha,
                branch: branch,
                all: all,
                cancellationToken: this.CancellationToken()
            );
    }

    private static IRequiredChecksReader RequiredNamesReader(BranchRequiredChecksResponse names)
    {
        IRequiredChecksReader reader = GetSubstitute<IRequiredChecksReader>();
        Configure(
            call: reader.ReadRequiredCheckNamesAsync(
                repository: REPOSITORY,
                branch: "main",
                cancellationToken: Arg.Any<CancellationToken>()
            ),
            result: new(names)
        );

        return reader;
    }

    private PrChecksService CreateService(RecordingHttpMessageHandler upstream, IRequiredChecksReader reader)
    {
        GitHubRestClient client = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(restClient: client, requiredChecksReader: reader);
    }

    private static IRequiredChecksReader Reader(IReadOnlyList<RequiredCheck> required)
    {
        IRequiredChecksReader reader = GetSubstitute<IRequiredChecksReader>();
        Configure(
            call: reader.ReadRequiredChecksAsync(
                repository: Arg.Any<string>(),
                branch: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            ),
            result: new(required)
        );

        return reader;
    }

    private static void ConfigureBranch(IRequiredChecksReader reader, string sha)
    {
        Configure(
            call: reader.ReadBranchAsync(
                repository: Arg.Any<string>(),
                branch: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            ),
            result: new(new BranchInfo(Sha: sha, Checks: []))
        );
    }

    private static void Configure<T>(ValueTask<T> call, ValueTask<T> result)
    {
        _ = call.Returns(result);
    }

    private static RecordingHttpMessageHandler Respond(params Func<HttpResponseMessage>[] responses)
    {
        return new(index => responses[index]());
    }

    private static void AssertRequested(RecordingHttpMessageHandler upstream, int index, string relativeUri)
    {
        Assert.Equal(
            expected: new Uri(GitHubServices.ApiBaseUrl + relativeUri),
            actual: upstream.Requests[index].RequestUri
        );
    }

    private static void AssertChecksRequested(RecordingHttpMessageHandler upstream, string sha, int firstIndex)
    {
        AssertRequested(
            upstream: upstream,
            index: firstIndex,
            relativeUri: "repos/" + REPOSITORY + "/commits/" + sha + "/check-runs?per_page=100&filter=all"
        );
        AssertRequested(
            upstream: upstream,
            index: firstIndex + 1,
            relativeUri: "repos/" + REPOSITORY + "/commits/" + sha + "/status?per_page=100"
        );
    }

    private static string PullRequestJson(string headSha, string baseRef)
    {
        return "{\"head\":{\"ref\":\"feature\",\"sha\":"
            + headSha
            + "},\"base\":{\"ref\":"
            + baseRef
            + ",\"sha\":\""
            + BASE_SHA
            + "\"}}";
    }

    private static string Runs(params string[] runs)
    {
        return "{\"check_runs\":[" + string.Join(separator: ',', value: runs) + "]}";
    }

    private static string Statuses(params string[] statuses)
    {
        return "{\"statuses\":[" + string.Join(separator: ',', value: statuses) + "]}";
    }

    // The details link is given verbatim, or left out when null
    private static string Run(long id, string name, string? conclusion, long appId = APP_ID, string? detailsUrl = null)
    {
        string run = conclusion is null
            ? $$$"""{"id":{{{id}}},"name":"{{{name}}}","status":"in_progress","conclusion":null,"completed_at":null,"app":{"id":{{{appId}}} }}"""
            : $$$"""{"id":{{{id}}},"name":"{{{name}}}","status":"completed","conclusion":"{{{conclusion}}}","completed_at":"{{{COMPLETED_AT}}}","app":{"id":{{{appId}}} }}""";

        return detailsUrl is null
            ? run
            : string.Concat(
                str0: run[..^1],
                str1: ",\"details_url\":\"",
                str2: JsonEncodedText.Encode(detailsUrl).ToString(),
                str3: "\"}"
            );
    }

    // The status matches what Run gives: completed once it has any conclusion, otherwise in_progress
    private static PrCheckResult RunResult(
        string name,
        PrChecksVerdict verdict,
        long? runId,
        string status = "completed"
    )
    {
        return Unrequired(
            name: name,
            verdict: verdict,
            runId: runId,
            completedAt: COMPLETED_AT,
            kind: PrCheckKind.CheckRun,
            appId: APP_ID,
            status: status
        );
    }

    private static PrCheckResult StatusResult(string name, PrChecksVerdict verdict, long? runId)
    {
        return Unrequired(
            name: name,
            verdict: verdict,
            runId: runId,
            completedAt: UPDATED_AT,
            kind: PrCheckKind.Status,
            appId: null,
            status: null
        );
    }

    // A check judged only because it reported, so the branch rules do not require it
    private static PrCheckResult Unrequired(
        string name,
        PrChecksVerdict verdict,
        long? runId,
        string completedAt,
        PrCheckKind kind,
        long? appId,
        string? status
    )
    {
        return new(
            Name: name,
            Verdict: verdict,
            CompletedAt: runId is null ? null : completedAt,
            RunId: runId,
            Required: false,
            Reported: true,
            Kind: kind,
            AppId: appId,
            Status: status
        );
    }

    private static string RunWithStatus(long id, string name, string status)
    {
        return $$$"""{"id":{{{id}}},"name":"{{{name}}}","status":"{{{status}}}","conclusion":null,"completed_at":null,"app":{"id":{{{APP_ID}}} }}""";
    }

    private static string Status(long id, string context, string state)
    {
        return $$"""{"id":{{id}},"context":"{{context}}","state":"{{state}}","updated_at":"{{UPDATED_AT}}"}""";
    }
}
