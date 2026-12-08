using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Assignees;

[DebuggerDisplay("Assignees={Assignees.Count}")]
internal sealed record AssigneesAddRequest([property: JsonPropertyName("assignees")] IReadOnlyList<string> Assignees);
