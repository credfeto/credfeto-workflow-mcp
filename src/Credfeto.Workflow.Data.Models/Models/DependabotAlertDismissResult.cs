using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository}: {Alerts.Count}")]
public sealed record DependabotAlertDismissResult(string Repository, IReadOnlyList<DependabotAlertDismissEntry> Alerts);
