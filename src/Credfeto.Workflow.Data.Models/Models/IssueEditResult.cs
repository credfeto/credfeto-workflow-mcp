using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Url is only given when the item was written or already was as asked, and Rule and LineNumber only when the
// outcome is Refused. Claimed means the signed-in account could not be assigned and its claimed-by label was added
// instead; Unclaimed that its own claimed-by label was removed.
// NewPriority is only given when the outcome is Edited and the priority was changed, and OldPriority then names the
// priorities it replaced, comma-separated, or is absent when there were none. Note is only given when the issue was
// written but its labels are not what was asked for, and names the labels left out and any other priority it has
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record IssueEditResult(
    IssueEditOutcome Outcome,
    string Message,
    Uri? Url,
    string? Rule,
    int? LineNumber,
    string? OldPriority,
    string? NewPriority,
    string? Note
);
