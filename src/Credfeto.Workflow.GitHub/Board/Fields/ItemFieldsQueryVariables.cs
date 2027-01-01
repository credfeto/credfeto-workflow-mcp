using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Fields;

[DebuggerDisplay("{Project}")]
internal sealed record ItemFieldsQueryVariables([property: JsonPropertyName("p")] string Project);
