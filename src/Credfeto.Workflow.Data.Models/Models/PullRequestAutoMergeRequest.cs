using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// EnabledBy is empty when the account that enabled auto-merge has since been deleted
[DebuggerDisplay("{MergeMethod} by {EnabledBy} at {EnabledAt}")]
public sealed record PullRequestAutoMergeRequest(string EnabledAt, string MergeMethod, string EnabledBy);
