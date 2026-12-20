using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Platform is os/architecture, with /variant when the index gives one
[DebuggerDisplay("{Platform}: {Digest}")]
public sealed record ImagePlatformDigest(string Platform, string Digest);
