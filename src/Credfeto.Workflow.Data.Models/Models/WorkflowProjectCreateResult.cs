using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository}: {Owner} project {Number}, created={Created}")]
public sealed record WorkflowProjectCreateResult(
    string Repository,
    string Owner,
    int Number,
    string NodeId,
    bool Created
);
