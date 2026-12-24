using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.Editing;

// Failure says why the priority label could not be made to exist; CreatedNote names the labels created on the way
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("Failure: {Failure}, Created: {CreatedNote}")]
internal readonly record struct PriorityLabel(string? Failure, string? CreatedNote)
{
    public static PriorityLabel Present { get; } = new(Failure: null, CreatedNote: null);
}
