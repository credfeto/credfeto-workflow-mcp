using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface ICommentViewService
{
    ValueTask<CommentViewResult> ViewAsync(
        string repository,
        string commentId,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    );

    // For callers limited to issues: the number is checked first and refused when it names a pull request
    ValueTask<CommentViewResult> ViewOnIssueAsync(
        string repository,
        string commentId,
        int? issue,
        CancellationToken cancellationToken
    );
}
