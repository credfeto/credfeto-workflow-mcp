using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IIssueService
{
    // Comments are read only when includeComments is set or a since or author filter is given
    ValueTask<IssueViewResponse> ViewAsync(
        string repository,
        int issue,
        bool includeComments,
        string? since,
        string? author,
        CancellationToken cancellationToken
    );

    ValueTask<IssueCloseResponse> CloseAsync(
        string repository,
        int issue,
        string reason,
        string? comment,
        CancellationToken cancellationToken
    );

    ValueTask<IssueReopenResponse> ReopenAsync(
        string repository,
        int issue,
        string? comment,
        CancellationToken cancellationToken
    );

    ValueTask<IssueAddSubIssueResponse> AddSubIssueAsync(
        string repository,
        int issue,
        int subIssue,
        CancellationToken cancellationToken
    );
}
