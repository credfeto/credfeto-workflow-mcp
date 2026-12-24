using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Url is only given when the outcome is Edited or Unchanged, and Rule and LineNumber only when it is Refused.
// NewPriority is only given when the outcome is Edited and the priority was changed, and OldPriority then names the
// priorities it replaced, comma-separated, or is absent when there were none. Note names the labels the repository
// lacked and had created for the edit, and, when the issue was written but its labels are not what was asked for, the
// labels left out and any other priority it has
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
