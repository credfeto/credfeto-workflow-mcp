using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Labels;

namespace Credfeto.Workflow.GitHub.Editing;

// An edit's priority replaces every priority label on the item, so the item ends with exactly one
internal static class PriorityEdit
{
    private const string PRIORITY_SUBJECT = "priority";

    private const string SECURITY = "Security";

    private const string SECURITY_NEVER_REPLACED_RULE = "Security is never replaced";

    public static string? ValidPriority(string? priority)
    {
        if (priority is null)
        {
            return null;
        }

        return StandardLabels.FindPriority(priority)
            ?? throw ItemEdit.Usage(
                parameterName: nameof(priority),
                message: $"unknown priority (expected {StandardLabels.PriorityList})"
            );
    }

    // A Security issue must stay visible as one, so any other priority on it is refused
    public static EditRefusal? CheckPriority(EditRequest request, EditState state)
    {
        return request.Priority is { } priority && !IsSecurity(priority) && state.Labels.Any(IsSecurity)
            ? new EditRefusal(Subject: PRIORITY_SUBJECT, Rule: SECURITY_NEVER_REPLACED_RULE, LineNumber: null)
            : null;
    }

    public static PriorityChange Plan(EditRequest request, EditState state)
    {
        if (request.Priority is not { } priority)
        {
            return PriorityChange.None;
        }

        string[] current = [.. state.Labels.Where(StandardLabels.IsPriority)];

        if (current is [{ } only] && StringComparer.OrdinalIgnoreCase.Equals(x: only, y: priority))
        {
            return PriorityChange.None;
        }

        return new(
            Labels: [.. state.Labels.Where(static label => !StandardLabels.IsPriority(label)), priority],
            OldPriority: current.Length == 0 ? null : string.Join(separator: ", ", value: current),
            NewPriority: priority,
            LabelIsOnItem: current.Contains(value: priority, comparer: StringComparer.OrdinalIgnoreCase)
        );
    }

    // GitHub creates a label it does not know with no colour, so a missing priority label is created first with its
    // standard one, along with any other label the repository's labels file defines and the repository lacks
    public static async ValueTask<PriorityLabel> EnsureLabelExistsAsync(
        IRepositoryLabelEnsurer labelEnsurer,
        EditRequest request,
        PriorityChange change,
        CancellationToken cancellationToken
    )
    {
        if (change.LabelIsOnItem || change.NewPriority is not { } label)
        {
            return PriorityLabel.Present;
        }

        try
        {
            IReadOnlyList<string> created = await labelEnsurer.EnsureAsync(
                repository: request.Repository,
                neededLabels: [label],
                cancellationToken: cancellationToken
            );

            return new(Failure: null, CreatedNote: LabelCreation.CreatedNote(created));
        }
        catch (RepositoryLabelsException exception)
        {
            // The ensurer's message is fixed text naming only the repository and the priority, one of the fixed names
            return new(Failure: exception.Message, CreatedNote: null);
        }
    }

    private static bool IsSecurity(string label)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: label, y: SECURITY);
    }
}
