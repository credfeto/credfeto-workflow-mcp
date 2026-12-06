using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

// The author is the GitHub account the commit's author was matched to, and null when GitHub matched none
[DebuggerDisplay("{Sha}")]
internal sealed record PullRequestCommitResponse(
    [property: JsonPropertyName("sha")] string? Sha,
    [property: JsonPropertyName("author")] PullRequestListUserResponse? Author
);
