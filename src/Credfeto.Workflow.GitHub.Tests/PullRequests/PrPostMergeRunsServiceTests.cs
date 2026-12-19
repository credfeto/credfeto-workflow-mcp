using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.PullRequests;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class PrPostMergeRunsServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int PULL_REQUEST = 42;
    private const string MERGE_SHA = "0123456789abcdef0123456789abcdef01234567";
    private const string BRANCH = "main";
    private const string EARLIER = "2026-01-01T10:00:00Z";
    private const string LATER = "2026-01-01T11:00:00Z";
    private const string LATEST = "2026-01-01T12:00:00Z";
    private const string PULL_REQUEST_URI = "repos/" + REPOSITORY + "/pulls/42";
    private const string RUNS_URI =
        "repos/" + REPOSITORY + "/actions/runs?head_sha=" + MERGE_SHA + "&branch=main&per_page=100";
    private const string FAILED_MESSAGE = "could not read the post-merge runs of " + REPOSITORY + "#42";

    [Fact]
    public async Task ReadAsyncPassesAMergeWhoseWorkflowsAllPassedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () =>
                Responses.Json(
                    Runs(
                        Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER),
                        Run(id: 2, name: "Deploy", conclusion: "success", createdAt: LATER)
                    )
                )
        );

        PrPostMergeRunsResponse response = await this.ReadAsync(upstream);

        Assert.Equal(expected: REPOSITORY, actual: response.Repo);
        Assert.Equal(expected: PULL_REQUEST, actual: response.Pr);
        Assert.Equal(expected: MERGE_SHA, actual: response.MergeSha);
        Assert.Equal(expected: BRANCH, actual: response.Branch);
        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(expected: 2, actual: response.Passed);
        Assert.Equal(expected: 0, actual: response.Failed);
        Assert.Equal(expected: 0, actual: response.Pending);
        Assert.Equal(
            expected:
            [
                new PrPostMergeRunEntry(
                    Id: 2,
                    Workflow: "Deploy",
                    Status: "completed",
                    Conclusion: "success",
                    Event: "push"
                ),
                new PrPostMergeRunEntry(
                    Id: 1,
                    Workflow: "Build",
                    Status: "completed",
                    Conclusion: "success",
                    Event: "push"
                ),
            ],
            actual: response.Runs
        );
        Assert.Equal(
            expected:
            [
                new Uri(GitHubServices.ApiBaseUrl + PULL_REQUEST_URI),
                new Uri(GitHubServices.ApiBaseUrl + RUNS_URI),
            ],
            actual: [.. upstream.Requests.Select(request => request.RequestUri)]
        );
    }

    [Fact]
    public async Task ReadAsyncFailsAMergeWithAFailedWorkflowAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER),
            Run(id: 2, name: "Deploy", conclusion: "failure", createdAt: LATER),
            Run(id: 3, name: "Release", conclusion: null, createdAt: LATEST, status: "in_progress")
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: 1, actual: response.Passed);
        Assert.Equal(expected: 1, actual: response.Failed);
        Assert.Equal(expected: 1, actual: response.Pending);
    }

    [Fact]
    public async Task ReadAsyncReportsAMergeWithAWorkflowStillGoingAsPendingAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER),
            Run(id: 2, name: "Deploy", conclusion: null, createdAt: LATER, status: "in_progress")
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Pending, actual: response.Verdict);
        Assert.Equal(expected: 1, actual: response.Passed);
        Assert.Equal(expected: 0, actual: response.Failed);
        Assert.Equal(expected: 1, actual: response.Pending);
        Assert.Equal(
            expected: new PrPostMergeRunEntry(
                Id: 2,
                Workflow: "Deploy",
                Status: "in_progress",
                Conclusion: "-",
                Event: "push"
            ),
            actual: response.Runs[0]
        );
    }

    [Theory]
    [InlineData("skipped")]
    [InlineData("neutral")]
    public async Task ReadAsyncPassesAWorkflowThatEndedSkippedOrNeutralAsync(string conclusion)
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: conclusion, createdAt: EARLIER)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(expected: 1, actual: response.Passed);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("timed_out")]
    [InlineData("action_required")]
    public async Task ReadAsyncFailsAWorkflowThatEndedWithoutPassingAsync(string conclusion)
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: conclusion, createdAt: EARLIER)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: 1, actual: response.Failed);
    }

    [Fact]
    public async Task ReadAsyncJudgesARunWithAConclusionAsFinishedWhateverItsStatusAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER, status: "in_progress")
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(expected: 0, actual: response.Pending);
    }

    [Fact]
    public async Task ReadAsyncReportsAMergeThatStartedNoRunsAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json(Runs())
        );

        PrPostMergeRunsResponse response = await this.ReadAsync(upstream);

        Assert.Equal(expected: PrPostMergeRunsVerdict.NoRuns, actual: response.Verdict);
        Assert.Equal(expected: 0, actual: response.Passed);
        Assert.Equal(expected: 0, actual: response.Failed);
        Assert.Equal(expected: 0, actual: response.Pending);
        Assert.Empty(response.Runs);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ReadAsyncJudgesEachWorkflowByItsNewestRunAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: "failure", createdAt: EARLIER),
            Run(id: 2, name: "Build", conclusion: "cancelled", createdAt: LATER),
            Run(id: 3, name: "Build", conclusion: "success", createdAt: LATEST)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(expected: 1, actual: response.Passed);
        Assert.Equal(expected: 0, actual: response.Failed);
        Assert.Equal(expected: [3L, 2L, 1L], actual: [.. response.Runs.Select(run => run.Id)]);
        Assert.Equal(
            expected: ["completed", "superseded", "superseded"],
            actual: [.. response.Runs.Select(run => run.Status)],
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: ["success", "cancelled", "failure"],
            actual: [.. response.Runs.Select(run => run.Conclusion)],
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData(5, 3)]
    [InlineData(3, 5)]
    public async Task ReadAsyncOrdersRunsByWhenTheyStartedNotByIdAsync(long earlierId, long laterId)
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: laterId, name: "Build", conclusion: "failure", createdAt: LATER),
            Run(id: earlierId, name: "Build", conclusion: "success", createdAt: EARLIER)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: [laterId, earlierId], actual: [.. response.Runs.Select(run => run.Id)]);
    }

    [Fact]
    public async Task ReadAsyncOrdersRunsStartedTogetherByIdAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 8, name: "Build", conclusion: "failure", createdAt: EARLIER),
            Run(id: 7, name: "Build", conclusion: "success", createdAt: EARLIER)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: [8L, 7L], actual: [.. response.Runs.Select(run => run.Id)]);
        Assert.Equal(expected: "completed", actual: response.Runs[0].Status);
    }

    [Theory]
    [InlineData("failure", PrPostMergeRunsVerdict.Failed)]
    [InlineData("cancelled", PrPostMergeRunsVerdict.Failed)]
    [InlineData("success", PrPostMergeRunsVerdict.Passed)]
    [InlineData(null, PrPostMergeRunsVerdict.Pending)]
    public async Task ReadAsyncDoesNotLetASkippedRunHideTheRunBeforeItAsync(
        string? olderConclusion,
        PrPostMergeRunsVerdict expected
    )
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: olderConclusion, createdAt: EARLIER, status: "in_progress"),
            Run(id: 2, name: "Build", conclusion: "skipped", createdAt: LATER)
        );

        Assert.Equal(expected: expected, actual: response.Verdict);
        Assert.Equal(
            expected: ["superseded", "in_progress"],
            actual: [.. response.Runs.Select(run => run.Status)],
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ReadAsyncLetsASkippedRunReplaceAnEarlierSkippedRunAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: "skipped", createdAt: EARLIER),
            Run(id: 2, name: "Build", conclusion: "skipped", createdAt: LATER)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(
            expected: ["completed", "superseded"],
            actual: [.. response.Runs.Select(run => run.Status)],
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ReadAsyncTellsApartWorkflowsThatShareANameAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: "failure", createdAt: EARLIER, workflowId: 11),
            Run(id: 2, name: "Build", conclusion: "success", createdAt: LATER, workflowId: 12)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: 1, actual: response.Passed);
        Assert.Equal(expected: 1, actual: response.Failed);
        Assert.Equal(
            expected: ["completed", "completed"],
            actual: [.. response.Runs.Select(run => run.Status)],
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ReadAsyncJudgesAWorkflowRenamedBetweenRunsAsOneWorkflowAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "build", conclusion: "failure", createdAt: EARLIER, workflowId: 11),
            Run(id: 2, name: "Build", conclusion: "success", createdAt: LATER, workflowId: 11)
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(expected: 1, actual: response.Passed);
        Assert.Equal(expected: 0, actual: response.Failed);
        Assert.Equal(
            expected: ["completed", "superseded"],
            actual: [.. response.Runs.Select(run => run.Status)],
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ReadAsyncShowsEachFieldOnOneLineAndAMissingOneAsADashAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            $$"""{"id":9,"workflow_id":11,"name":"Build\nlinux","conclusion":null,"head_sha":"{{MERGE_SHA}}","head_branch":"main","created_at":"{{EARLIER}}"}"""
        );

        Assert.Equal(
            expected: new PrPostMergeRunEntry(Id: 9, Workflow: "Build linux", Status: "-", Conclusion: "-", Event: "-"),
            actual: Assert.Single(response.Runs)
        );
        Assert.Equal(expected: PrPostMergeRunsVerdict.Pending, actual: response.Verdict);
    }

    [Fact]
    public async Task ReadAsyncAcceptsARunWhoseCommitIsInUpperCaseAsync()
    {
        PrPostMergeRunsResponse response = await this.ReadRunsAsync(
            Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER, sha: MERGE_SHA.ToUpperInvariant())
        );

        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
    }

    [Fact]
    public async Task ReadAsyncAsksForTheRunsOnTheBranchTheMergeWentIntoAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged(baseRef: "release/1.0")),
            () =>
                Responses.Json(
                    Runs(Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER, branch: "release/1.0"))
                )
        );

        PrPostMergeRunsResponse response = await this.ReadAsync(upstream);

        Assert.Equal(expected: "release/1.0", actual: response.Branch);
        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(
            expected: GitHubServices.ApiBaseUrl
                + "repos/"
                + REPOSITORY
                + "/actions/runs?head_sha="
                + MERGE_SHA
                + "&branch=release%2F1.0&per_page=100",
            actual: upstream.Requests[1].RequestUri?.AbsoluteUri
        );
    }

    [Theory]
    [InlineData(101)]
    [InlineData(200)]
    public async Task ReadAsyncReadsTheSecondPageWhenTheFirstDoesNotHoldEveryRunAsync(int total)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json(RunsOf(total, Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER))),
            () => Responses.Json(RunsOf(total, Run(id: 2, name: "Deploy", conclusion: "failure", createdAt: LATER)))
        );

        PrPostMergeRunsResponse response = await this.ReadAsync(upstream);

        Assert.Equal(expected: PrPostMergeRunsVerdict.Failed, actual: response.Verdict);
        Assert.Equal(expected: [2L, 1L], actual: [.. response.Runs.Select(run => run.Id)]);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        Assert.Equal(
            expected: new Uri(GitHubServices.ApiBaseUrl + RUNS_URI + "&page=2"),
            actual: upstream.Requests[2].RequestUri
        );
    }

    [Fact]
    public async Task ReadAsyncReadsOnlyOnePageWhenItHoldsEveryRunAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json(RunsOf(100, Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER)))
        );

        PrPostMergeRunsResponse response = await this.ReadAsync(upstream);

        Assert.Equal(expected: PrPostMergeRunsVerdict.Passed, actual: response.Verdict);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ReadAsyncCountsARunListedOnBothPagesOnceAsync()
    {
        string run = Run(id: 1, name: "Build", conclusion: "failure", createdAt: EARLIER);
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json(RunsOf(101, run)),
            () => Responses.Json(RunsOf(101, run, Run(id: 2, name: "Deploy", conclusion: "success", createdAt: LATER)))
        );

        PrPostMergeRunsResponse response = await this.ReadAsync(upstream);

        Assert.Equal(expected: [2L, 1L], actual: [.. response.Runs.Select(entry => entry.Id)]);
        Assert.Equal(expected: 1, actual: response.Failed);
        Assert.Equal(expected: 1, actual: response.Passed);
    }

    [Fact]
    public async Task ReadAsyncRefusesAMergeWithMoreRunsThanItReadsAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json(RunsOf(201, Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER)))
        );

        PrPostMergeRunsFailedException exception = await Assert.ThrowsAsync<PrPostMergeRunsFailedException>(() =>
            this.ReadAsync(upstream).AsTask()
        );

        Assert.Equal(
            expected: "pull request " + REPOSITORY + "#42 has more than 200 runs on its merge commit",
            actual: exception.Message
        );
        Assert.Null(exception.InnerException);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ReadAsyncRefusesAPullRequestThatIsNotMergedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(Merged(merged: "false")));

        PullRequestNotMergedException exception = await Assert.ThrowsAsync<PullRequestNotMergedException>(() =>
            this.ReadAsync(upstream).AsTask()
        );

        Assert.Equal(expected: "pull request " + REPOSITORY + "#42 is not merged", actual: exception.Message);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ReadAsyncReportsAPullRequestThatWasNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Status(HttpStatusCode.NotFound));

        PullRequestNotFoundException exception = await Assert.ThrowsAsync<PullRequestNotFoundException>(() =>
            this.ReadAsync(upstream).AsTask()
        );

        Assert.Equal(expected: "pull request " + REPOSITORY + "#42 was not found", actual: exception.Message);
        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task ReadAsyncReportsRunsThatWereNotFoundAsAFailedReadAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Status(HttpStatusCode.NotFound)
        );

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task ReadAsyncReportsAPullRequestThatCouldNotBeReadAsAFailedReadAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() =>
            Responses.Status(HttpStatusCode.InternalServerError)
        );

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Theory]
    [InlineData("""{"merge_commit_sha":"0123456789abcdef0123456789abcdef01234567","base":{"ref":"main"}}""")]
    [InlineData(
        """{"merged":null,"merge_commit_sha":"0123456789abcdef0123456789abcdef01234567","base":{"ref":"main"}}"""
    )]
    public async Task ReadAsyncReportsAPullRequestWithNoMergedFlagAsAFailedReadAsync(string pullRequest)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(pullRequest));

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        AssertInvalid(exception: exception, message: "GitHub did not say whether the pull request is merged");
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("""{"merged":true,"base":{"ref":"main"}}""")]
    [InlineData("""{"merged":true,"merge_commit_sha":null,"base":{"ref":"main"}}""")]
    [InlineData("""{"merged":true,"merge_commit_sha":"0123456789abcdef","base":{"ref":"main"}}""")]
    [InlineData(
        """{"merged":true,"merge_commit_sha":"0123456789ABCDEF0123456789ABCDEF01234567","base":{"ref":"main"}}"""
    )]
    [InlineData(
        """{"merged":true,"merge_commit_sha":"0123456789abcdef0123456789abcdef0123456g","base":{"ref":"main"}}"""
    )]
    public async Task ReadAsyncReportsAnInvalidMergeCommitAsAFailedReadAsync(string pullRequest)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(pullRequest));

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        AssertInvalid(exception: exception, message: "GitHub returned an invalid merge commit");
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("""{"merged":true,"merge_commit_sha":"0123456789abcdef0123456789abcdef01234567"}""")]
    [InlineData("""{"merged":true,"merge_commit_sha":"0123456789abcdef0123456789abcdef01234567","base":{}}""")]
    [InlineData("""{"merged":true,"merge_commit_sha":"0123456789abcdef0123456789abcdef01234567","base":{"ref":""}}""")]
    public async Task ReadAsyncReportsAMissingBaseBranchAsAFailedReadAsync(string pullRequest)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(pullRequest));

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        AssertInvalid(exception: exception, message: "GitHub returned no branch the pull request merged into");
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("-main")]
    [InlineData("main..dev")]
    public async Task ReadAsyncReportsAnInvalidBaseBranchAsAFailedReadAsync(string baseRef)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(Merged(baseRef: baseRef)));

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        GitHubInvalidResponseException inner = AssertInvalid(
            exception: exception,
            message: "GitHub returned an invalid branch the pull request merged into"
        );
        Assert.IsType<ParameterValidationException>(inner.InnerException);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ReadAsyncReportsARunListWithNoCountAsAFailedReadAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json("""{"workflow_runs":[]}""")
        );

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        AssertInvalid(exception: exception, message: "GitHub returned no run count");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"workflow_id":11,"name":"Build","conclusion":"success"}""")]
    [InlineData("""{"id":1,"name":"Build","conclusion":"success"}""")]
    [InlineData("""{"id":1,"workflow_id":11,"conclusion":"success"}""")]
    [InlineData("""{"id":1,"workflow_id":11,"name":"","conclusion":"success"}""")]
    public async Task ReadAsyncReportsAnIncompleteRunAsAFailedReadAsync(string run)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json(Runs(run))
        );

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        AssertInvalid(
            exception: exception,
            message: "GitHub returned a workflow run without an id, workflow id or name"
        );
    }

    [Theory]
    [InlineData("fedcba9876543210fedcba9876543210fedcba98", BRANCH)]
    [InlineData(MERGE_SHA, "develop")]
    [InlineData(MERGE_SHA, "Main")]
    public async Task ReadAsyncReportsARunForAnotherCommitOrBranchAsAFailedReadAsync(string sha, string branch)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () =>
                Responses.Json(
                    Runs(Run(id: 1, name: "Build", conclusion: "success", createdAt: EARLIER, sha: sha, branch: branch))
                )
        );

        PrPostMergeRunsFailedException exception = await this.AssertFailedAsync(upstream);

        AssertInvalid(exception: exception, message: "GitHub returned a workflow run for another commit or branch");
    }

    [Theory]
    [InlineData("not-a-repository", PULL_REQUEST, "repository")]
    [InlineData(REPOSITORY, 0, "pr")]
    [InlineData(REPOSITORY, -1, "pr")]
    public async Task ReadAsyncRejectsAnInvalidRepositoryOrPullRequestAsync(
        string repository,
        int pullRequest,
        string parameter
    )
    {
        using RecordingHttpMessageHandler upstream = Respond();

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateService(upstream)
                .ReadAsync(
                    repository: repository,
                    pullRequest: pullRequest,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: parameter, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private static GitHubInvalidResponseException AssertInvalid(Exception exception, string message)
    {
        GitHubInvalidResponseException inner = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Equal(expected: message, actual: inner.Message);

        return inner;
    }

    private async Task<PrPostMergeRunsFailedException> AssertFailedAsync(RecordingHttpMessageHandler upstream)
    {
        PrPostMergeRunsFailedException exception = await Assert.ThrowsAsync<PrPostMergeRunsFailedException>(() =>
            this.ReadAsync(upstream).AsTask()
        );

        Assert.Equal(expected: FAILED_MESSAGE, actual: exception.Message);

        return exception;
    }

    private async ValueTask<PrPostMergeRunsResponse> ReadRunsAsync(params string[] runs)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(Merged()),
            () => Responses.Json(Runs(runs))
        );

        return await this.ReadAsync(upstream);
    }

    private ValueTask<PrPostMergeRunsResponse> ReadAsync(RecordingHttpMessageHandler upstream)
    {
        return this.CreateService(upstream)
            .ReadAsync(repository: REPOSITORY, pullRequest: PULL_REQUEST, cancellationToken: this.CancellationToken());
    }

    private PrPostMergeRunsService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient client = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(client);
    }

    private static RecordingHttpMessageHandler Respond(params Func<HttpResponseMessage>[] responses)
    {
        return new(index => responses[index]());
    }

    private static string Merged(string merged = "true", string baseRef = BRANCH)
    {
        return $$$"""{"state":"closed","merged":{{{merged}}},"merge_commit_sha":"{{{MERGE_SHA}}}","base":{"ref":"{{{baseRef}}}","sha":"fedcba9876543210fedcba9876543210fedcba98"}}""";
    }

    private static string Runs(params string[] runs)
    {
        return RunsOf(total: runs.Length, runs: runs);
    }

    private static string RunsOf(int total, params string[] runs)
    {
        return "{\"total_count\":"
            + total.ToString(CultureInfo.InvariantCulture)
            + ",\"workflow_runs\":["
            + string.Join(separator: ',', value: runs)
            + "]}";
    }

    private static string Run(
        long id,
        string name,
        string? conclusion,
        string createdAt,
        string status = "completed",
        string sha = MERGE_SHA,
        string branch = BRANCH,
        long? workflowId = null
    )
    {
        string value = conclusion is null ? "null" : "\"" + conclusion + "\"";
        long workflow = workflowId ?? WorkflowIdOf(name);

        return $$"""{"id":{{id}},"workflow_id":{{workflow}},"name":"{{name}}","status":"{{status}}","conclusion":{{value}},"head_sha":"{{sha}}","head_branch":"{{branch}}","event":"push","run_attempt":1,"created_at":"{{createdAt}}"}""";
    }

    // Each workflow name the tests use stands for its own workflow file unless a test gives the id itself
    private static long WorkflowIdOf(string name)
    {
        return name switch
        {
            "Build" => 1,
            "Deploy" => 2,
            "Release" => 3,
            _ => throw new ArgumentOutOfRangeException(
                paramName: nameof(name),
                actualValue: name,
                message: "No workflow id for this name"
            ),
        };
    }
}
