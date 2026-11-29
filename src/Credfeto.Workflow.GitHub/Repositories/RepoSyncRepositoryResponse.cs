using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

// Every member is nullable because GitHub's answer is checked rather than trusted
[DebuggerDisplay("{DefaultBranch}: Fork={Fork}")]
internal sealed record RepoSyncRepositoryResponse(
    [property: JsonPropertyName("default_branch")] string? DefaultBranch,
    [property: JsonPropertyName("fork")] bool? Fork,
    [property: JsonPropertyName("parent")] RepoForkParentResponse? Parent
);
