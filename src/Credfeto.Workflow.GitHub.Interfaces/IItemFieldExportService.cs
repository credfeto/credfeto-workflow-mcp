using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Workflow.GitHub.Interfaces;

// Reads the named fields of a pull request or issue in the shapes GitHub's own export gives them (the JSON gh pr view
// and gh issue view print for --json), every list read to the end
public interface IItemFieldExportService
{
    ValueTask<JsonObject> ExportPullRequestAsync(
        string repository,
        int pullRequest,
        IReadOnlyList<string>? fields,
        CancellationToken cancellationToken
    );

    ValueTask<JsonObject> ExportIssueAsync(
        string repository,
        int issue,
        IReadOnlyList<string>? fields,
        CancellationToken cancellationToken
    );
}
