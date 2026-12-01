using System;
using Microsoft.Extensions.Logging;

namespace Credfeto.Workflow.GitHub.Board.LoggingExtensions;

// The board token itself is never logged, only that it was used and for what
internal static partial class BoardFallbackWriterLoggingExtensions
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Board token: resolved the Workflow board of {Repository} because the caller's token could not"
    )]
    public static partial void LogResolvedWithBoardToken(this ILogger<BoardFallbackWriter> logger, string repository);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Board token: added {Url} to project {ProjectNumber} as Not Started because the caller's token could not"
    )]
    public static partial void LogAddedWithBoardToken(
        this ILogger<BoardFallbackWriter> logger,
        Uri url,
        int projectNumber
    );

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Information,
        Message = "Board token: created Workflow project {ProjectNumber} owned by {Owner} and linked it to {Repository} because the repository had none"
    )]
    public static partial void LogCreatedWithBoardToken(
        this ILogger<BoardFallbackWriter> logger,
        string repository,
        string owner,
        int projectNumber
    );

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Warning,
        Message = "Board token: could not find the user {Login} to grant write access to the new Workflow board of {Repository}"
    )]
    public static partial void LogWriterNotFound(
        this ILogger<BoardFallbackWriter> logger,
        string login,
        string repository
    );

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Information,
        Message = "Board token: {Repository} has no Workflow board, so one is created when the new item is added"
    )]
    public static partial void LogBoardMissing(this ILogger<BoardFallbackWriter> logger, string repository);
}
