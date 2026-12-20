using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IImageDigestService
{
    ValueTask<ImageDigestResult> DigestAsync(string reference, string? platform, CancellationToken cancellationToken);
}
