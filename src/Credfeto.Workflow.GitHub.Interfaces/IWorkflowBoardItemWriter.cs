using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

// Writes with the caller's token and never sets the Status field, so it cannot move an item to any workflow state
public interface IWorkflowBoardItemWriter
{
    ValueTask<WorkflowItemAddResult> AddItemAsync(
        string repository,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    );

    ValueTask<WorkflowFieldSetResult> SetFieldAsync(
        string repository,
        int? pullRequest,
        int? issue,
        string field,
        WorkflowFieldValue value,
        CancellationToken cancellationToken
    );
}
