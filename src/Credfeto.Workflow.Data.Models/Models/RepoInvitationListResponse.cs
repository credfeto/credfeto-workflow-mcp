using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

[DebuggerDisplay("{Owner}: {Invitations.Count}")]
public sealed record RepoInvitationListResponse(string Owner, IReadOnlyList<RepoInvitation> Invitations);
