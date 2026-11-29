using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Repositories;

// Sent empty, so GitHub forks into the caller's own account under the repository's name
[DebuggerDisplay("Fork requested")]
internal sealed record RepoForkRequest;
