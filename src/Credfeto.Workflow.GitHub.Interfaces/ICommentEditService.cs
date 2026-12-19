using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface ICommentEditService
{
    ValueTask<CommentEditResult> EditAsync(
        string repository,
        string commentId,
        int? pullRequest,
        int? issue,
        string body,
        CancellationToken cancellationToken
    );

    // For callers limited to issues: the number is checked first and refused when it names a pull request
    ValueTask<CommentEditResult> EditOnIssueAsync(
        string repository,
        string commentId,
        int? issue,
        string body,
        CancellationToken cancellationToken
    );
}
