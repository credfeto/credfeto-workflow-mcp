using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("Outcome={Outcome}, PlanAt={PlanAt}, ApprovedAt={ApprovedAt}")]
public sealed record IssuePlanApproval(
    PlanApprovalOutcome Outcome,
    string? PlanAt,
    PlanAuthor? ApprovedBy,
    string? ApprovedAt
);
