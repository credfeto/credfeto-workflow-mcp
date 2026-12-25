using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Id is always the run's id; ResolvedFrom says whether the id asked for was that run's or the id of one of its jobs
[DebuggerDisplay("{Repository} {Id}: {Status} {Conclusion}")]
public sealed record RunViewResponse(
    string Repository,
    long Id,
    string Status,
    string Conclusion,
    string HeadSha,
    string HeadBranch,
    string Workflow,
    string Event,
    int Attempt,
    string CreatedAt,
    IReadOnlyList<RunJobEntry> Jobs,
    RunIdKind ResolvedFrom
);
