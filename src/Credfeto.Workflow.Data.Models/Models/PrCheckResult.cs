using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// CompletedAt and RunId are only set once the check has finished. Reported is false, and Kind null, when nothing has
// reported the check on the commit, so a check that has not started can be told from one still running. RunId is the
// check run's own id; WorkflowRunId and JobId are only set for a finished GitHub Actions check run of this repository,
// so a commit status or another app's check never gives an id the run tools would read as a workflow run. AppId and
// Status are the reported check run's app and GitHub status (queued, in_progress, completed and so on), kept while it is
// still running; both are null for a commit status and for a check nothing reported
[DebuggerDisplay("{Name}: {Verdict}")]
public sealed record PrCheckResult(
    string Name,
    PrChecksVerdict Verdict,
    string? CompletedAt,
    long? RunId,
    bool Required,
    bool Reported,
    PrCheckKind? Kind,
    long? WorkflowRunId = null,
    long? JobId = null,
    long? AppId = null,
    string? Status = null
);
