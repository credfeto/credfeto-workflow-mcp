using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository}: {Owner} project {Number}")]
public sealed record WorkflowProjectLinkResult(string Repository, string Owner, int Number, string NodeId);
