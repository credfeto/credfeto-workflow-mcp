using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// HeadSha and AutoMerge are given when the outcome is Finalised, with AutoMergeReason when auto-merge is not on;
// StepsDone when it is NotFinalised or MayHaveBeenFinalised; and Rule only when it is Refused
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record PrFinaliseDependencyResult(
    PrFinaliseDependencyOutcome Outcome,
    string Message,
    string? HeadSha,
    PrHandOffAutoMerge? AutoMerge,
    string? AutoMergeReason,
    IReadOnlyList<string>? StepsDone,
    string? Rule
);
