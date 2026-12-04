using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Workflow.GitHub.Interfaces;

// Uses the server's board token to set the labels GitHub silently dropped from the caller's write; it answers with the
// labels the issue has afterwards, as GitHub can drop them again without an error
public interface ILabelFallbackWriter
{
    bool IsConfigured { get; }

    ValueTask<IReadOnlyList<string>> SetLabelsAsync(
        string repository,
        int issue,
        IReadOnlyList<string> labels,
        CancellationToken cancellationToken
    );
}
