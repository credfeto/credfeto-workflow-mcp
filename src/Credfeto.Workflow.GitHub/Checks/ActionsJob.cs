using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Checks;

[DebuggerDisplay("{WorkflowRunId}/{JobId}")]
internal sealed record ActionsJob(long WorkflowRunId, long JobId);
