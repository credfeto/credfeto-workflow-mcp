using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IWorkflowProjectAdministration
{
    ValueTask<WorkflowProjectCreateResult> CreateAsync(string repository, CancellationToken cancellationToken);

    ValueTask<WorkflowProjectLinkResult> LinkAsync(string repository, int project, CancellationToken cancellationToken);

    ValueTask<WorkflowProjectInviteResult> InviteCollaboratorAsync(
        string repository,
        string login,
        string role,
        CancellationToken cancellationToken
    );

    ValueTask<RepoProjectsEnableResult> EnableProjectsAsync(string repository, CancellationToken cancellationToken);
}
