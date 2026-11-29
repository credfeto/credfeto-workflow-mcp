using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IRepoForkService
{
    ValueTask<RepoForkResult> ForkAsync(string repository, CancellationToken cancellationToken);
}
