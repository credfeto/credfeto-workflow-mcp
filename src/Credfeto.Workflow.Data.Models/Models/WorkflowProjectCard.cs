using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// A draft issue has no repository or number, a card the caller cannot read has neither, and Status is only given
// when the card has one
[DebuggerDisplay("{ItemId} {Kind} {Repository}#{Number}: {Status}")]
public sealed record WorkflowProjectCard(
    string ItemId,
    WorkflowProjectCardKind Kind,
    string? Repository,
    int? Number,
    string? Status
);
