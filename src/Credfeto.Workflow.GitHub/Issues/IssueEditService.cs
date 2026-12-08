using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Editing;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Validation;

namespace Credfeto.Workflow.GitHub.Issues;

public sealed class IssueEditService : IIssueEditService
{
    public const string NOTHING_TO_EDIT_MESSAGE = ItemEdit.NOTHING_TO_EDIT_MESSAGE;

    private readonly ClaimServices _claims;

    private readonly ILabelFallbackWriter _labelFallbackWriter;

    private readonly ILeakChecker _leakChecker;

    private readonly IGitHubRestClient _restClient;

    public IssueEditService(
        IGitHubRestClient restClient,
        ILeakChecker leakChecker,
        ILabelFallbackWriter labelFallbackWriter,
        IClaimLabelWriter claimLabelWriter,
        IRepositoryVisibilityLookup visibilityLookup
    )
    {
        this._restClient = restClient;
        this._leakChecker = leakChecker;
        this._labelFallbackWriter = labelFallbackWriter;
        this._claims = new(Writer: claimLabelWriter, Visibility: visibilityLookup);
    }

    public ValueTask<IssueEditResult> EditAsync(
        string repository,
        int issue,
        string? title,
        string? body,
        string? priority,
        bool assignSelf,
        bool unclaim,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (issue <= 0)
        {
            throw ParameterValidationException.For(parameterName: nameof(issue), rule: "must be above 0");
        }

        if (title is null && body is null && priority is null && !assignSelf && !unclaim)
        {
            throw ItemEdit.Usage(parameterName: nameof(title), message: NOTHING_TO_EDIT_MESSAGE);
        }

        if (assignSelf && unclaim)
        {
            throw ItemEdit.Usage(parameterName: nameof(unclaim), message: ItemEdit.ASSIGN_SELF_AND_UNCLAIM_MESSAGE);
        }

        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        string owner = validRepository[..validRepository.IndexOf(value: '/', comparisonType: StringComparison.Ordinal)];

        EditRequest request = new(
            Repository: validRepository,
            Number: issue,
            Title: title is null ? null : ValidTitle(owner: owner, title: title),
            Body: body is null ? null : ItemEdit.ValidBody(body),
            Priority: PriorityEdit.ValidPriority(priority),
            AssignSelf: assignSelf,
            Unclaim: unclaim
        );

        return this.EditValidAsync(request: request, cancellationToken: cancellationToken);
    }

    private static string ValidTitle(string owner, string title)
    {
        if (!TitleValidator.IsValidTitle(title))
        {
            throw ItemEdit.Usage(parameterName: nameof(title), message: TitleValidator.INVALID_TITLE_MESSAGE);
        }

        return TitleValidator.IsValidIssueTitle(owner: owner, title: title)
            ? title
            : throw ItemEdit.Usage(parameterName: nameof(title), message: TitleValidator.INVALID_ISSUE_TITLE_MESSAGE);
    }

    private async ValueTask<IssueEditResult> EditValidAsync(EditRequest request, CancellationToken cancellationToken)
    {
        EditRefusal? refusal = await ItemEdit.CheckTextAsync(
            leakChecker: this._leakChecker,
            request: request,
            cancellationToken: cancellationToken
        );

        if (refusal is { } refused)
        {
            return Refused(refused);
        }

        string? login = null;

        if (request.NeedsLogin)
        {
            login = await ItemEdit.ReadLoginAsync(restClient: this._restClient, cancellationToken: cancellationToken);

            if (login is null)
            {
                return NotEdited(request: request, reason: "could not read the signed-in account");
            }
        }

        IssueRead read = await this.ReadIssueAsync(request: request, cancellationToken: cancellationToken);

        if (read.Result is not null)
        {
            return read.Result;
        }

        return await this.EditItemAsync(
            request: request,
            state: read.State,
            login: login,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<IssueEditResult> EditItemAsync(
        EditRequest request,
        EditState state,
        string? login,
        CancellationToken cancellationToken
    )
    {
        if (ItemEdit.CheckAssignee(state: state, login: request.AssignSelf ? login : null) is { } assigneeRefusal)
        {
            return Refused(assigneeRefusal);
        }

        if (PriorityEdit.CheckPriority(request: request, state: state) is { } priorityRefusal)
        {
            return Refused(priorityRefusal);
        }

        PriorityChange priority = PriorityEdit.Plan(request: request, state: state);

        if (ItemEdit.IsUnchanged(request: request, state: state, login: login, priority: priority))
        {
            return Result(
                outcome: IssueEditOutcome.Unchanged,
                message: $"{request.Reference} already is as asked, so nothing was written"
            ) with
            {
                Url = state.Url,
            };
        }

        string? labelFailure = await PriorityEdit.EnsureLabelExistsAsync(
            restClient: this._restClient,
            request: request,
            change: priority,
            cancellationToken: cancellationToken
        );

        if (labelFailure is not null)
        {
            return NotEdited(request: request, reason: labelFailure);
        }

        return await this.WriteAsync(
            request: request,
            state: state,
            login: login,
            priority: priority,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<IssueEditResult> WriteAsync(
        EditRequest request,
        EditState state,
        string? login,
        PriorityChange priority,
        CancellationToken cancellationToken
    )
    {
        EditWrite written = await ClaimingEdit.WriteAsync(
            claims: this._claims,
            restClient: this._restClient,
            request: request,
            state: state,
            login: login,
            priority: priority,
            answer: new EditAnswer<IssueEditResponse>(
                TypeInfo: GitHubJsonContext.Default.IssueEditResponse,
                Number: static response => response.Number,
                Assignees: static response => response.Assignees?.Select(static assignee => assignee?.Login),
                Labels: static response => response.Labels?.Select(static label => label?.Name)
            ),
            cancellationToken: cancellationToken
        );

        return written.Outcome switch
        {
            EditWriteOutcome.Rejected => NotEdited(request: request, reason: written.Reason),
            EditWriteOutcome.MayHaveBeenEdited => MayHaveBeenEdited(request: request, reason: written.Reason),
            _ => Written(request: request, written: written) with
            {
                Url = state.Url,
                OldPriority = priority.OldPriority,
                NewPriority = priority.NewPriority,
                Note = await this.LabelsNoteAsync(
                    request: request,
                    state: state,
                    priority: priority,
                    written: written,
                    cancellationToken: cancellationToken
                ),
            },
        };
    }

    // The reason of a claim outcome is the whole message after the reference
    private static IssueEditResult Written(EditRequest request, EditWrite written)
    {
        return written.Outcome switch
        {
            EditWriteOutcome.Edited => Result(
                outcome: IssueEditOutcome.Edited,
                message: $"{request.Reference} was edited"
            ),
            EditWriteOutcome.NotAssigned => Result(
                outcome: IssueEditOutcome.Failed,
                message: $"{request.Reference} was edited but {written.Reason}"
            ),
            EditWriteOutcome.Claimed => Result(
                outcome: IssueEditOutcome.Claimed,
                message: $"{request.Reference} {written.Reason}"
            ),
            EditWriteOutcome.Unclaimed => Result(
                outcome: IssueEditOutcome.Unclaimed,
                message: $"{request.Reference} {written.Reason}"
            ),
            _ => Result(outcome: IssueEditOutcome.Failed, message: $"{request.Reference} {written.Reason}"),
        };
    }

    // Only a write that sent labels can have had them dropped
    private ValueTask<string?> LabelsNoteAsync(
        EditRequest request,
        EditState state,
        PriorityChange priority,
        EditWrite written,
        CancellationToken cancellationToken
    )
    {
        if (priority is not { Labels: { } labels, NewPriority: { } newPriority })
        {
            return ValueTask.FromResult<string?>(null);
        }

        return LabelVerifier.EnsureAppliedAsync(
            fallbackWriter: this._labelFallbackWriter,
            target: new(
                Repository: request.Repository,
                Number: request.Number,
                Url: state.Url,
                Priority: newPriority,
                Labels: labels
            ),
            applied: written.Labels,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<IssueRead> ReadIssueAsync(EditRequest request, CancellationToken cancellationToken)
    {
        IssueEditResponse response;

        try
        {
            response = await this._restClient.GetAsync(
                relativeUri: $"repos/{request.Repository}/issues/{request.NumberText}",
                responseTypeInfo: GitHubJsonContext.Default.IssueEditResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return NotFound(request: request, reason: "or the caller cannot see it");
        }
        catch (Exception exception) when (ItemEdit.IsGitHubFailure(exception))
        {
            return Unreadable(request);
        }

        // Pull requests share the issue number space and the issues endpoint answers for them too, but only issues
        // are edited here
        if (response.PullRequest is not null)
        {
            return NotFound(request: request, reason: "it is a pull request");
        }

        return
            ItemEdit.ToState(
                request: request,
                urlPattern: CreatedItemUrl.IssueUrl(),
                number: response.Number,
                htmlUrl: response.HtmlUrl,
                title: response.Title,
                body: response.Body,
                assigneeLogins: response.Assignees?.Select(static assignee => assignee?.Login),
                labelNames: response.Labels?.Select(static label => label?.Name)
            )
                is { } state
            ? new(Result: null, State: state)
            : Unreadable(request);
    }

    private static IssueRead NotFound(EditRequest request, string reason)
    {
        return new(
            Result: Result(
                outcome: IssueEditOutcome.NotFound,
                message: $"the issue {request.Reference} was not found, {reason}"
            ),
            State: default
        );
    }

    private static IssueRead Unreadable(EditRequest request)
    {
        return new(Result: NotEdited(request: request, reason: "could not read the issue"), State: default);
    }

    private static IssueEditResult NotEdited(EditRequest request, string reason)
    {
        return Result(outcome: IssueEditOutcome.Failed, message: $"{request.Reference} was not edited: {reason}");
    }

    private static IssueEditResult MayHaveBeenEdited(EditRequest request, string reason)
    {
        return Result(
            outcome: IssueEditOutcome.Failed,
            message: $"{request.Reference} may have been edited ({reason}); read the issue before trying again"
        );
    }

    // The refused text is never echoed back: only the subject, the rule and, for a body, the line are reported
    private static IssueEditResult Refused(EditRefusal refusal)
    {
        string line = refusal.LineNumber is { } value
            ? $" (line {value.ToString(CultureInfo.InvariantCulture)})"
            : string.Empty;

        return Result(
            outcome: IssueEditOutcome.Refused,
            message: $"{refusal.Subject} refused: {refusal.Rule}{line}"
        ) with
        {
            Rule = refusal.Rule,
            LineNumber = refusal.LineNumber,
        };
    }

    private static IssueEditResult Result(IssueEditOutcome outcome, string message)
    {
        return new(
            Outcome: outcome,
            Message: message,
            Url: null,
            Rule: null,
            LineNumber: null,
            OldPriority: null,
            NewPriority: null,
            Note: null
        );
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Result}")]
    private readonly record struct IssueRead(IssueEditResult? Result, EditState State);
}
