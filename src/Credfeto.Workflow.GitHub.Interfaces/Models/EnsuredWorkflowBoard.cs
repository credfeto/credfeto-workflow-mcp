using System.Diagnostics;

namespace Credfeto.Workflow.GitHub.Interfaces.Models;

[DebuggerDisplay("{Project.Owner} {Project.Number} Created: {Created}")]
public sealed record EnsuredWorkflowBoard(WorkflowProject Project, bool Created);
