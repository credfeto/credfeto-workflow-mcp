using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Board;

// Closing an item moves its board card to Complete; reopening it does not move it back, so a reopened item would
// still look finished. This moves a reopened item's card from Complete to Not Started and leaves every other card alone
public sealed class ReopenedBoardStatus : IReopenedBoardStatus
{
    public const string MOVED = "moved";

    public const string UNCHANGED = "unchanged";

    public const string NOT_ON_BOARD = "not-on-board";

    public const string FAILED = "failed";

    public const string FAILED_WARNING =
        "reopened, but its Workflow board status could not be read or moved from Complete to Not Started: check the board";

    private readonly IWorkflowStatusCheckService _checkService;
    private readonly IWorkflowStatusSetService _setService;

    public ReopenedBoardStatus(IWorkflowStatusCheckService checkService, IWorkflowStatusSetService setService)
    {
        this._checkService = checkService;
        this._setService = setService;
    }

    public async ValueTask<ReopenBoardStatus> ResetAsync(
        string repository,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        WorkflowStatusCheckResult? current = await this.CheckAsync(
            repository: repository,
            pullRequest: pullRequest,
            issue: issue,
            cancellationToken: cancellationToken
        );

        if (current is null)
        {
            return Failed(status: null);
        }

        if (current.Outcome == WorkflowStatusCheckOutcome.NotOnBoard)
        {
            return new(Outcome: NOT_ON_BOARD, Status: null, Warning: null);
        }

        if (
            current.Outcome != WorkflowStatusCheckOutcome.Found
            || !StringComparer.Ordinal.Equals(x: current.State, y: WorkflowStates.COMPLETE)
        )
        {
            return new(Outcome: UNCHANGED, Status: current.State, Warning: null);
        }

        return await this.MoveToNotStartedAsync(
            repository: repository,
            pullRequest: pullRequest,
            issue: issue,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<WorkflowStatusCheckResult?> CheckAsync(
        string repository,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await this._checkService.CheckAsync(
                repository: repository,
                pullRequest: pullRequest,
                issue: issue,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The reopen has already happened, so any board failure is reported, not thrown
            return null;
        }
    }

    private async ValueTask<ReopenBoardStatus> MoveToNotStartedAsync(
        string repository,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        try
        {
            WorkflowStatusSetResponse moved = await this._setService.SetAsync(
                repository: repository,
                pullRequest: pullRequest,
                issue: issue,
                status: WorkflowStates.NOT_STARTED,
                cancellationToken: cancellationToken
            );

            return new(Outcome: MOVED, Status: moved.Status, Warning: null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The reopen has already happened, so any board failure is reported, not thrown
            return Failed(status: WorkflowStates.COMPLETE);
        }
    }

    private static ReopenBoardStatus Failed(string? status)
    {
        return new(Outcome: FAILED, Status: status, Warning: FAILED_WARNING);
    }
}
