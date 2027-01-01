using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Board;

[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Repository} {WorkItem}")]
internal readonly record struct BoardTarget(string Repository, BoardWorkItem WorkItem)
{
    // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
    public string Owner =>
        this.Repository[..this.Repository.IndexOf(value: '/', comparisonType: StringComparison.Ordinal)];

    public string Name =>
        this.Repository[(this.Repository.IndexOf(value: '/', comparisonType: StringComparison.Ordinal) + 1)..];

    public Uri Url =>
        new(
            uriString: string.Create(
                provider: CultureInfo.InvariantCulture,
                $"https://github.com/{this.Repository}/{(this.WorkItem.Kind == WorkItemKind.PULL_REQUEST ? "pull" : "issues")}/{this.WorkItem.Number}"
            ),
            uriKind: UriKind.Absolute
        );
}
