using Credfeto.Workflow.GitHub.Interfaces.Exceptions;

namespace Credfeto.Workflow.GitHub.Board;

// Without a board token the server cannot create a missing board, so the caller is told what would let it
internal static class MissingWorkflowBoard
{
    public static WorkflowBoardNotFoundException WithoutBoardToken(WorkflowBoardNotFoundException exception)
    {
        return new(
            message: $"{exception.Message}; configure GitHub:Board:Token so the server can create the Workflow board",
            innerException: exception
        );
    }
}
