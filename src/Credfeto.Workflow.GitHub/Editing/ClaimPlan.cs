using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.Editing;

// Claimant is the signed-in account when it asked to be assigned and is not yet; CanClaim says it may claim with a label
// should GitHub not assign it, and ClaimInstead that GitHub already said it cannot be assigned, so no assignee is sent
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Claimant}: CanClaim={CanClaim}, ClaimInstead={ClaimInstead}")]
internal readonly record struct ClaimPlan(string Claimant, bool CanClaim, bool ClaimInstead);
