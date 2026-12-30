using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// HeadSha and MergeQueue are given when the outcome is Merged, Queued or AutoMergeOn; Rule only when it is Refused
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record PrAutoMergeResult(
    PrAutoMergeOutcome Outcome,
    string Message,
    string? HeadSha,
    bool? MergeQueue,
    string? Rule
);
