using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Administration;

[DebuggerDisplay("Project={ProjectV2}")]
internal sealed record LinkTargetOwner([property: JsonPropertyName("projectV2")] ProjectNode? ProjectV2);
