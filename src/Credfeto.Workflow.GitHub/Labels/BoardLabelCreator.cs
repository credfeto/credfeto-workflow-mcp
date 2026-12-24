using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Microsoft.Extensions.Options;

namespace Credfeto.Workflow.GitHub.Labels;

// Every request goes through the board client, so it only ever reads the label definitions of one repository or
// creates one label in it
[DebuggerDisplay("IsConfigured: {IsConfigured}")]
public sealed class BoardLabelCreator : IBoardLabelCreator
{
    private readonly IOptions<GitHubOptions> _options;
    private readonly IGitHubRestClient _restClient;

    public BoardLabelCreator(IGitHubRestClient restClient, IOptions<GitHubOptions> options)
    {
        this._restClient = restClient;
        this._options = options;
    }

    public bool IsConfigured => this._options.Value.Board.IsConfigured;

    public async ValueTask<string?> ReadLabelsFileAsync(string repository, CancellationToken cancellationToken)
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        try
        {
            return await LabelCreation.ReadLabelsFileAsync(
                restClient: this._restClient,
                repository: validRepository,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsBoardFailure(exception))
        {
            return null;
        }
    }

    public async ValueTask<bool> CreateLabelAsync(
        string repository,
        StandardLabel label,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        try
        {
            return await LabelCreation.CreateAsync(
                restClient: this._restClient,
                repository: validRepository,
                name: label.Name,
                definition: label,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (IsBoardFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new LabelWriteException(
                message: $"could not create a label in {validRepository} with the board token",
                innerException: exception
            );
        }
    }

    private static bool IsBoardFailure(Exception exception)
    {
        return exception is BoardTokenMissingException or GitHubInvalidResponseException or HttpRequestException;
    }
}
