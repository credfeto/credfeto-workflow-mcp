using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IRepoSyncService
{
    // Only ever fast-forwards: a branch that cannot be fast-forwarded is refused before anything is written
    ValueTask<RepoSyncResult> SyncAsync(string repository, string? branch, CancellationToken cancellationToken);
}
