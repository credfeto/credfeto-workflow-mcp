using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Exactly one of the values is expected; the writer refuses anything else before any GitHub call
[DebuggerDisplay("Text={Text}, Number={Number}, Option={Option}")]
public sealed record WorkflowFieldValue(string? Text, double? Number, string? Option);
