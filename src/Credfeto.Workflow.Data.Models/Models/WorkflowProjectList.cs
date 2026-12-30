using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository}: {Projects.Count}")]
public sealed record WorkflowProjectList(string Repository, IReadOnlyList<WorkflowProjectSummary> Projects);
