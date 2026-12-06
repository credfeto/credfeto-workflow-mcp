using System;
using System.Diagnostics;

namespace Credfeto.Workflow.Data.Models.Models;

// Permission is the access the invitation grants (read, triage, write, maintain or admin, or a custom role name)
[DebuggerDisplay("{Id}: {Repository} from {Inviter}, Expired={Expired}")]
public sealed record RepoInvitation(
    string Id,
    string Repository,
    string Inviter,
    string Permission,
    DateTimeOffset CreatedAt,
    bool Expired
);
