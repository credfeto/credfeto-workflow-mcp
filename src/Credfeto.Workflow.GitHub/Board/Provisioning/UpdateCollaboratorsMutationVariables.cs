using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Project}: {Collaborators.Count} collaborators")]
internal sealed record UpdateCollaboratorsMutationVariables(
    [property: JsonPropertyName("p")] string Project,
    [property: JsonPropertyName("c")] IReadOnlyList<CollaboratorInput> Collaborators
);
