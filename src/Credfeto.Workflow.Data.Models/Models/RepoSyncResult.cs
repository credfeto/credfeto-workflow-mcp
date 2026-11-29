using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Branch is given once the branch to sync is known; Rule only when the outcome is Refused
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record RepoSyncResult(RepoSyncOutcome Outcome, string Message, string? Branch, string? Rule);
