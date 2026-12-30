using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IReopenedBoardStatus
{
    // Exactly one of pullRequest and issue names the item just reopened. A card at Complete moves to Not Started, any
    // other card and an item not on the board are left alone, and a board failure is reported in the result, never
    // thrown, because the reopen itself has already happened
    ValueTask<ReopenBoardStatus> ResetAsync(
        string repository,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    );
}
