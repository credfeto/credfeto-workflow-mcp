using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Credfeto.Workflow.GitHub.Editing;

[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("{Repository}#{Number}")]
internal readonly record struct EditRequest(
    string Repository,
    int Number,
    string? Title,
    string? Body,
    string? Priority,
    bool AssignSelf,
    bool Unclaim
)
{
    public string NumberText => this.Number.ToString(CultureInfo.InvariantCulture);

    public string Reference => $"{this.Repository}#{this.NumberText}";

    // Whether the signed-in account has to be read, to assign it or to remove its own claim label
    public bool NeedsLogin => this.AssignSelf || this.Unclaim;
}
