using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.BodyRules;
using Credfeto.Workflow.GitHub.Branches;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Leaks;
using Credfeto.Workflow.GitHub.Validation;

namespace Credfeto.Workflow.GitHub.PullRequests;

public sealed class PrHandOffService : IPrHandOffService
{
    private const string APPROVAL_KEYWORD_RULE = "approval keyword";

    private const string CONVENTIONAL_COMMITS_RULE = "Conventional Commits title";

    private const string REVIEW_RECORD_HEADING = "### AI Review Loop: reviewed ";

    private const string STEP_TITLE_AND_DESCRIPTION = "title and description set";

    private const string STEP_BOARD = "Workflow board set to Human Review";

    private const string STEP_READY = "marked ready for review";

    private const string STEP_REVIEW_RECORD = "review record posted";

    private const string TITLE_SUBJECT = "title";

    private const string DESCRIPTION_SUBJECT = "description";

    private const string RECORD_SUBJECT = "record";

    private const string PULL_REQUEST_SUBJECT = "pull request";

    private readonly IBoardWriter _boardWriter;
    private readonly IWorkflowBoardResolver _boardResolver;
    private readonly IGitHubGraphQlClient _graphQlClient;
    private readonly ILeakChecker _leakChecker;
    private readonly IPrChecksService _prChecks;
    private readonly IGitHubRestClient _restClient;
    private readonly IWorkflowStatusResolver _statusResolver;

    public PrHandOffService(
        IGitHubRestClient restClient,
        IGitHubGraphQlClient graphQlClient,
        ILeakChecker leakChecker,
        IWorkflowBoardResolver boardResolver,
        IWorkflowStatusResolver statusResolver,
        IBoardWriter boardWriter,
        IPrChecksService prChecks
    )
    {
        this._restClient = restClient;
        this._graphQlClient = graphQlClient;
        this._leakChecker = leakChecker;
        this._boardResolver = boardResolver;
        this._statusResolver = statusResolver;
        this._boardWriter = boardWriter;
        this._prChecks = prChecks;
    }

    public ValueTask<PrHandOffResult> HandOffAsync(
        string repository,
        int pullRequest,
        string title,
        string description,
        string? record,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (pullRequest <= 0)
        {
            throw ParameterValidationException.For(parameterName: "pr", rule: "must be above 0");
        }

        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        int separator = validRepository.IndexOf('/', StringComparison.Ordinal);

        HandOffRequest request = new(
            Repository: validRepository,
            Owner: validRepository[..separator],
            Name: validRepository[(separator + 1)..],
            Number: pullRequest,
            Title: ValidTitle(title),
            Description: ValidText(value: description, parameterName: nameof(description)),
            Record: record is null ? null : ValidText(value: record, parameterName: nameof(record))
        );

        return this.HandOffValidAsync(request: request, cancellationToken: cancellationToken);
    }

    private static string ValidTitle(string title)
    {
        return TitleValidator.IsValidTitle(title)
            ? title
            : throw Usage(parameterName: nameof(title), message: TitleValidator.INVALID_TITLE_MESSAGE);
    }

    // Whitespace and invisible characters alone would show as an empty description or comment on GitHub
    private static string ValidText(string value, string parameterName)
    {
        return TitleValidator.HasVisibleText(value)
            ? value
            : throw Usage(parameterName: parameterName, message: $"the {parameterName} is empty");
    }

    // The message is fixed text naming the rule the value broke, never the rejected value itself
    private static ParameterValidationException Usage(string parameterName, string message)
    {
        return new(message) { ParameterName = parameterName, Rule = message };
    }

    private async ValueTask<PrHandOffResult> HandOffValidAsync(
        HandOffRequest request,
        CancellationToken cancellationToken
    )
    {
        PrHandOffResult? refused = await this.CheckTextAsync(request: request, cancellationToken: cancellationToken);

        if (refused is not null)
        {
            return refused;
        }

        PullRequestBoardTarget board = await PullRequestBoardTarget.ResolveAsync(
            boardResolver: this._boardResolver,
            statusResolver: this._statusResolver,
            repository: request.Repository,
            state: WorkflowStates.HUMAN_REVIEW,
            cancellationToken: cancellationToken
        );

        PullRequestRead read = await this.ReadPullRequestAsync(request: request, cancellationToken: cancellationToken);

        if (read.Result is not null)
        {
            return read.Result;
        }

        PullRequestReadyState state = read.State;

        PrHandOffResult? notReady = await this.CheckReadyAsync(
            request: request,
            state: state,
            cancellationToken: cancellationToken
        );

        if (notReady is not null)
        {
            return notReady;
        }

        PullRequestAutoMergePlan plan = await PullRequestReadiness.PlanAutoMergeAsync(
            restClient: this._restClient,
            repository: request.Repository,
            baseBranch: state.BaseBranch,
            cancellationToken: cancellationToken
        );

        return await this.WriteAsync(
            target: new(Request: request, State: state, Board: board, Plan: plan),
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<PrHandOffResult?> CheckTextAsync(
        HandOffRequest request,
        CancellationToken cancellationToken
    )
    {
        if (!TitleValidator.IsValidPullRequestTitle(request.Title))
        {
            return Refused(subject: TITLE_SUBJECT, rule: CONVENTIONAL_COMMITS_RULE);
        }

        // A title gets the same rules as a body except its length, which the usage checks already limit
        LeakRefusal? titleLeak = this._leakChecker.CheckValue(subject: LeakSubject.TITLE, value: request.Title)
            ?? await this._leakChecker.CheckRepositoryReferencesAsync(
                repository: request.Repository,
                subject: LeakSubject.TITLE,
                text: request.Title,
                cancellationToken: cancellationToken
            );

        if (titleLeak is not null)
        {
            return Refused(subject: TITLE_SUBJECT, rule: LeakRuleNames.Name(titleLeak.Rule));
        }

        PrHandOffResult? description = await this.CheckBodyAsync(
            repository: request.Repository,
            subject: DESCRIPTION_SUBJECT,
            body: request.Description,
            cancellationToken: cancellationToken
        );

        if (description is not null || request.Record is null)
        {
            return description;
        }

        return await this.CheckBodyAsync(
            repository: request.Repository,
            subject: RECORD_SUBJECT,
            body: request.Record,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<PrHandOffResult?> CheckBodyAsync(
        string repository,
        string subject,
        string body,
        CancellationToken cancellationToken
    )
    {
        LeakRefusal? leak = this._leakChecker.CheckBody(body)
            ?? await this._leakChecker.CheckRepositoryReferencesAsync(
                repository: repository,
                subject: LeakSubject.BODY,
                text: body,
                cancellationToken: cancellationToken
            );

        if (leak is not null)
        {
            return Refused(subject: subject, rule: LeakRuleNames.Name(leak.Rule), lineNumber: leak.LineNumber);
        }

        // Such text could be read as a human approving the pull request; quoting a human's own words is allowed
        return ApprovalKeywordMatcher.FindFirstKeywordLine(body) is { } approval
            ? Refused(subject: subject, rule: APPROVAL_KEYWORD_RULE, lineNumber: approval.LineNumber)
            : null;
    }

    private async ValueTask<PullRequestRead> ReadPullRequestAsync(
        HandOffRequest request,
        CancellationToken cancellationToken
    )
    {
        PullRequestStateRead read = await PullRequestReadiness.TryReadStateAsync(
            restClient: this._restClient,
            repository: request.Repository,
            number: request.Number,
            cancellationToken: cancellationToken
        );

        if (read.State is { } found)
        {
            return new(Result: null, State: found);
        }

        return new(
            Result: read.NotFound
                ? Result(
                    outcome: PrHandOffOutcome.NotFound,
                    message: $"the pull request {request.Reference} was not found, or the caller cannot see it"
                )
                : NotHandedOff(request: request, reason: "could not read the pull request", steps: []),
            State: default
        );
    }

    private async ValueTask<PrHandOffResult?> CheckReadyAsync(
        HandOffRequest request,
        PullRequestReadyState state,
        CancellationToken cancellationToken
    )
    {
        string? rule = PullRequestReadiness.Unready(state)
            ?? await PullRequestReadiness.CheckRequiredChecksAsync(
                prChecks: this._prChecks,
                repository: request.Repository,
                number: request.Number,
                headSha: state.HeadSha,
                cancellationToken: cancellationToken
            );

        return rule is null ? null : RefusedPr(rule);
    }

    // The writes run in this order so a pull request is only marked ready once its title, description and board status
    // are final, and auto-merge is only turned on once the review record names the head that was checked
    private async ValueTask<PrHandOffResult> WriteAsync(HandOffTarget target, CancellationToken cancellationToken)
    {
        List<string> steps = [];

        PullRequestWriteFailure? failure = await PullRequestWriteSteps.TryWriteAsync(
            write: () =>
                PullRequestWriter.UpdateTitleAndBodyAsync(
                    restClient: this._restClient,
                    repository: target.Request.Repository,
                    number: target.Request.Number,
                    title: target.Request.Title,
                    body: target.Request.Description,
                    cancellationToken: cancellationToken
                ),
            step: STEP_TITLE_AND_DESCRIPTION,
            steps: steps
        );

        failure ??= await PullRequestWriteSteps.TryWriteAsync(
            write: () => this.SetBoardAsync(target: target, cancellationToken: cancellationToken),
            step: STEP_BOARD,
            steps: steps
        );

        if (failure is null && target.State.Draft)
        {
            failure = await PullRequestWriteSteps.TryWriteAsync(
                write: () =>
                    PullRequestWriter.MarkReadyAsync(
                        graphQlClient: this._graphQlClient,
                        pullRequestNodeId: target.State.NodeId,
                        cancellationToken: cancellationToken
                    ),
                step: STEP_READY,
                steps: steps
            );
        }

        return failure is { } failed
            ? Failed(request: target.Request, failure: failed, steps: steps)
            : await this.RecordAndFinishAsync(target: target, steps: steps, cancellationToken: cancellationToken);
    }

    private async ValueTask<PrHandOffResult> RecordAndFinishAsync(
        HandOffTarget target,
        List<string> steps,
        CancellationToken cancellationToken
    )
    {
        Uri recordUrl;

        try
        {
            recordUrl = await this.PostRecordAsync(target: target, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (PullRequestWriteSteps.IsWriteFailure(exception))
        {
            return Failed(
                request: target.Request,
                failure: new(Step: STEP_REVIEW_RECORD, Exception: exception),
                steps: steps
            );
        }

        steps.Add(STEP_REVIEW_RECORD);

        return await this.FinishAsync(
            target: target,
            recordUrl: recordUrl,
            steps: steps,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<PrHandOffResult> FinishAsync(
        HandOffTarget target,
        Uri recordUrl,
        IReadOnlyList<string> steps,
        CancellationToken cancellationToken
    )
    {
        if (target.Plan.Kind != PrHandOffAutoMerge.On)
        {
            return HandedOff(target: target, recordUrl: recordUrl);
        }

        PullRequestAutoMergeWrite autoMerge = await PullRequestReadiness.TurnOnAutoMergeAsync(
            restClient: this._restClient,
            graphQlClient: this._graphQlClient,
            target: new(
                Repository: target.Request.Repository,
                Number: target.Request.Number,
                NodeId: target.State.NodeId,
                HeadSha: target.State.HeadSha
            ),
            cancellationToken: cancellationToken
        );

        if (autoMerge.HeadMoved)
        {
            return NotHandedOff(
                request: target.Request,
                reason: PullRequestAutoMergeWrite.HEAD_MOVED_REASON,
                steps: steps
            );
        }

        return autoMerge.Failure is { } failed
            ? Failed(request: target.Request, failure: failed, steps: steps)
            : HandedOff(target: target, recordUrl: recordUrl);
    }

    private ValueTask SetBoardAsync(HandOffTarget target, CancellationToken cancellationToken)
    {
        return target.Board.SetAsync(
            boardWriter: this._boardWriter,
            owner: target.Request.Owner,
            name: target.Request.Name,
            number: target.Request.Number,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask<Uri> PostRecordAsync(HandOffTarget target, CancellationToken cancellationToken)
    {
        // The heading names the head that was checked, so the record says what was reviewed whatever is pushed later
        string heading = REVIEW_RECORD_HEADING + target.State.HeadSha;
        string body = target.Request.Record is null ? heading : $"{heading}\n\n{target.Request.Record}";

        return PullRequestWriter.PostCommentAsync(
            restClient: this._restClient,
            repository: target.Request.Repository,
            number: target.Request.Number,
            body: body,
            cancellationToken: cancellationToken
        );
    }

    private static PrHandOffResult Failed(
        HandOffRequest request,
        PullRequestWriteFailure failure,
        IReadOnlyList<string> steps
    )
    {
        string reason = PullRequestWriteSteps.Describe(failure.Exception);

        return PullRequestWriteSteps.MayHaveBeenWritten(failure.Exception)
            ? Result(
                outcome: PrHandOffOutcome.MayHaveBeenHandedOff,
                message: $"could not hand off {request.Reference}, whose last step may have been made ({reason}); read the pull request before trying again"
            ) with
            {
                StepsDone = [.. steps],
            }
            : NotHandedOff(request: request, reason: $"step failed: {failure.Step} ({reason})", steps: steps);
    }

    private static PrHandOffResult NotHandedOff(HandOffRequest request, string reason, IReadOnlyList<string> steps)
    {
        return Result(
            outcome: PrHandOffOutcome.NotHandedOff,
            message: $"{request.Reference} was not handed off: {reason}"
        ) with
        {
            StepsDone = [.. steps],
        };
    }

    private static PrHandOffResult HandedOff(HandOffTarget target, Uri recordUrl)
    {
        string autoMerge = target.Plan.Reason is { } reason ? $"auto-merge not turned on: {reason}" : "auto-merge on";

        return Result(
            outcome: PrHandOffOutcome.HandedOff,
            message: $"{target.Request.Reference} was handed off for human review; {autoMerge}"
        ) with
        {
            HeadSha = target.State.HeadSha,
            ReviewRecordUrl = recordUrl,
            AutoMerge = target.Plan.Kind,
            AutoMergeReason = target.Plan.Reason,
        };
    }

    private static PrHandOffResult RefusedPr(string rule)
    {
        return Refused(subject: PULL_REQUEST_SUBJECT, rule: rule);
    }

    // The refused text is never echoed back: only the subject, the rule and, for a body, the line are reported
    private static PrHandOffResult Refused(string subject, string rule, int? lineNumber = null)
    {
        string line = lineNumber is { } value
            ? $" (line {value.ToString(CultureInfo.InvariantCulture)})"
            : string.Empty;

        return Result(outcome: PrHandOffOutcome.Refused, message: $"{subject} refused: {rule}{line}") with
        {
            Rule = rule,
            LineNumber = lineNumber,
        };
    }

    private static PrHandOffResult Result(PrHandOffOutcome outcome, string message)
    {
        return new(
            Outcome: outcome,
            Message: message,
            HeadSha: null,
            ReviewRecordUrl: null,
            AutoMerge: null,
            AutoMergeReason: null,
            StepsDone: null,
            Rule: null,
            LineNumber: null
        );
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Repository}#{Number}: {Title}")]
    private readonly record struct HandOffRequest(
        string Repository,
        string Owner,
        string Name,
        int Number,
        string Title,
        string Description,
        string? Record
    )
    {
        public string NumberText => this.Number.ToString(CultureInfo.InvariantCulture);

        public string Reference => $"{this.Repository}#{this.NumberText}";
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Result}")]
    private readonly record struct PullRequestRead(PrHandOffResult? Result, PullRequestReadyState State);

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Request.Reference}")]
    private readonly record struct HandOffTarget(
        HandOffRequest Request,
        PullRequestReadyState State,
        PullRequestBoardTarget Board,
        PullRequestAutoMergePlan Plan
    );
}
