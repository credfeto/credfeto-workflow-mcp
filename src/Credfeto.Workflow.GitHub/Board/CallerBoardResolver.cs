using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Board;

internal static class CallerBoardResolver
{
    // Null means the caller's token was refused the board, and the board token either sees it with its Not Started
    // option or finds none and creates it when the item is added. A board that exists but is unusable fails here,
    // before anything is written.
    public static async ValueTask<CallerBoard?> ResolveAsync(
        IWorkflowBoardResolver boardResolver,
        IWorkflowStatusResolver statusResolver,
        IBoardFallbackWriter boardFallbackWriter,
        string repository,
        string state,
        CancellationToken cancellationToken
    )
    {
        try
        {
            WorkflowProject project = await boardResolver.ResolveAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );

            ResolvedStatusOption option = await statusResolver.ResolveAsync(
                repository: repository,
                project: project,
                state: state,
                cancellationToken: cancellationToken
            );

            return new CallerBoard(Project: project, Option: option);
        }
        catch (Exception exception)
            when (CanUseBoardToken(boardFallbackWriter: boardFallbackWriter, exception: exception))
        {
            await boardFallbackWriter.CheckNotStartedAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );

            return null;
        }
        catch (WorkflowBoardNotFoundException exception) when (!boardFallbackWriter.IsConfigured)
        {
            throw MissingWorkflowBoard.WithoutBoardToken(exception);
        }
    }

    public static bool CanUseBoardToken(IBoardFallbackWriter boardFallbackWriter, Exception exception)
    {
        return boardFallbackWriter.IsConfigured && BoardPermissionFailures.IsPermissionFailure(exception);
    }
}
