using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository}: enabled={Enabled}")]
public sealed record RepoProjectsStatusResult(string Repository, bool Enabled);
