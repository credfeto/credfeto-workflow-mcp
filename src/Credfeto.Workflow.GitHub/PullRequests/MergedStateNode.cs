using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.PullRequests;

[DebuggerDisplay("Merged={Merged}")]
internal sealed record MergedStateNode([property: JsonPropertyName("merged")] bool? Merged);
