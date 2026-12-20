using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Images;

[DebuggerDisplay("{Os}/{Architecture}/{Variant}")]
internal sealed record RegistryPlatformResponse(
    [property: JsonPropertyName("os")] string? Os,
    [property: JsonPropertyName("architecture")] string? Architecture,
    [property: JsonPropertyName("variant")] string? Variant
);
