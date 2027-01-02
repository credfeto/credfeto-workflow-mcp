using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository}: enabled={Enabled}, changed={Changed}")]
public sealed record RepoProjectsEnableResult(string Repository, bool Enabled, bool Changed);
