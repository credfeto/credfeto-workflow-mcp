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
using Credfeto.Workflow.GitHub.Board;
using Credfeto.Workflow.GitHub.Editing;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Leaks;
using Credfeto.Workflow.GitHub.Validation;

namespace Credfeto.Workflow.GitHub.Issues;

public sealed class IssueCreateService : IIssueCreateService
{
    private const string LABELS_PARAMETER = "labels";

    private const string BOARD_TOKEN_NOTE =
        "the caller's token could not put the issue on the Workflow board, so the server's board token added it as Not Started";

    private readonly IBoardFallbackWriter _boardFallbackWriter;
    private readonly IBoardWriter _boardWriter;
    private readonly IWorkflowBoardResolver _boardResolver;
    private readonly IRepositoryLabelEnsurer _labelEnsurer;
    private readonly ILabelFallbackWriter _labelFallbackWriter;
    private readonly ILabelListService _labelList;
    private readonly ILeakChecker _leakChecker;
    private readonly IGitHubRestClient _restClient;
    private readonly IWorkflowStatusResolver _statusResolver;

    public IssueCreateService(
        IGitHubRestClient restClient,
        ILeakChecker leakChecker,
        IWorkflowBoardResolver boardResolver,
        IWorkflowStatusResolver statusResolver,
        IBoardWriter boardWriter,
        IBoardFallbackWriter boardFallbackWriter,
        ILabelFallbackWriter labelFallbackWriter,
        IRepositoryLabelEnsurer labelEnsurer,
        ILabelListService labelList
    )
    {
        this._labelEnsurer = labelEnsurer;
        this._labelList = labelList;
        this._restClient = restClient;
        this._leakChecker = leakChecker;
        this._boardResolver = boardResolver;
        this._statusResolver = statusResolver;
        this._boardWriter = boardWriter;
        this._boardFallbackWriter = boardFallbackWriter;
        this._labelFallbackWriter = labelFallbackWriter;
    }

    public ValueTask<IssueCreateResponse> CreateAsync(
        string repository,
        string priority,
        string title,
        string body,
        IReadOnlyList<string>? labels,
        IReadOnlyList<string>? assignees,
        bool assignSelf,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validPriority = ValidPriority(priority);

        NewIssue issue = ValidIssue(
            repository: validRepository,
            priority: validPriority,
            title: title,
            body: body,
            labels: labels,
            assignees: assignees,
            assignSelf: assignSelf
        );

        return this.CreateValidAsync(issue: issue, cancellationToken: cancellationToken);
    }

    public ValueTask<IssueCreateResponse> CreateTrackerAsync(
        string repository,
        string title,
        string body,
        IReadOnlyList<string>? labels,
        IReadOnlyList<string>? assignees,
        bool assignSelf,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        NewIssue issue = ValidIssue(
            repository: validRepository,
            priority: null,
            title: title,
            body: body,
            labels: labels,
            assignees: assignees,
            assignSelf: assignSelf
        );

        return this.CreateValidTrackerAsync(issue: issue, cancellationToken: cancellationToken);
    }

    private static NewIssue ValidIssue(
        string repository,
        string? priority,
        string title,
        string body,
        IReadOnlyList<string>? labels,
        IReadOnlyList<string>? assignees,
        bool assignSelf
    )
    {
        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        int separator = repository.IndexOf(value: '/', comparisonType: StringComparison.Ordinal);
        string owner = repository[..separator];

        return new(
            Repository: repository,
            Owner: owner,
            Name: repository[(separator + 1)..],
            Title: ValidTitle(owner: owner, title: title),
            Body: ValidBody(body),
            Priority: priority,
            Labels: IssueLabels(priority: priority, labels: labels ?? []),
            Assignees: IssueAssignees(assignees ?? []),
            AssignSelf: assignSelf
        );
    }

    // Logins are not case-sensitive on GitHub, so a repeat in any case is dropped
    private static IReadOnlyList<string> IssueAssignees(IReadOnlyList<string> assignees)
    {
        return
        [
            .. assignees
                .Select(static assignee => GitHubNames.Login(value: assignee, parameterName: nameof(assignees)))
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    private static string ValidPriority(string priority)
    {
        if (string.IsNullOrWhiteSpace(priority))
        {
            throw Usage(
                parameterName: nameof(priority),
                message: $"--priority is required ({StandardLabels.PriorityList})"
            );
        }

        return StandardLabels.FindPriority(priority)
            ?? throw Usage(
                parameterName: nameof(priority),
                message: $"unknown --priority (expected {StandardLabels.PriorityList})"
            );
    }

    private static string ValidTitle(string owner, string title)
    {
        if (!TitleValidator.IsValidTitle(title))
        {
            throw Usage(parameterName: nameof(title), message: TitleValidator.INVALID_TITLE_MESSAGE);
        }

        return TitleValidator.IsValidIssueTitle(owner: owner, title: title)
            ? title
            : throw Usage(parameterName: nameof(title), message: TitleValidator.INVALID_ISSUE_TITLE_MESSAGE);
    }

    private static string ValidBody(string body)
    {
        // Whitespace and invisible characters alone would show as an empty body on GitHub
        return TitleValidator.HasVisibleText(body)
            ? body
            : throw Usage(parameterName: nameof(body), message: "the body is empty");
    }

    // Sort order: the priority first, when there is one, then each label in the caller's order, in its standard
    // spelling when it is a standard one, with a repeat in any case dropped
    private static IReadOnlyList<string> IssueLabels(string? priority, IReadOnlyList<string> labels)
    {
        List<string> issueLabels = priority is null ? [] : [priority];
        HashSet<string> seen = [with(StringComparer.OrdinalIgnoreCase), .. issueLabels];

        foreach (string label in labels.Select(ValidLabel))
        {
            if (StandardLabels.FindPriority(label) is { } canonical)
            {
                // The label is one of the priority names, so echoing it back cannot leak anything
                throw Usage(
                    parameterName: nameof(labels),
                    message: PriorityLabelRefusal(priority: priority, label: label, canonical: canonical)
                );
            }

            string name = StandardLabels.FindStandard(label) ?? label;

            if (seen.Add(name))
            {
                issueLabels.Add(name);
            }
        }

        return issueLabels;
    }

    // A tracker has no priority at all, so it cannot be pointed at --priority
    private static string PriorityLabelRefusal(string? priority, string label, string canonical)
    {
        return priority is null
            ? $"'{label}' is a priority; a tracker issue has no priority label"
            : $"'{label}' is a priority; use --priority {canonical}, not --label";
    }

    private static string ValidLabel(string label)
    {
        string validLabel = GitHubNames.Label(value: label, parameterName: LABELS_PARAMETER);

        return TitleValidator.HasVisibleText(validLabel)
            ? validLabel
            : throw ParameterValidationException.For(
                parameterName: LABELS_PARAMETER,
                rule: "it must contain a visible character"
            );
    }

    // The message is fixed text naming the rule the value broke, never the rejected value itself
    private static ParameterValidationException Usage(string parameterName, string message)
    {
        return new(message) { ParameterName = parameterName, Rule = message };
    }

    private async ValueTask<IssueCreateResponse> CreateValidAsync(NewIssue issue, CancellationToken cancellationToken)
    {
        await this.CheckLeaksAsync(issue: issue, cancellationToken: cancellationToken);

        IReadOnlyList<string> assignees = await this.AssigneesAsync(issue: issue, cancellationToken: cancellationToken);

        // The board is resolved before anything is written, so a board that cannot be used fails here and leaves no
        // issue behind; one the board token has to create is created after the issue
        CallerBoard? board = await this.ResolveBoardAsync(issue: issue, cancellationToken: cancellationToken);

        string? createdLabelsNote = await this.EnsureLabelsExistAsync(
            issue: issue,
            cancellationToken: cancellationToken
        );

        CreatedIssue created = await this.CreateIssueAsync(
            issue: issue,
            assignees: assignees,
            cancellationToken: cancellationToken
        );

        string? notAssigned = NotAssigned(requested: assignees, assigned: created.Assignees);

        string? labelsNote = await LabelVerifier.EnsureAppliedAsync(
            fallbackWriter: this._labelFallbackWriter,
            target: new(
                Repository: issue.Repository,
                Number: created.Number,
                Url: created.Url,
                Priority: issue.Labels[0],
                Labels: issue.Labels
            ),
            applied: created.Labels,
            cancellationToken: cancellationToken
        );

        // A failure that ends the call still names what else went wrong, so none of it is lost
        string? unreported = JoinNotes(notAssigned, createdLabelsNote, labelsNote);

        string? boardNote = await this.PutOnBoardWithAssigneesAsync(
            issue: issue,
            created: created,
            board: board,
            notAssigned: unreported,
            cancellationToken: cancellationToken
        );

        if (notAssigned is not null)
        {
            throw new IssueCreateNotAssignedException($"{unreported}; the issue was created: {created.Url}")
            {
                Url = created.Url,
            };
        }

        return new(Url: created.Url, Note: JoinNotes(createdLabelsNote, labelsNote, boardNote));
    }

    // A tracker never goes on the board, so the board is neither resolved nor written and the board token never adds it
    private async ValueTask<IssueCreateResponse> CreateValidTrackerAsync(
        NewIssue issue,
        CancellationToken cancellationToken
    )
    {
        await this.CheckLeaksAsync(issue: issue, cancellationToken: cancellationToken);

        IReadOnlyList<string> assignees = await this.AssigneesAsync(issue: issue, cancellationToken: cancellationToken);

        await this.RequireLabelsExistAsync(issue: issue, cancellationToken: cancellationToken);

        CreatedIssue created = await this.CreateIssueAsync(
            issue: issue,
            assignees: assignees,
            cancellationToken: cancellationToken
        );

        string? notAssigned = NotAssigned(requested: assignees, assigned: created.Assignees);

        // No label is a priority, so the empty priority matches none and any priority GitHub kept is reported
        string? labelsNote = await LabelVerifier.EnsureAppliedAsync(
            fallbackWriter: this._labelFallbackWriter,
            target: new(
                Repository: issue.Repository,
                Number: created.Number,
                Url: created.Url,
                Priority: string.Empty,
                Labels: issue.Labels
            ),
            applied: created.Labels,
            cancellationToken: cancellationToken
        );

        if (notAssigned is not null)
        {
            throw new IssueCreateNotAssignedException(
                $"{JoinNotes(notAssigned, labelsNote)}; the issue was created: {created.Url}"
            )
            {
                Url = created.Url,
            };
        }

        return new(Url: created.Url, Note: labelsNote);
    }

    // A tracker only takes labels the repository already has: a missing one refuses the create before anything is
    // written, rather than creating it
    private async ValueTask RequireLabelsExistAsync(NewIssue issue, CancellationToken cancellationToken)
    {
        if (issue.Labels.Count == 0)
        {
            return;
        }

        LabelListResponse existing;

        try
        {
            existing = await this._labelList.ListAsync(
                repository: issue.Repository,
                cancellationToken: cancellationToken
            );
        }
        catch (LabelListFailedException exception)
        {
            // The listing's message is fixed text naming only the repository
            throw new IssueCreateFailedException(message: exception.Message, innerException: exception);
        }

        HashSet<string> present = [with(StringComparer.OrdinalIgnoreCase), .. existing.Labels];

        // The label has passed the leak check, so it is safe to name
        string? missing = issue.Labels.FirstOrDefault(label => !present.Contains(label));

        if (missing is not null)
        {
            throw new IssueCreateFailedException(
                $"the label '{missing}' does not exist in {issue.Repository}, so the issue was not created"
            );
        }
    }

    private static string? JoinNotes(params string?[] candidates)
    {
        string[] notes = [.. candidates.OfType<string>()];

        return notes.Length == 0 ? null : string.Join(separator: "; ", value: notes);
    }

    private async ValueTask<IReadOnlyList<string>> AssigneesAsync(NewIssue issue, CancellationToken cancellationToken)
    {
        if (!issue.AssignSelf)
        {
            return issue.Assignees;
        }

        string login = await ItemEdit.ReadLoginAsync(restClient: this._restClient, cancellationToken: cancellationToken)
            ?? throw new IssueCreateFailedException("could not read the signed-in account");

        return ItemEdit.WithAssignee(assignees: issue.Assignees, login: login);
    }

    // GitHub creates the issue without any assignee it cannot assign, such as an account without push access, and
    // answers as a success, so only the assignees in the answer show which were taken
    private static string? NotAssigned(IReadOnlyList<string> requested, IReadOnlyList<string> assigned)
    {
        string[] missing = [.. requested.Where(login => !ItemEdit.IsAssigned(assignees: assigned, login: login))];

        return missing.Length == 0 ? null : ItemEdit.NotAssignedReason(missing);
    }

    // The issue is put on the board whatever happened to its assignees, and a board failure still reports them
    private async ValueTask<string?> PutOnBoardWithAssigneesAsync(
        NewIssue issue,
        CreatedIssue created,
        CallerBoard? board,
        string? notAssigned,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await this.PutOnBoardAsync(
                issue: issue,
                created: created,
                board: board,
                cancellationToken: cancellationToken
            );
        }
        catch (IssueCreateBoardWriteException exception) when (notAssigned is not null)
        {
            throw new IssueCreateBoardWriteException(
                message: $"{exception.Message}; {notAssigned}",
                innerException: exception
            )
            {
                Url = exception.Url,
            };
        }
    }

    private ValueTask<CallerBoard?> ResolveBoardAsync(NewIssue issue, CancellationToken cancellationToken)
    {
        return CallerBoardResolver.ResolveAsync(
            boardResolver: this._boardResolver,
            statusResolver: this._statusResolver,
            boardFallbackWriter: this._boardFallbackWriter,
            repository: issue.Repository,
            state: WorkflowStates.NOT_STARTED,
            cancellationToken: cancellationToken
        );
    }

    private bool CanUseBoardToken(Exception exception)
    {
        return CallerBoardResolver.CanUseBoardToken(
            boardFallbackWriter: this._boardFallbackWriter,
            exception: exception
        );
    }

    private async ValueTask CheckLeaksAsync(NewIssue issue, CancellationToken cancellationToken)
    {
        ThrowIfRefused(this._leakChecker.CheckBody(issue.Body));
        ThrowIfRefused(
            await this._leakChecker.CheckRepositoryReferencesAsync(
                repository: issue.Repository,
                subject: LeakSubject.BODY,
                text: issue.Body,
                cancellationToken: cancellationToken
            )
        );

        await this.CheckValueAsync(
            repository: issue.Repository,
            subject: LeakSubject.TITLE,
            value: issue.Title,
            cancellationToken: cancellationToken
        );

        // The priority is one of five fixed names, so only the labels the caller gave are checked
        int callerLabelsStart = issue.Priority is null ? 0 : 1;

        foreach (string label in issue.Labels.Skip(callerLabelsStart))
        {
            await this.CheckValueAsync(
                repository: issue.Repository,
                subject: LeakSubject.LABEL,
                value: label,
                cancellationToken: cancellationToken
            );
        }
    }

    // A title or a label gets the same rules as a body except its length, which the usage checks already limit
    private async ValueTask CheckValueAsync(
        string repository,
        LeakSubject subject,
        string value,
        CancellationToken cancellationToken
    )
    {
        ThrowIfRefused(this._leakChecker.CheckValue(subject: subject, value: value));
        ThrowIfRefused(
            await this._leakChecker.CheckRepositoryReferencesAsync(
                repository: repository,
                subject: subject,
                text: value,
                cancellationToken: cancellationToken
            )
        );
    }

    // The refused text is never echoed back: only the subject, the rule and, for a body, the line are reported
    private static void ThrowIfRefused(LeakRefusal? refusal)
    {
        if (refusal is null)
        {
            return;
        }

        string subject = SubjectName(refusal.Subject);
        string rule = LeakRuleNames.Name(refusal.Rule);
        int? lineNumber = refusal.Subject == LeakSubject.BODY ? refusal.LineNumber : null;
        string line = lineNumber is { } number
            ? $" (line {number.ToString(CultureInfo.InvariantCulture)})"
            : string.Empty;

        throw new IssueCreateRefusedException($"{subject} refused: {rule}{line}")
        {
            Subject = subject,
            Rule = rule,
            LineNumber = lineNumber,
        };
    }

    private static string SubjectName(LeakSubject subject)
    {
        return subject switch
        {
            LeakSubject.BODY => "body",
            LeakSubject.TITLE => "title",
            _ => "label",
        };
    }

    // Returns the note naming the labels that had to be created
    private async ValueTask<string?> EnsureLabelsExistAsync(NewIssue issue, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<string> created = await this._labelEnsurer.EnsureAsync(
                repository: issue.Repository,
                neededLabels: issue.Labels,
                cancellationToken: cancellationToken
            );

            return LabelCreation.CreatedNote(created);
        }
        catch (RepositoryLabelsException exception)
        {
            // The ensurer's message is fixed text naming only the repository and a label the caller gave
            throw new IssueCreateFailedException(message: exception.Message, innerException: exception);
        }
    }

    private async ValueTask<CreatedIssue> CreateIssueAsync(
        NewIssue issue,
        IReadOnlyList<string> assignees,
        CancellationToken cancellationToken
    )
    {
        IssueResponse response;

        try
        {
            response = await this._restClient.PostAsync(
                relativeUri: $"repos/{issue.Repository}/issues",
                body: new IssueCreateRequest(
                    Title: issue.Title,
                    Body: issue.Body,
                    Labels: issue.Labels,
                    Assignees: assignees.Count == 0 ? null : assignees
                ),
                requestTypeInfo: GitHubJsonContext.Default.IssueCreateRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new IssueCreateFailedException(
                message: $"could not create the issue in {issue.Repository}",
                innerException: exception
            );
        }

        return Created(
            url: response.HtmlUrl ?? string.Empty,
            nodeId: response.NodeId,
            assignees: [.. response.Assignees?.Select(static assignee => assignee?.Login).OfType<string>() ?? []],
            labels: [.. response.Labels?.Select(static label => label?.Name).OfType<string>() ?? []]
        );
    }

    private static CreatedIssue Created(
        string url,
        string? nodeId,
        IReadOnlyList<string> assignees,
        IReadOnlyList<string> labels
    )
    {
        if (CreatedItemUrl.TryParse(pattern: CreatedItemUrl.IssueUrl(), url: url, out Uri? uri, out int number))
        {
            return new(Url: uri, Number: number, NodeId: nodeId, Assignees: assignees, Labels: labels);
        }

        // The issue may exist, so what GitHub returned is named, on one line, rather than lost
        throw new IssueCreateFailedException(
            $"unexpected result for the new issue, which may have been created: {UpstreamText.ReplaceLineBreaking(url)}"
        );
    }

    // The status is never read back: the writer already fails on any response that does not confirm the change.
    // Returns the note to give the caller when the board token was needed
    private async ValueTask<string?> PutOnBoardAsync(
        NewIssue issue,
        CreatedIssue created,
        CallerBoard? board,
        CancellationToken cancellationToken
    )
    {
        if (board is { } callerBoard)
        {
            try
            {
                await this._boardWriter.SetItemStatusAsync(
                    owner: issue.Owner,
                    repo: issue.Name,
                    kind: WorkItemKind.ISSUE,
                    number: created.Number,
                    project: callerBoard.Project,
                    fieldId: callerBoard.Option.FieldId,
                    fieldName: callerBoard.Option.FieldName,
                    optionId: callerBoard.Option.OptionId,
                    cancellationToken: cancellationToken
                );

                return null;
            }
            catch (Exception exception)
                when (exception
                        is BoardWriteException
                            or GitHubGraphQlException
                            or GitHubInvalidResponseException
                            or HttpRequestException
                )
            {
                if (!this.CanUseBoardToken(exception))
                {
                    throw NotOnBoard(created: created, exception: exception);
                }
            }
        }

        await this.AddWithBoardTokenAsync(issue: issue, created: created, cancellationToken: cancellationToken);

        return BOARD_TOKEN_NOTE;
    }

    private static IssueCreateBoardWriteException NotOnBoard(CreatedIssue created, Exception exception)
    {
        // A board write failure is fixed text; anything else may carry upstream detail, so it gets a fixed message
        string reason =
            exception is BoardWriteException ? exception.Message : $"could not put {created.Url} on the Workflow board";

        return new(message: $"{reason}; the issue was already created: {created.Url}", innerException: exception)
        {
            Url = created.Url,
        };
    }

    private async ValueTask AddWithBoardTokenAsync(
        NewIssue issue,
        CreatedIssue created,
        CancellationToken cancellationToken
    )
    {
        try
        {
            // A missing node id is refused by the writer like any other invalid one
            await this._boardFallbackWriter.AddAsNotStartedAsync(
                repository: issue.Repository,
                contentNodeId: created.NodeId ?? string.Empty,
                url: created.Url,
                cancellationToken: cancellationToken
            );
        }
        catch (BoardWriteException exception)
        {
            // The board writer's message is fixed text, so it is safe to pass on
            throw new IssueCreateBoardWriteException(
                message: $"{exception.Message}; the issue was created but is not on the Workflow board: {created.Url}",
                innerException: exception
            )
            {
                Url = created.Url,
            };
        }
    }

    private static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Repository}: {Title}")]
    private readonly record struct NewIssue(
        string Repository,
        string Owner,
        string Name,
        string Title,
        string Body,
        string? Priority,
        IReadOnlyList<string> Labels,
        IReadOnlyList<string> Assignees,
        bool AssignSelf
    );

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Url}")]
    private readonly record struct CreatedIssue(
        Uri Url,
        int Number,
        string? NodeId,
        IReadOnlyList<string> Assignees,
        IReadOnlyList<string> Labels
    );
}
