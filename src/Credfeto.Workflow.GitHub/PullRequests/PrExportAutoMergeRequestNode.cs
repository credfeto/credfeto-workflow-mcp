using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

// Every member is nullable so an incomplete node is reported by the service's own checks rather than failing the read;
// EnabledBy is also null when the account that enabled auto-merge was deleted
[DebuggerDisplay("{MergeMethod} by {EnabledBy} at {EnabledAt}")]
internal sealed record PrExportAutoMergeRequestNode(
    [property: JsonPropertyName("enabledAt")] string? EnabledAt,
    [property: JsonPropertyName("mergeMethod")] string? MergeMethod,
    [property: JsonPropertyName("enabledBy")] AuthorNode? EnabledBy
);
