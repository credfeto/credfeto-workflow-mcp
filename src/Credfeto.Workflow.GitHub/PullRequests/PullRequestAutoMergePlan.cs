using System.Diagnostics;
using System.Runtime.InteropServices;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.PullRequests;

// The reason says why auto-merge is not turned on, and is null when it is
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Kind}: {Reason}")]
internal readonly record struct PullRequestAutoMergePlan(PrHandOffAutoMerge Kind, string? Reason);
