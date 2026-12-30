using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.PullRequests;

// Merges a pull request, queues it or turns auto-merge on, always for the head the caller checked, so a later push is
// never merged unseen. The title, description, labels and Workflow board are never changed and no comment is posted
public sealed class PrAutoMergeService : IPrAutoMergeService
{
    private const string HEAD_CHANGED_RULE = "head changed";

    private const string DRAFT_RULE = "draft";

    private const string STEP_MERGED = "merged";

    private const string STEP_QUEUED = "added to the merge queue";

    private const string STEP_AUTO_MERGE = "auto-merge turned on";

    private const string MERGE_STATE_QUERY =
        "query($p:ID!){node(id:$p){... on PullRequest{headRefOid mergeStateStatus isMergeQueueEnabled isInMergeQueue repository{autoMergeAllowed}}}}";

    private readonly IGitHubGraphQlClient _graphQlClient;
    private readonly IPrChecksService _prChecks;
    private readonly IGitHubRestClient _restClient;

    public PrAutoMergeService(
        IGitHubRestClient restClient,
        IGitHubGraphQlClient graphQlClient,
        IPrChecksService prChecks
    )
    {
        this._restClient = restClient;
        this._graphQlClient = graphQlClient;
        this._prChecks = prChecks;
    }

    public ValueTask<PrAutoMergeResult> EnableAsync(
        string repository,
        int pullRequest,
        string expectedHeadSha,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (pullRequest <= 0)
        {
            throw ParameterValidationException.For(parameterName: "pr", rule: "must be above 0");
        }

        string validHeadSha = GitHubNames.CommitSha(value: expectedHeadSha, parameterName: "headSha");

        return this.EnableValidAsync(
            request: new(Repository: validRepository, Number: pullRequest, HeadSha: validHeadSha),
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<PrAutoMergeResult> EnableValidAsync(
        AutoMergeRequest request,
        CancellationToken cancellationToken
    )
    {
        PullRequestStateRead read = await PullRequestReadiness.TryReadStateAsync(
            restClient: this._restClient,
            repository: request.Repository,
            number: request.Number,
            cancellationToken: cancellationToken
        );

        if (read.NotFound)
        {
            return Result(
                outcome: PrAutoMergeOutcome.NotFound,
                message: $"the pull request {request.Reference} was not found, or the caller cannot see it"
            );
        }

        if (read.State is not { } state)
        {
            return NotArmedResult(request: request, reason: "could not read the pull request");
        }

        string? rule = await this.CheckAsync(request: request, state: state, cancellationToken: cancellationToken);

        if (rule is not null)
        {
            return Refused(rule);
        }

        MergeStateNode? mergeState = await this.ReadMergeStateAsync(
            nodeId: state.NodeId,
            cancellationToken: cancellationToken
        );

        if (mergeState is null)
        {
            return NotArmedResult(request: request, reason: "could not read the merge state");
        }

        // The checks were judged for the expected head, so a push since then refuses rather than merges it unseen
        bool headUnchanged = StringComparer.OrdinalIgnoreCase.Equals(x: mergeState.HeadRefOid, y: request.HeadSha);

        return headUnchanged
            ? await this.DecideAsync(
                target: new(Request: request, NodeId: state.NodeId, MergeState: mergeState),
                cancellationToken: cancellationToken
            )
            : Refused(HEAD_CHANGED_RULE);
    }

    // The head comes first, so a moved head is always reported as such whatever else is wrong with the pull request
    private async ValueTask<string?> CheckAsync(
        AutoMergeRequest request,
        PullRequestReadyState state,
        CancellationToken cancellationToken
    )
    {
        bool headMoved = !StringComparer.OrdinalIgnoreCase.Equals(x: state.HeadSha, y: request.HeadSha);

        return headMoved
            ? HEAD_CHANGED_RULE
            : PullRequestReadiness.Unready(state)
                ?? await this.CheckReadyAsync(request: request, state: state, cancellationToken: cancellationToken);
    }

    private async ValueTask<string?> CheckReadyAsync(
        AutoMergeRequest request,
        PullRequestReadyState state,
        CancellationToken cancellationToken
    )
    {
        return state.Draft
            ? DRAFT_RULE
            : await PullRequestReadiness.CheckRequiredChecksAsync(
                prChecks: this._prChecks,
                repository: request.Repository,
                number: request.Number,
                headSha: request.HeadSha,
                cancellationToken: cancellationToken
            );
    }

    private async ValueTask<MergeStateNode?> ReadMergeStateAsync(string nodeId, CancellationToken cancellationToken)
    {
        try
        {
            MergeStateQueryData data = await this._graphQlClient.ExecuteAsync(
                query: MERGE_STATE_QUERY,
                variables: new MarkReadyMutationVariables(PullRequest: nodeId),
                variablesTypeInfo: GitHubJsonContext.Default.MarkReadyMutationVariables,
                dataTypeInfo: GitHubJsonContext.Default.MergeStateQueryData,
                cancellationToken: cancellationToken
            );

            return data.Node;
        }
        catch (Exception exception)
            when (exception is GitHubGraphQlException or GitHubInvalidResponseException or HttpRequestException)
        {
            return null;
        }
    }

    // A queue branch refuses a direct merge, and GitHub refuses auto-merge on a pull request that can merge at once, so
    // one that can merge now is queued or merged, and any other has auto-merge turned on to wait for its rules
    private ValueTask<PrAutoMergeResult> DecideAsync(AutoMergeTarget target, CancellationToken cancellationToken)
    {
        MergeStateNode mergeState = target.MergeState;
        bool queue = mergeState.IsMergeQueueEnabled is true;

        if (queue && mergeState.IsInMergeQueue is true)
        {
            PrAutoMergeResult queued = Done(target: target, outcome: PrAutoMergeOutcome.Queued, queue: true);

            return ValueTask.FromResult(queued);
        }

        switch (mergeState.MergeStateStatus)
        {
            case "DIRTY":
                return ValueTask.FromResult(Refused("merge conflicts"));
            case "DRAFT":
                return ValueTask.FromResult(Refused(DRAFT_RULE));
            case "BEHIND":
            case "BLOCKED":
                break;
            case "CLEAN":
            case "HAS_HOOKS":
            case "UNSTABLE":
                return queue
                    ? this.EnqueueAsync(target: target, cancellationToken: cancellationToken)
                    : this.MergeAsync(target: target, cancellationToken: cancellationToken);
            default:
                // GitHub reports UNKNOWN while it works the state out, which a later call will find
                return NotArmedAsync(
                    request: target.Request,
                    reason: "GitHub has not worked out the merge state yet; try again"
                );
        }

        return this.ArmAsync(target: target, queue: queue, cancellationToken: cancellationToken);
    }

    private ValueTask<PrAutoMergeResult> ArmAsync(
        AutoMergeTarget target,
        bool queue,
        CancellationToken cancellationToken
    )
    {
        // A queue branch takes its pull requests through auto-merge whatever the repository setting says
        bool autoMergeRefused = !queue && target.MergeState.Repository?.AutoMergeAllowed is false;

        return autoMergeRefused
            ? NotArmedAsync(request: target.Request, reason: "the repository does not allow auto-merge")
            : this.EnableAutoMergeAsync(target: target, queue: queue, cancellationToken: cancellationToken);
    }

    private ValueTask<PrAutoMergeResult> EnableAutoMergeAsync(
        AutoMergeTarget target,
        bool queue,
        CancellationToken cancellationToken
    )
    {
        return WriteAsync(
            target: target,
            write: () =>
                PullRequestWriter.EnableAutoMergeAsync(
                    graphQlClient: this._graphQlClient,
                    pullRequestNodeId: target.NodeId,
                    headSha: target.Request.HeadSha,
                    cancellationToken: cancellationToken
                ),
            step: STEP_AUTO_MERGE,
            outcome: PrAutoMergeOutcome.AutoMergeOn,
            queue: queue
        );
    }

    private ValueTask<PrAutoMergeResult> EnqueueAsync(AutoMergeTarget target, CancellationToken cancellationToken)
    {
        return WriteAsync(
            target: target,
            write: () =>
                PullRequestWriter.EnqueueAsync(
                    graphQlClient: this._graphQlClient,
                    pullRequestNodeId: target.NodeId,
                    headSha: target.Request.HeadSha,
                    cancellationToken: cancellationToken
                ),
            step: STEP_QUEUED,
            outcome: PrAutoMergeOutcome.Queued,
            queue: true
        );
    }

    private ValueTask<PrAutoMergeResult> MergeAsync(AutoMergeTarget target, CancellationToken cancellationToken)
    {
        return WriteAsync(
            target: target,
            write: () =>
                PullRequestWriter.MergeAsync(
                    graphQlClient: this._graphQlClient,
                    pullRequestNodeId: target.NodeId,
                    headSha: target.Request.HeadSha,
                    cancellationToken: cancellationToken
                ),
            step: STEP_MERGED,
            outcome: PrAutoMergeOutcome.Merged,
            queue: false
        );
    }

    private static async ValueTask<PrAutoMergeResult> WriteAsync(
        AutoMergeTarget target,
        Func<ValueTask> write,
        string step,
        PrAutoMergeOutcome outcome,
        bool queue
    )
    {
        PullRequestWriteFailure? failure = await PullRequestWriteSteps.TryWriteAsync(
            write: write,
            step: step,
            steps: []
        );

        return failure is { } failed
            ? Failed(request: target.Request, failure: failed)
            : Done(target: target, outcome: outcome, queue: queue);
    }

    private static PrAutoMergeResult Failed(AutoMergeRequest request, PullRequestWriteFailure failure)
    {
        string reason = PullRequestWriteSteps.Describe(failure.Exception);

        bool mayHaveBeenWritten = PullRequestWriteSteps.MayHaveBeenWritten(failure.Exception);

        return mayHaveBeenWritten
            ? Result(
                outcome: PrAutoMergeOutcome.MayHaveBeenWritten,
                message: $"could not confirm the step {failure.Step} for {request.Reference} ({reason}); GitHub may have made it, so read the pull request before trying again"
            )
            : NotArmedResult(request: request, reason: $"step failed: {failure.Step} ({reason})");
    }

    private static PrAutoMergeResult Done(AutoMergeTarget target, PrAutoMergeOutcome outcome, bool queue)
    {
        string done = outcome switch
        {
            PrAutoMergeOutcome.Merged => "was merged",
            PrAutoMergeOutcome.Queued => "is in the merge queue",
            _ => "has auto-merge on",
        };

        return Result(outcome: outcome, message: $"{target.Request.Reference} {done} at {target.Request.HeadSha}") with
        {
            HeadSha = target.Request.HeadSha,
            MergeQueue = queue,
        };
    }

    private static ValueTask<PrAutoMergeResult> NotArmedAsync(AutoMergeRequest request, string reason)
    {
        PrAutoMergeResult notArmed = NotArmedResult(request: request, reason: reason);

        return ValueTask.FromResult(notArmed);
    }

    private static PrAutoMergeResult NotArmedResult(AutoMergeRequest request, string reason)
    {
        return Result(outcome: PrAutoMergeOutcome.NotArmed, message: $"{request.Reference} was not armed: {reason}");
    }

    private static PrAutoMergeResult Refused(string rule)
    {
        return Result(outcome: PrAutoMergeOutcome.Refused, message: $"auto-merge refused: {rule}") with { Rule = rule };
    }

    private static PrAutoMergeResult Result(PrAutoMergeOutcome outcome, string message)
    {
        return new(Outcome: outcome, Message: message, HeadSha: null, MergeQueue: null, Rule: null);
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Reference} at {HeadSha}")]
    private readonly record struct AutoMergeRequest(string Repository, int Number, string HeadSha)
    {
        public string Reference => $"{this.Repository}#{this.Number.ToString(CultureInfo.InvariantCulture)}";
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Request.Reference}")]
    private readonly record struct AutoMergeTarget(AutoMergeRequest Request, string NodeId, MergeStateNode MergeState);
}
