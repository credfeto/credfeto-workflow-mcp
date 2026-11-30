using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Repository={Repository}")]
internal sealed record RepositoryIdsQueryData([property: JsonPropertyName("repository")] RepositoryIdsNode? Repository);
