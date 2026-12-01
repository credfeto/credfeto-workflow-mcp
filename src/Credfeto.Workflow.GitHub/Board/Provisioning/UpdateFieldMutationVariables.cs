using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Field}: {Options.Count} options")]
internal sealed record UpdateFieldMutationVariables(
    [property: JsonPropertyName("f")] string Field,
    [property: JsonPropertyName("o")] IReadOnlyList<StatusOptionInput> Options
);
