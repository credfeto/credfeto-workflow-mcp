using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

// The repository is null when the head repository has been deleted
[DebuggerDisplay("{Ref} at {Sha}")]
internal sealed record PullRequestHandOffRef(
    [property: JsonPropertyName("ref")] string? Ref,
    [property: JsonPropertyName("sha")] string? Sha,
    [property: JsonPropertyName("repo")] PullRequestListRepositoryResponse? Repo
);
