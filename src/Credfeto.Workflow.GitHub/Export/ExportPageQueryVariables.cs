using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Export;

[DebuggerDisplay("{Owner}/{Repo}#{Number} after {After}")]
internal sealed record ExportPageQueryVariables(
    [property: JsonPropertyName("owner")] string Owner,
    [property: JsonPropertyName("repo")] string Repo,
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("after")] string After
);
