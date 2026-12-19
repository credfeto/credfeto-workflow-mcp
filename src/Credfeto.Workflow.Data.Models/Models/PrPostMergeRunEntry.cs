using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Status is "superseded" for a run that a newer run of the same workflow replaced; Conclusion is "-" until it finishes
[DebuggerDisplay("{Id}: {Workflow} {Status} {Conclusion}")]
public sealed record PrPostMergeRunEntry(long Id, string Workflow, string Status, string Conclusion, string Event);
