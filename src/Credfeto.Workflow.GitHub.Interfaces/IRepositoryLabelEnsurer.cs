using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Workflow.GitHub.Interfaces;

// Makes sure the labels a call is about to apply exist, creating every label the repository's .github/labels.yml
// defines once any is missing, so a repository made from the template gets all of them on first use. Answers with the
// names of the labels it created
public interface IRepositoryLabelEnsurer
{
    ValueTask<IReadOnlyList<string>> EnsureAsync(
        string repository,
        IReadOnlyList<string> neededLabels,
        CancellationToken cancellationToken
    );
}
