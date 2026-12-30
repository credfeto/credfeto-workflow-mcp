using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("AutoMergeAllowed={AutoMergeAllowed}")]
internal sealed record MergeStateRepositoryNode(
    [property: JsonPropertyName("autoMergeAllowed")] bool? AutoMergeAllowed
);
