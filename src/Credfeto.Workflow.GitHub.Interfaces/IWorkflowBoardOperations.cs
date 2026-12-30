using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IWorkflowBoardOperations
{
    ValueTask<WorkflowProjectList> ListProjectsAsync(string repository, CancellationToken cancellationToken);

    ValueTask<WorkflowNodeIdResult> NodeIdAsync(
        string repository,
        int? issue,
        int? pr,
        int? project,
        CancellationToken cancellationToken
    );

    ValueTask<RepoProjectsStatusResult> ProjectsStatusAsync(string repository, CancellationToken cancellationToken);
}
