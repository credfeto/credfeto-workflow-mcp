using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("Payload={EnqueuePullRequest}")]
internal sealed record EnqueueMutationData(
    [property: JsonPropertyName("enqueuePullRequest")] EnqueuePayload? EnqueuePullRequest
);
