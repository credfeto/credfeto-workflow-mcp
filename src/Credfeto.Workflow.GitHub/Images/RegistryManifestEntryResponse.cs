using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Images;

[DebuggerDisplay("{Digest}: {MediaType}")]
internal sealed record RegistryManifestEntryResponse(
    [property: JsonPropertyName("mediaType")] string? MediaType,
    [property: JsonPropertyName("digest")] string? Digest,
    [property: JsonPropertyName("platform")] RegistryPlatformResponse? Platform
);
