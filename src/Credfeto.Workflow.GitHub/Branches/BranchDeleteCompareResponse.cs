using System.Diagnostics;
using System.Text.Json.Serialization;
using Credfeto.Workflow.GitHub.PullRequests;

namespace Credfeto.Workflow.GitHub.Branches;

// Every page repeats the total, which is how a commit list cut short by GitHub is told from a complete one
[DebuggerDisplay("TotalCommits={TotalCommits}")]
internal sealed record BranchDeleteCompareResponse(
    [property: JsonPropertyName("total_commits")] int? TotalCommits,
    [property: JsonPropertyName("commits")] PullRequestCommitResponse?[]? Commits
);
