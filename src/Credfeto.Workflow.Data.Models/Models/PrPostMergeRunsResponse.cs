using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Runs is every Actions run on the merge commit and base branch, newest first. Passed, Failed and Pending count
// workflows, each judged by its newest run, so a superseded run is listed but never counted
[DebuggerDisplay("{Repo}#{Pr} {MergeSha}: {Verdict}")]
public sealed record PrPostMergeRunsResponse(
    string Repo,
    int Pr,
    string MergeSha,
    string Branch,
    PrPostMergeRunsVerdict Verdict,
    int Passed,
    int Failed,
    int Pending,
    IReadOnlyList<PrPostMergeRunEntry> Runs
);
