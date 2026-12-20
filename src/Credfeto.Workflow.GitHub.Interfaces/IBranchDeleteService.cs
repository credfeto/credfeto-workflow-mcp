using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IBranchDeleteService
{
    // Every safety rule is checked before anything is written, and a check that cannot be read refuses rather than
    // deletes, since a deleted branch cannot be restored through the tools
    ValueTask<BranchDeleteResult> DeleteAsync(string repository, string branch, CancellationToken cancellationToken);
}
