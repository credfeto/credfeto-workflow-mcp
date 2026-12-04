using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.Editing;

// Labels are the ones GitHub answered with, so a caller can see whether the labels it sent were kept
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Outcome}: {Reason}")]
internal readonly record struct EditWrite(EditWriteOutcome Outcome, string Reason, IReadOnlyList<string> Labels);
