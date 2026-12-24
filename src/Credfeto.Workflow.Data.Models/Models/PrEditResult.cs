using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Url is only given when the outcome is Edited or Unchanged, and Rule and LineNumber only when it is Refused.
// NewPriority is only given when the outcome is Edited and the priority was changed, and OldPriority then names the
// priorities it replaced, comma-separated, or is absent when there were none. The labels the repository lacked and had
// created for the edit are named at the end of Message
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record PrEditResult(
    PrEditOutcome Outcome,
    string Message,
    Uri? Url,
    string? Rule,
    int? LineNumber,
    string? OldPriority,
    string? NewPriority
);
