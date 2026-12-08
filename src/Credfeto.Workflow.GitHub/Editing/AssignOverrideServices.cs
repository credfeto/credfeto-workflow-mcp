using System.Diagnostics;
using System.Runtime.InteropServices;
using Credfeto.Workflow.GitHub.Interfaces;

namespace Credfeto.Workflow.GitHub.Editing;

// What an edit needs to assign an allowlisted caller with the board token when GitHub refused or dropped its own
// assignment
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Writer}")]
internal readonly record struct AssignOverrideServices(
    IAssigneeFallbackWriter Writer,
    IRepositoryVisibilityLookup Visibility
);
