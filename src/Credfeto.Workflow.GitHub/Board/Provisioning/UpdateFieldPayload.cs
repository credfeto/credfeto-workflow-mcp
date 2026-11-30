using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("Field={ProjectV2Field}")]
internal sealed record UpdateFieldPayload(
    [property: JsonPropertyName("projectV2Field")] SetupFieldNode? ProjectV2Field
);
