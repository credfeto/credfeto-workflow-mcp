using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

// AutoMergeRequest is null when auto-merge is off
[DebuggerDisplay("AutoMergeRequest={AutoMergeRequest}")]
internal sealed record PrExportAutoMergePullRequest(
    [property: JsonPropertyName("autoMergeRequest")] PrExportAutoMergeRequestNode? AutoMergeRequest
);
