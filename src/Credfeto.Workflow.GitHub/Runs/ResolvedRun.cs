using System.Diagnostics;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Runs;

// Job is the id the caller gave when it was a job's id rather than a run's, and is null otherwise
[DebuggerDisplay("{Run.Id} from {From}")]
internal sealed record ResolvedRun(WorkflowRunResponse Run, long? Job)
{
    public RunIdKind From => this.Job is null ? RunIdKind.Run : RunIdKind.Job;
}
