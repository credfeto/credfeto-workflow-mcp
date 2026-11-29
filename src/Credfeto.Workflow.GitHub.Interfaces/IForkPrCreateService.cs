using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IForkPrCreateService
{
    // Opens the pull request on repository from the head branch of headRepository, which must be a fork of it; every
    // argument is validated and leak-checked, and the board resolved, before anything is written, as for pr_create
    ValueTask<PrCreateResponse> CreateAsync(
        string repository,
        string headRepository,
        string head,
        string? baseBranch,
        string title,
        string body,
        CancellationToken cancellationToken
    );
}
