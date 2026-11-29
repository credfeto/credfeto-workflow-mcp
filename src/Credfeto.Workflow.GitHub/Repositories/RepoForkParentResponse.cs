using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

[DebuggerDisplay("{FullName}")]
internal sealed record RepoForkParentResponse([property: JsonPropertyName("full_name")] string? FullName);
