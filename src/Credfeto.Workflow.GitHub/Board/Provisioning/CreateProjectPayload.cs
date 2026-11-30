using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Project={ProjectV2}")]
internal sealed record CreateProjectPayload([property: JsonPropertyName("projectV2")] ProjectNode? ProjectV2);
