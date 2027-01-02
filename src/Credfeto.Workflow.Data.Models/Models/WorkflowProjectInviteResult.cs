using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Repository}: project {ProjectNumber} {Login} as {Role}")]
public sealed record WorkflowProjectInviteResult(string Repository, int ProjectNumber, string Login, string Role);
