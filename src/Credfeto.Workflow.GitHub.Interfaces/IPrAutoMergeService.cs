using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IPrAutoMergeService
{
    ValueTask<PrAutoMergeResult> EnableAsync(
        string repository,
        int pullRequest,
        string expectedHeadSha,
        CancellationToken cancellationToken
    );
}
