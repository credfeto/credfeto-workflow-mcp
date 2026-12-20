using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Images;

// A manifest or index as the registry sent it, with the digest taken over its bytes and its checked media type
[DebuggerDisplay("{Digest}: {MediaType}")]
internal sealed record RegistryManifest(string Digest, string MediaType, RegistryManifestResponse Body);
