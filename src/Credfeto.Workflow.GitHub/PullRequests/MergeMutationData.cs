using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("Payload={MergePullRequest}")]
internal sealed record MergeMutationData(
    [property: JsonPropertyName("mergePullRequest")] MergePayload? MergePullRequest
);
