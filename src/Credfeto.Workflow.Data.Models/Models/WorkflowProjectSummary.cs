using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Owner} #{Number} {Title} ({Id}) closed={Closed}: {Cards.Count}")]
public sealed record WorkflowProjectSummary(
    string Id,
    int Number,
    string Title,
    bool Closed,
    string Owner,
    IReadOnlyList<WorkflowProjectCard> Cards
);
