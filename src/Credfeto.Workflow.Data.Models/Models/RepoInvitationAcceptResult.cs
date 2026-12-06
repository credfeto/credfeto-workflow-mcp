using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Repository is given once the invitation is found; Rule only when the outcome is Refused
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record RepoInvitationAcceptResult(
    RepoInvitationAcceptOutcome Outcome,
    string Message,
    string? Repository,
    string? Rule
);
