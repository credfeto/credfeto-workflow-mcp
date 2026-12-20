using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Credfeto.Workflow.GitHub.Images;

// Every member is nullable because the registry's answer is checked rather than trusted. Manifests is only present
// on an index or manifest list
[DebuggerDisplay("{MediaType}: {SchemaVersion}")]
internal sealed record RegistryManifestResponse(
    [property: JsonPropertyName("schemaVersion")] int? SchemaVersion,
    [property: JsonPropertyName("mediaType")] string? MediaType,
    [property: JsonPropertyName("manifests")] IReadOnlyList<RegistryManifestEntryResponse?>? Manifests
);
