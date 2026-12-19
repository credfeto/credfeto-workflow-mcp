using System.Diagnostics;
using System.Text.Json.Serialization;
using Credfeto.Workflow.GitHub.Checks;

namespace Credfeto.Workflow.GitHub.PullRequests;

// Every member is nullable so an incomplete response is reported by the service's own checks rather than failing the read
[DebuggerDisplay("Merged={Merged} {MergeCommitSha}")]
internal sealed record PullRequestMergeResponse(
    [property: JsonPropertyName("merged")] bool? Merged,
    [property: JsonPropertyName("merge_commit_sha")] string? MergeCommitSha,
    [property: JsonPropertyName("base")] PullRequestRef? Base
);
