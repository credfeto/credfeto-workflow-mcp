using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Labels;

// The same requests are made with the caller's token and with the board token, so both clients answer alike
internal static class LabelCreation
{
    private const string ALREADY_EXISTS = "already_exists";

    private const string RAW_MEDIA_TYPE = "application/vnd.github.raw";

    // With no ref, the contents API reads the default branch
    public static ValueTask<string> ReadLabelsFileAsync(
        IGitHubRestClient restClient,
        string repository,
        CancellationToken cancellationToken
    )
    {
        return restClient.GetTextAsync(
            relativeUri: $"repos/{repository}/contents/.github/labels.yml",
            mediaType: RAW_MEDIA_TYPE,
            cancellationToken: cancellationToken
        );
    }

    // Answers false when the label already exists, which is what was wanted, so it is not reported as created
    public static async ValueTask<bool> CreateAsync(
        IGitHubRestClient restClient,
        string repository,
        string name,
        StandardLabel? definition,
        CancellationToken cancellationToken
    )
    {
        string? colour = definition?.Colour;
        string? description = definition?.Description;
        LabelCreateRequest request = new(Name: name, Color: colour, Description: description);

        try
        {
            _ = await restClient.PostAsync(
                relativeUri: $"repos/{repository}/labels",
                body: request,
                requestTypeInfo: GitHubJsonContext.Default.LabelCreateRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueLabelResponse,
                cancellationToken: cancellationToken
            );

            return true;
        }
        catch (HttpRequestException exception)
            when (GitHubHttpFailure.HasErrorCode(exception: exception, code: ALREADY_EXISTS))
        {
            return false;
        }
    }

    // Every name is either one the caller gave, which has passed its checks, or one read from a single line of the
    // repository's own labels file, so naming them cannot leak anything the caller could not already read
    public static string? CreatedNote(IReadOnlyList<string> created)
    {
        return created.Count == 0
            ? null
            : $"created the missing labels {string.Join(separator: ", ", values: created.Select(static name => $"'{name}'"))}";
    }

    // The labels were created whatever happened to the write that followed, so the note is kept beside any other
    public static string WithCreatedNote(string createdNote, string? note)
    {
        return note is null ? createdNote : $"{createdNote}; {note}";
    }

    public static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }
}
