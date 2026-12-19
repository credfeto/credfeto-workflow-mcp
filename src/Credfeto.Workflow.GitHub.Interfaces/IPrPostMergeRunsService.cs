using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IPrPostMergeRunsService
{
    // Judges the Actions runs a merge started on the base branch, which the pull request's own checks never see
    ValueTask<PrPostMergeRunsResponse> ReadAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    );
}
