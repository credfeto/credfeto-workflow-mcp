using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

[DebuggerDisplay("{Status}")]
internal sealed record RepoSyncCompareResponse([property: JsonPropertyName("status")] string? Status);
