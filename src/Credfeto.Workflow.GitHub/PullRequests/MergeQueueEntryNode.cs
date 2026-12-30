using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("{Id}")]
internal sealed record MergeQueueEntryNode([property: JsonPropertyName("id")] string? Id);
