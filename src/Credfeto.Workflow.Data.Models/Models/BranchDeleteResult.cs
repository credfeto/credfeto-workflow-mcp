using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Ref is the fully qualified ref that was deleted, such as refs/heads/feature
[DebuggerDisplay("{Repo} {Ref}")]
public sealed record BranchDeleteResult(string Repo, string Branch, string Ref);
