using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Reference is the normalised registry/repository:tag that was read; Digest and MediaType are those of the manifest
// or index the tag points at. Platforms lists an index's per-platform manifests in the registry's order, only those
// matching the platform when one was asked for, and is empty for a single manifest
[DebuggerDisplay("{Reference}: {Digest} {Platforms.Count}")]
public sealed record ImageDigestResult(
    string Reference,
    string Digest,
    string MediaType,
    IReadOnlyList<ImagePlatformDigest> Platforms
);
