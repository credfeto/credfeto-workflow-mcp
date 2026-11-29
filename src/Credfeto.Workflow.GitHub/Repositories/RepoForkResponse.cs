using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

// Every member is nullable because GitHub's answer is checked rather than trusted
[DebuggerDisplay("{FullName}: Fork={Fork}")]
internal sealed record RepoForkResponse(
    [property: JsonPropertyName("full_name")] string? FullName,
    [property: JsonPropertyName("clone_url")] string? CloneUrl,
    [property: JsonPropertyName("fork")] bool? Fork,
    [property: JsonPropertyName("parent")] RepoForkParentResponse? Parent
);
