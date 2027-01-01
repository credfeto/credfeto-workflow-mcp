using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Export;

[DebuggerDisplay("{Owner}/{Repo}#{Number}")]
internal sealed record ExportQueryVariables(
    [property: JsonPropertyName("owner")] string Owner,
    [property: JsonPropertyName("repo")] string Repo,
    [property: JsonPropertyName("number")] int Number
);
