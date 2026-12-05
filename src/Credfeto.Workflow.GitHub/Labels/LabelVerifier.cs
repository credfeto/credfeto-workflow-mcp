using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Labels;

// GitHub answers a write whose labels the caller may not set as a success and silently leaves those labels out, so
// only the labels in the answer show whether they took. Labels are not case-sensitive on GitHub
internal static class LabelVerifier
{
    // Answers with a note naming what is still wrong, or null once the issue has every label asked for and no other
    // priority. The board token is only tried when the caller's write left something out
    public static async ValueTask<string?> EnsureAppliedAsync(
        ILabelFallbackWriter fallbackWriter,
        RequestedLabels target,
        IReadOnlyList<string> applied,
        CancellationToken cancellationToken
    )
    {
        if (IsApplied(target: target, applied: applied))
        {
            return null;
        }

        IReadOnlyList<string> current = await SetWithBoardTokenAsync(
            fallbackWriter: fallbackWriter,
            target: target,
            applied: applied,
            cancellationToken: cancellationToken
        );

        return IsApplied(target: target, applied: current) ? null : Note(target: target, applied: current);
    }

    private static async ValueTask<IReadOnlyList<string>> SetWithBoardTokenAsync(
        ILabelFallbackWriter fallbackWriter,
        RequestedLabels target,
        IReadOnlyList<string> applied,
        CancellationToken cancellationToken
    )
    {
        if (!fallbackWriter.IsConfigured)
        {
            return applied;
        }

        try
        {
            return await fallbackWriter.SetLabelsAsync(
                repository: target.Repository,
                issue: target.Number,
                labels: Merged(target: target, applied: applied),
                cancellationToken: cancellationToken
            );
        }
        catch (LabelWriteException)
        {
            // The issue itself was written, so the labels the caller's write left are what it has
            return applied;
        }
    }

    public static bool IsApplied(RequestedLabels target, IReadOnlyList<string> applied)
    {
        return Missing(requested: target.Labels, applied: applied).Count == 0
            && OtherPriorities(priority: target.Priority, applied: applied).Count == 0;
    }

    // Sent as the whole label set, so a label already on the issue that was not asked for is kept unless it is another
    // priority, which must go for the issue to keep exactly one
    public static IReadOnlyList<string> Merged(RequestedLabels target, IReadOnlyList<string> applied)
    {
        return
        [
            .. target.Labels,
            .. applied.Where(label =>
                !StandardLabels.IsPriority(label) && !Contains(labels: target.Labels, label: label)
            ),
        ];
    }

    public static IReadOnlyList<string> Missing(IReadOnlyList<string> requested, IReadOnlyList<string> applied)
    {
        return [.. requested.Where(label => !Contains(labels: applied, label: label))];
    }

    public static IReadOnlyList<string> OtherPriorities(string priority, IReadOnlyList<string> applied)
    {
        return
        [
            .. applied.Where(label =>
                StandardLabels.IsPriority(label) && !StringComparer.OrdinalIgnoreCase.Equals(x: label, y: priority)
            ),
        ];
    }

    public static string Note(RequestedLabels target, IReadOnlyList<string> applied)
    {
        IReadOnlyList<string> missing = Missing(requested: target.Labels, applied: applied);
        IReadOnlyList<string> otherPriorities = OtherPriorities(priority: target.Priority, applied: applied);

        // Sorted by what the caller most needs to fix: a label left out, then a priority that should not be there
        List<string> parts = [];

        if (missing.Count > 0)
        {
            string noun = missing.Count == 1 ? "label" : "labels";
            string verb = missing.Count == 1 ? "was" : "were";
            parts.Add($"the {noun} {Quoted(missing)} {verb} not applied to {target.Url}");
        }

        if (otherPriorities.Count > 0)
        {
            string noun = otherPriorities.Count == 1 ? "priority" : "priorities";
            parts.Add($"{target.Url} also has the {noun} {Quoted(otherPriorities)}");
        }

        return string.Join(separator: "; ", values: parts);
    }

    private static bool Contains(IReadOnlyList<string> labels, string label)
    {
        return labels.Contains(value: label, comparer: StringComparer.OrdinalIgnoreCase);
    }

    private static string Quoted(IReadOnlyList<string> labels)
    {
        return string.Join(separator: ", ", values: labels.Select(static label => "'" + label + "'"));
    }
}
