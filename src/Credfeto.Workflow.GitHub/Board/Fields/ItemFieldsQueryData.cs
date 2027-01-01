using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Fields;

[DebuggerDisplay("Node={Node}")]
internal sealed record ItemFieldsQueryData([property: JsonPropertyName("node")] ItemFieldsProject? Node);
