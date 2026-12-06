using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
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

// Finalises a Dependabot pull request: marks it ready and turns on auto-merge, nothing else. The title, description and
// Workflow board are never changed and no comment is posted: those belong to pr_hand_off, which every other pull
// request, a Dependabot one an agent has pushed to included, goes through so a human reviews it
public sealed class PrFinaliseDependencyService : IPrFinaliseDependencyService
{
    private const string DEPENDABOT_LOGIN = "dependabot[bot]";

    private const string DEPENDABOT_BRANCH_PREFIX = "dependabot/";

    private const string STEP_READY = "marked ready for review";

    private readonly IGitHubGraphQlClient _graphQlClient;
    private readonly IPrChecksService _prChecks;
    private readonly IGitHubRestClient _restClient;

    public PrFinaliseDependencyService(
        IGitHubRestClient restClient,
        IGitHubGraphQlClient graphQlClient,
        IPrChecksService prChecks
    )
    {
        this._restClient = restClient;
        this._graphQlClient = graphQlClient;
        this._prChecks = prChecks;
    }

    public ValueTask<PrFinaliseDependencyResult> FinaliseAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (pullRequest <= 0)
        {
            throw ParameterValidationException.For(parameterName: "pr", rule: "must be above 0");
        }

        return this.FinaliseValidAsync(
            request: new(Repository: validRepository, Number: pullRequest),
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<PrFinaliseDependencyResult> FinaliseValidAsync(
        FinaliseRequest request,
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
                outcome: PrFinaliseDependencyOutcome.NotFound,
                message: $"the pull request {request.Reference} was not found, or the caller cannot see it"
            );
        }

        if (read.State is not { } state || !IsComplete(state))
        {
            return NotFinalised(request: request, reason: "could not read the pull request", steps: []);
        }

        PrFinaliseDependencyResult? refused = await this.CheckAsync(
            request: request,
            state: state,
            cancellationToken: cancellationToken
        );

        if (refused is not null)
        {
            return refused;
        }

        PullRequestAutoMergePlan plan = await PullRequestReadiness.PlanAutoMergeAsync(
            restClient: this._restClient,
            repository: request.Repository,
            baseBranch: state.BaseBranch,
            cancellationToken: cancellationToken
        );

        return await this.WriteAsync(
            target: new(Request: request, State: state, Plan: plan),
            cancellationToken: cancellationToken
        );
    }

    // What the Dependabot checks need besides what hand-off needs; the head repository may be missing, once deleted
    private static bool IsComplete(in PullRequestReadyState state)
    {
        return state is { HeadBranch: not null, BaseRepository: not null, AuthorLogin: not null };
    }

    // The Dependabot checks come first, then the commits, then the same open, held and required checks as hand-off
    private async ValueTask<PrFinaliseDependencyResult?> CheckAsync(
        FinaliseRequest request,
        PullRequestReadyState state,
        CancellationToken cancellationToken
    )
    {
        string? rule = NotDependabotUpdate(state);

        if (rule is null)
        {
            CommitsVerdict commits = await this.ReadCommitsAsync(
                request: request,
                headSha: state.HeadSha,
                cancellationToken: cancellationToken
            );

            if (commits == CommitsVerdict.Unreadable)
            {
                return NotFinalised(request: request, reason: "could not read the pull request's commits", steps: []);
            }

            rule = commits switch
            {
                CommitsVerdict.NotAllDependabot => "the pull request has commits not authored by Dependabot",
                CommitsVerdict.HeadChanged => "head changed",
                _ => null,
            };
        }

        rule ??= PullRequestReadiness.Unready(state)
            ?? await PullRequestReadiness.CheckRequiredChecksAsync(
                prChecks: this._prChecks,
                repository: request.Repository,
                number: request.Number,
                headSha: state.HeadSha,
                cancellationToken: cancellationToken
            );

        return rule is null ? null : Refused(rule);
    }

    // A fork's branch name is chosen freely, so the branch only counts in the repository itself. Logins ignore case
    private static string? NotDependabotUpdate(in PullRequestReadyState state)
    {
        if (
            state.HeadBranch?.StartsWith(value: DEPENDABOT_BRANCH_PREFIX, comparisonType: StringComparison.Ordinal)
            is not true
        )
        {
            return "the head branch is not a Dependabot branch (dependabot/)";
        }

        if (!StringComparer.OrdinalIgnoreCase.Equals(x: state.HeadRepository, y: state.BaseRepository))
        {
            return "the head branch is not in the repository itself";
        }

        return StringComparer.OrdinalIgnoreCase.Equals(x: state.AuthorLogin, y: DEPENDABOT_LOGIN)
            ? null
            : "the pull request was not opened by Dependabot";
    }

    // A commit anyone else authored, an agent fixing the build included, needs a human's review, so it is never
    // auto-merged by this tool. GitHub lists the commits oldest first, so the last is the head
    private async ValueTask<CommitsVerdict> ReadCommitsAsync(
        FinaliseRequest request,
        string headSha,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<PullRequestCommitResponse> commits;

        try
        {
            commits = await this._restClient.GetAllPagesAsync(
                relativeUri: $"repos/{request.Repository}/pulls/{request.NumberText}/commits?per_page=100",
                pageTypeInfo: GitHubJsonContext.Default.PullRequestCommitResponseArray,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is GitHubInvalidResponseException or HttpRequestException)
        {
            return CommitsVerdict.Unreadable;
        }

        if (commits is [] || commits.Any(commit => commit?.Sha is not { Length: > 0 }))
        {
            return CommitsVerdict.Unreadable;
        }

        if (
            !commits.All(commit =>
                StringComparer.OrdinalIgnoreCase.Equals(x: commit.Author?.Login, y: DEPENDABOT_LOGIN)
            )
        )
        {
            return CommitsVerdict.NotAllDependabot;
        }

        return StringComparer.OrdinalIgnoreCase.Equals(x: commits[^1].Sha, y: headSha)
            ? CommitsVerdict.AllDependabot
            : CommitsVerdict.HeadChanged;
    }

    // The pull request is made ready first, so it is left ready for a human when auto-merge is not turned on
    private async ValueTask<PrFinaliseDependencyResult> WriteAsync(
        FinaliseTarget target,
        CancellationToken cancellationToken
    )
    {
        List<string> steps = [];

        if (target.State.Draft)
        {
            PullRequestWriteFailure? failure = await PullRequestWriteSteps.TryWriteAsync(
                write: () =>
                    PullRequestWriter.MarkReadyAsync(
                        graphQlClient: this._graphQlClient,
                        pullRequestNodeId: target.State.NodeId,
                        cancellationToken: cancellationToken
                    ),
                step: STEP_READY,
                steps: steps
            );

            if (failure is { } failed)
            {
                return Failed(request: target.Request, failure: failed, steps: steps);
            }
        }

        return target.Plan.Kind == PrHandOffAutoMerge.On
            ? await this.EnableAutoMergeAsync(target: target, steps: steps, cancellationToken: cancellationToken)
            : Finalised(target);
    }

    private async ValueTask<PrFinaliseDependencyResult> EnableAutoMergeAsync(
        FinaliseTarget target,
        List<string> steps,
        CancellationToken cancellationToken
    )
    {
        PullRequestAutoMergeTarget autoMergeTarget = new(
            Repository: target.Request.Repository,
            Number: target.Request.Number,
            NodeId: target.State.NodeId,
            HeadSha: target.State.HeadSha
        );

        PullRequestAutoMergeWrite written = await PullRequestReadiness.TurnOnAutoMergeAsync(
            target: autoMergeTarget,
            restClient: this._restClient,
            graphQlClient: this._graphQlClient,
            cancellationToken: cancellationToken
        );

        return written switch
        {
            { HeadMoved: true } => NotFinalised(
                request: target.Request,
                reason: PullRequestAutoMergeWrite.HEAD_MOVED_REASON,
                steps: steps
            ),
            { Failure: { } failed } => Failed(request: target.Request, failure: failed, steps: steps),
            _ => Finalised(target),
        };
    }

    private static PrFinaliseDependencyResult Failed(
        FinaliseRequest request,
        PullRequestWriteFailure failure,
        IReadOnlyList<string> steps
    )
    {
        string reason = PullRequestWriteSteps.Describe(failure.Exception);

        if (!PullRequestWriteSteps.MayHaveBeenWritten(failure.Exception))
        {
            return NotFinalised(request: request, reason: $"step failed: {failure.Step} ({reason})", steps: steps);
        }

        return Result(
            outcome: PrFinaliseDependencyOutcome.MayHaveBeenFinalised,
            message: $"could not finalise {request.Reference}, whose last step may have been made ({reason}); read the pull request before trying again"
        ) with
        {
            StepsDone = [.. steps],
        };
    }

    private static PrFinaliseDependencyResult NotFinalised(
        FinaliseRequest request,
        string reason,
        IReadOnlyList<string> steps
    )
    {
        return Result(
            outcome: PrFinaliseDependencyOutcome.NotFinalised,
            message: $"{request.Reference} was not finalised: {reason}"
        ) with
        {
            StepsDone = [.. steps],
        };
    }

    private static PrFinaliseDependencyResult Finalised(FinaliseTarget target)
    {
        string autoMerge = target.Plan.Reason is { } reason
            ? $"auto-merge not turned on: {reason}, so it is left ready for a human"
            : "auto-merge on";

        return Result(
            outcome: PrFinaliseDependencyOutcome.Finalised,
            message: $"{target.Request.Reference} was finalised; {autoMerge}"
        ) with
        {
            HeadSha = target.State.HeadSha,
            AutoMerge = target.Plan.Kind,
            AutoMergeReason = target.Plan.Reason,
        };
    }

    private static PrFinaliseDependencyResult Refused(string rule)
    {
        return Result(
            outcome: PrFinaliseDependencyOutcome.Refused,
            message: $"finalise-dependency refused: {rule}"
        ) with
        {
            Rule = rule,
        };
    }

    private static PrFinaliseDependencyResult Result(PrFinaliseDependencyOutcome outcome, string message)
    {
        return new(
            Outcome: outcome,
            Message: message,
            HeadSha: null,
            AutoMerge: null,
            AutoMergeReason: null,
            StepsDone: null,
            Rule: null
        );
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Reference}")]
    private readonly record struct FinaliseRequest(string Repository, int Number)
    {
        public string NumberText => this.Number.ToString(CultureInfo.InvariantCulture);

        public string Reference => $"{this.Repository}#{this.NumberText}";
    }

    private enum CommitsVerdict
    {
        AllDependabot,
        NotAllDependabot,
        HeadChanged,
        Unreadable,
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Request.Reference}")]
    private readonly record struct FinaliseTarget(
        FinaliseRequest Request,
        PullRequestReadyState State,
        PullRequestAutoMergePlan Plan
    );
}
