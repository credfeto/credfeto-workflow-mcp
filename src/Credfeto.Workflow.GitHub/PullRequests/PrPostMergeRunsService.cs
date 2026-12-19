using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Checks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Runs;

namespace Credfeto.Workflow.GitHub.PullRequests;

public sealed class PrPostMergeRunsService : IPrPostMergeRunsService
{
    private const int COMMIT_SHA_LENGTH = 40;
    private const int PAGE_SIZE = 100;

    // Two pages hold every run a merge starts; more than that is refused rather than judged on a partial read
    private const int MAX_RUNS = 200;

    private const string STATUS_SUPERSEDED = "superseded";

    private static readonly SearchValues<char> LowerHexDigits = SearchValues.Create("0123456789abcdef");

    private readonly IGitHubRestClient _restClient;

    public PrPostMergeRunsService(IGitHubRestClient restClient)
    {
        this._restClient = restClient;
    }

    public ValueTask<PrPostMergeRunsResponse> ReadAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (pullRequest <= 0)
        {
            throw ParameterValidationException.For(parameterName: "pr", rule: "must be above 0");
        }

        return this.ReadOrFailAsync(
            repository: validRepository,
            pullRequest: pullRequest,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<PrPostMergeRunsResponse> ReadOrFailAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        try
        {
            MergeCommit merge = await this.ReadMergeAsync(
                repository: repository,
                pullRequest: pullRequest,
                cancellationToken: cancellationToken
            );

            IReadOnlyList<PostMergeRun> runs = await this.ReadRunsAsync(
                repository: repository,
                pullRequest: pullRequest,
                merge: merge,
                cancellationToken: cancellationToken
            );

            return Judge(repository: repository, pullRequest: pullRequest, merge: merge, runs: runs);
        }
        catch (Exception exception) when (exception is GitHubInvalidResponseException or HttpRequestException)
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new PrPostMergeRunsFailedException(
                message: $"could not read the post-merge runs of {repository}#{pullRequest}",
                innerException: exception
            );
        }
    }

    private async ValueTask<MergeCommit> ReadMergeAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        PullRequestMergeResponse response;

        try
        {
            response = await this._restClient.GetAsync(
                relativeUri: $"repos/{repository}/pulls/{pullRequest}",
                responseTypeInfo: GitHubJsonContext.Default.PullRequestMergeResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            throw new PullRequestNotFoundException(
                message: $"pull request {repository}#{pullRequest} was not found",
                innerException: exception
            );
        }

        // A closed pull request still has a test merge commit, so only the merged flag says the merge happened
        return response.Merged switch
        {
            true => new(Sha: ValidMergeSha(response.MergeCommitSha), Branch: ValidBaseBranch(response.Base?.Ref)),
            false => throw new PullRequestNotMergedException($"pull request {repository}#{pullRequest} is not merged"),
            null => throw new GitHubInvalidResponseException("GitHub did not say whether the pull request is merged"),
        };
    }

    // GitHub reports commit ids in lower case, so anything else is a response this service cannot trust
    private static string ValidMergeSha(string? sha)
    {
        return sha is { Length: COMMIT_SHA_LENGTH } && !sha.AsSpan().ContainsAnyExcept(LowerHexDigits)
            ? sha
            : throw new GitHubInvalidResponseException("GitHub returned an invalid merge commit");
    }

    private static string ValidBaseBranch(string? branch)
    {
        if (string.IsNullOrEmpty(branch))
        {
            throw new GitHubInvalidResponseException("GitHub returned no branch the pull request merged into");
        }

        try
        {
            return GitHubNames.Branch(value: branch, parameterName: nameof(branch));
        }
        catch (ParameterValidationException exception)
        {
            throw new GitHubInvalidResponseException(
                message: "GitHub returned an invalid branch the pull request merged into",
                innerException: exception
            );
        }
    }

    private async ValueTask<IReadOnlyList<PostMergeRun>> ReadRunsAsync(
        string repository,
        int pullRequest,
        MergeCommit merge,
        CancellationToken cancellationToken
    )
    {
        string relativeUri =
            $"repos/{repository}/actions/runs?head_sha={merge.Sha}&branch={Uri.EscapeDataString(merge.Branch)}&per_page={PAGE_SIZE}";

        WorkflowRunsPageResponse first = await this._restClient.GetAsync(
            relativeUri: relativeUri,
            responseTypeInfo: GitHubJsonContext.Default.WorkflowRunsPageResponse,
            cancellationToken: cancellationToken
        );

        int total = first.TotalCount ?? throw new GitHubInvalidResponseException("GitHub returned no run count");

        if (total > MAX_RUNS)
        {
            throw new PrPostMergeRunsFailedException(
                $"pull request {repository}#{pullRequest} has more than {MAX_RUNS} runs on its merge commit"
            );
        }

        IEnumerable<WorkflowRunResponse?> runs = first.WorkflowRuns ?? [];

        if (total > PAGE_SIZE)
        {
            WorkflowRunsPageResponse second = await this._restClient.GetAsync(
                relativeUri: relativeUri + "&page=2",
                responseTypeInfo: GitHubJsonContext.Default.WorkflowRunsPageResponse,
                cancellationToken: cancellationToken
            );

            runs = runs.Concat(second.WorkflowRuns ?? []);
        }

        // A run started between the two page reads moves the others along, so one may be on both pages
        return [.. runs.Select(run => ToRun(run: run, merge: merge)).DistinctBy(run => run.Id)];
    }

    // The query already names the commit and branch, so a run for anything else is a response this service cannot trust
    private static PostMergeRun ToRun(WorkflowRunResponse? run, MergeCommit merge)
    {
        if (run is not { Id: { } id, WorkflowId: { } workflowId, Name: { Length: > 0 } name })
        {
            throw new GitHubInvalidResponseException(
                "GitHub returned a workflow run without an id, workflow id or name"
            );
        }

        if (
            !StringComparer.OrdinalIgnoreCase.Equals(x: run.HeadSha, y: merge.Sha)
            || !StringComparer.Ordinal.Equals(x: run.HeadBranch, y: merge.Branch)
        )
        {
            throw new GitHubInvalidResponseException("GitHub returned a workflow run for another commit or branch");
        }

        return new(
            Id: id,
            WorkflowId: workflowId,
            Workflow: name,
            Status: run.Status,
            Conclusion: run.Conclusion,
            Event: run.Event,
            CreatedAt: run.CreatedAt ?? DateTimeOffset.MinValue
        );
    }

    // Each workflow is judged by its newest run, using the same rules as a pull request's own checks, so a run a re-run
    // replaced does not count. Workflows are told apart by id, since two workflow files can share a display name
    private static PrPostMergeRunsResponse Judge(
        string repository,
        int pullRequest,
        MergeCommit merge,
        IReadOnlyList<PostMergeRun> runs
    )
    {
        IReadOnlyList<PostMergeRun> deciders = [.. runs.GroupBy(keySelector: run => run.WorkflowId).Select(Decider)];

        HashSet<long> deciderIds = [.. deciders.Select(run => run.Id)];
        IReadOnlyList<PrChecksVerdict> verdicts =
        [
            .. deciders.Select(run => PrChecksEvaluator.RunVerdict(run.Conclusion)),
        ];

        int passed = verdicts.Count(verdict => verdict == PrChecksVerdict.Passed);
        int failed = verdicts.Count(verdict => verdict == PrChecksVerdict.Failed);
        int pending = verdicts.Count(verdict => verdict == PrChecksVerdict.Pending);

        // Newest first, the order GitHub lists runs in
        IReadOnlyList<PrPostMergeRunEntry> entries =
        [
            .. runs.OrderByDescending(run => run.CreatedAt)
                .ThenByDescending(run => run.Id)
                .Select(run => ToEntry(run: run, decides: deciderIds.Contains(run.Id))),
        ];

        return new(
            Repo: repository,
            Pr: pullRequest,
            MergeSha: merge.Sha,
            Branch: merge.Branch,
            Verdict: Overall(runs: runs.Count, failed: failed, pending: pending),
            Passed: passed,
            Failed: failed,
            Pending: pending,
            Runs: entries
        );
    }

    // Oldest to newest, so the aggregate ends on the newest run unless that one is a skip hiding an older result
    private static PostMergeRun Decider(IEnumerable<PostMergeRun> workflowRuns)
    {
        return workflowRuns
            .OrderBy(run => run.CreatedAt)
            .ThenBy(run => run.Id)
            .Aggregate(
                (current, next) =>
                    PrChecksEvaluator.KeepsOlder(older: current.Conclusion, newer: next.Conclusion) ? current : next
            );
    }

    private static PrPostMergeRunsVerdict Overall(int runs, int failed, int pending)
    {
        if (runs == 0)
        {
            return PrPostMergeRunsVerdict.NoRuns;
        }

        if (failed > 0)
        {
            return PrPostMergeRunsVerdict.Failed;
        }

        return pending > 0 ? PrPostMergeRunsVerdict.Pending : PrPostMergeRunsVerdict.Passed;
    }

    private static PrPostMergeRunEntry ToEntry(PostMergeRun run, bool decides)
    {
        return new(
            Id: run.Id,
            Workflow: RunText.Field(run.Workflow),
            Status: decides ? RunText.Field(run.Status) : STATUS_SUPERSEDED,
            Conclusion: RunText.Field(run.Conclusion),
            Event: RunText.Field(run.Event)
        );
    }

    [DebuggerDisplay("{Sha} {Branch}")]
    private readonly record struct MergeCommit(string Sha, string Branch);

    [DebuggerDisplay("{Id}: {Workflow} {Status} {Conclusion}")]
    private readonly record struct PostMergeRun(
        long Id,
        long WorkflowId,
        string Workflow,
        string? Status,
        string? Conclusion,
        string? Event,
        DateTimeOffset CreatedAt
    );
}
