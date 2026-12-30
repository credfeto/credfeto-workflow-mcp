using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("MergeQueueEntry={MergeQueueEntry}")]
internal sealed record EnqueuePayload(
    [property: JsonPropertyName("mergeQueueEntry")] MergeQueueEntryNode? MergeQueueEntry
);
