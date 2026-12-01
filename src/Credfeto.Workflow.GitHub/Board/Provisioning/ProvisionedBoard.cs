using System.Collections.Generic;
using System.Diagnostics;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Board.Provisioning;

[DebuggerDisplay("{Project.Owner} {Project.Number} Created: {Created}")]
internal sealed record ProvisionedBoard(WorkflowProject Project, bool Created, IReadOnlyList<string> UnknownWriters);
