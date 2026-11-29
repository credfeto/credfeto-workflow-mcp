using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Fork and CloneUrl are only given when the outcome is Created or Existing; Rule only when it is Refused
[DebuggerDisplay("{Outcome}: {Message}")]
public sealed record RepoForkResult(RepoForkOutcome Outcome, string Message, string? Fork, Uri? CloneUrl, string? Rule);
