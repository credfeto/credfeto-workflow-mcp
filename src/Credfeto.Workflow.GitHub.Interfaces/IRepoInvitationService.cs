using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IRepoInvitationService
{
    ValueTask<RepoInvitationListResponse> ListAsync(string owner, CancellationToken cancellationToken);

    ValueTask<RepoInvitationAcceptResult> AcceptAsync(string owner, string id, CancellationToken cancellationToken);
}
