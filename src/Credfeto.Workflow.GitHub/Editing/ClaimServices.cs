using System.Diagnostics;
using System.Runtime.InteropServices;
using Credfeto.Workflow.GitHub.Interfaces;

namespace Credfeto.Workflow.GitHub.Editing;

// What an edit needs to claim an item with a label when GitHub will not let the caller be assigned
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("IsConfigured: {Writer.IsConfigured}")]
internal readonly record struct ClaimServices(IClaimLabelWriter Writer, IRepositoryVisibilityLookup Visibility);
