using System.Diagnostics;
using System.Runtime.InteropServices;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Board;

[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Project.Number}: {Option.OptionId}")]
internal readonly record struct CallerBoard(WorkflowProject Project, ResolvedStatusOption Option);
