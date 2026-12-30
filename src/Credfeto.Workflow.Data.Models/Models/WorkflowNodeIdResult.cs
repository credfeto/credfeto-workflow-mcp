using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository} {Kind} {Number}: {NodeId}")]
public sealed record WorkflowNodeIdResult(string Repository, WorkflowNodeKind Kind, int Number, string NodeId);
