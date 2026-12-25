using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IDependabotAlertDismissService
{
    ValueTask<DependabotAlertDismissResult> DismissAsync(
        string repository,
        IReadOnlyList<int> alerts,
        string reason,
        string comment,
        string? package,
        CancellationToken cancellationToken
    );
}
