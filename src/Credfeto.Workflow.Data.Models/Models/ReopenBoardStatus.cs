using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// What reopening did to the item's Workflow board card. Outcome is moved (Complete to Not Started), unchanged,
// not-on-board or failed; Status is the card's status afterwards when it is known, and Warning is given only when failed
[DebuggerDisplay("{Outcome}: {Status}")]
public sealed record ReopenBoardStatus(string Outcome, string? Status, string? Warning);
