using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Attempt is only given when the outcome is Success, and is the attempt the rerun starts; Rule only when it is Refused.
// ResolvedFrom says whether the id asked for was Run's own or the id of one of its jobs, and is null when it was neither
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record RunRerunResult(
    RunRerunOutcome Outcome,
    string Message,
    long Run,
    int? Attempt,
    string? Rule,
    RunIdKind? ResolvedFrom
);
