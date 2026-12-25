using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Number}: {Outcome}")]
public sealed record DependabotAlertDismissEntry(int Number, DependabotAlertDismissOutcome Outcome, string? Message);
