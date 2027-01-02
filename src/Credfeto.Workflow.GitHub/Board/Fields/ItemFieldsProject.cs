using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Fields;

[DebuggerDisplay("Fields={Fields}")]
internal sealed record ItemFieldsProject([property: JsonPropertyName("fields")] ItemFieldsConnection? Fields);
