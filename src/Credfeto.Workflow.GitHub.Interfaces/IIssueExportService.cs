using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IIssueExportService
{
    ValueTask<IssueExport> ExportAsync(string repository, int issue, CancellationToken cancellationToken);
}
