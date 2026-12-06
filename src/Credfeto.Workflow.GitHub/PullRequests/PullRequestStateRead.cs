using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.PullRequests;

// State is null when the pull request was not found (NotFound) or could not be read
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("NotFound: {NotFound}")]
internal readonly record struct PullRequestStateRead(PullRequestReadyState? State, bool NotFound);
