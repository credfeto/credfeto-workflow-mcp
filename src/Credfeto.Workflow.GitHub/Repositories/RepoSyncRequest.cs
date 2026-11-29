using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Repositories;

[DebuggerDisplay("{Branch}")]
internal sealed record RepoSyncRequest([property: JsonPropertyName("branch")] string Branch);
