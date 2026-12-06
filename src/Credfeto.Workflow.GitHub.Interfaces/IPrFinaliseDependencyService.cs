using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IPrFinaliseDependencyService
{
    ValueTask<PrFinaliseDependencyResult> FinaliseAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    );
}
