using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

[DebuggerDisplay("{MergeType}")]
internal sealed record RepoSyncResponse([property: JsonPropertyName("merge_type")] string? MergeType);
