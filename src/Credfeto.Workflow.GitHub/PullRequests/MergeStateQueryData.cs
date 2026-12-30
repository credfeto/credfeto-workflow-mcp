using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("Node={Node}")]
internal sealed record MergeStateQueryData([property: JsonPropertyName("node")] MergeStateNode? Node);
