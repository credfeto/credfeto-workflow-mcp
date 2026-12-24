using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

// Uses the server's board token to create a label, or read the repository's label definitions, when the caller's token
// was refused; a repository made from the template has none of its labels until one is first needed
public interface IBoardLabelCreator
{
    bool IsConfigured { get; }

    // Null when the file does not exist or could not be read, as either way only the standard labels can be used
    ValueTask<string?> ReadLabelsFileAsync(string repository, CancellationToken cancellationToken);

    // Answers whether the label was created here, rather than already existing
    ValueTask<bool> CreateLabelAsync(string repository, StandardLabel label, CancellationToken cancellationToken);
}
