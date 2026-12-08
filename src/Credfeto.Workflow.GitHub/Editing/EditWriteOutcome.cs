namespace Credfeto.Workflow.GitHub.Editing;

internal enum EditWriteOutcome
{
    Edited,
    Rejected,
    MayHaveBeenEdited,
    NotAssigned,

    // The caller could not be assigned, so its claim label was added with the board token instead
    Claimed,

    // The caller could not be assigned and its claim label could not be added either
    ClaimFailed,

    // The caller's own claim label was removed with the board token
    Unclaimed,

    // The caller's own claim label could not be removed
    UnclaimFailed,
}
