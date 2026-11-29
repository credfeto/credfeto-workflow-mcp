using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Updated is false when the branch already matched the upstream, so nothing was changed
[DebuggerDisplay("{Fork} {Branch}: Updated={Updated}")]
public sealed record RepoSyncResult(string Fork, string Upstream, string Branch, bool Updated, string Message);
