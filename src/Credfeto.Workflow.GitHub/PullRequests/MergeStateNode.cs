using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("{MergeStateStatus} at {HeadRefOid}, queue {IsMergeQueueEnabled}")]
internal sealed record MergeStateNode(
    [property: JsonPropertyName("headRefOid")] string? HeadRefOid,
    [property: JsonPropertyName("mergeStateStatus")] string? MergeStateStatus,
    [property: JsonPropertyName("isMergeQueueEnabled")] bool? IsMergeQueueEnabled,
    [property: JsonPropertyName("isInMergeQueue")] bool? IsInMergeQueue,
    [property: JsonPropertyName("repository")] MergeStateRepositoryNode? Repository
);
