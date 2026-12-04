using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.PullRequests;
using Microsoft.Extensions.Options;

namespace Credfeto.Workflow.GitHub.Labels;

// Every request goes through the board client, so it only ever replaces the labels of one issue. The labels are
// replaced rather than added because an edit that changes the priority must also remove the old one; they are not
// created here, as the caller's write only runs once they exist
[DebuggerDisplay("IsConfigured: {IsConfigured}")]
public sealed class LabelFallbackWriter : ILabelFallbackWriter
{
    private readonly IOptions<GitHubOptions> _options;
    private readonly IGitHubRestClient _restClient;

    public LabelFallbackWriter(IGitHubRestClient restClient, IOptions<GitHubOptions> options)
    {
        this._restClient = restClient;
        this._options = options;
    }

    public bool IsConfigured => this._options.Value.Board.IsConfigured;

    public async ValueTask<IReadOnlyList<string>> SetLabelsAsync(
        string repository,
        int issue,
        IReadOnlyList<string> labels,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (issue <= 0)
        {
            throw ParameterValidationException.For(parameterName: nameof(issue), rule: "must be above 0");
        }

        string number = issue.ToString(CultureInfo.InvariantCulture);

        try
        {
            IssueEditResponse response = await this._restClient.PatchAsync(
                relativeUri: $"repos/{validRepository}/issues/{number}",
                body: new PullRequestEditRequest(Title: null, Body: null, Assignees: null, Labels: labels),
                requestTypeInfo: GitHubJsonContext.Default.PullRequestEditRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueEditResponse,
                cancellationToken: cancellationToken
            );

            return response.Number == issue
                ? [.. response.Labels?.Select(static label => label?.Name).OfType<string>() ?? []]
                : throw new GitHubInvalidResponseException("GitHub answered for a different issue");
        }
        catch (Exception exception) when (IsLabelFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new LabelWriteException(
                message: $"could not set the labels of {validRepository}#{number} with the board token",
                innerException: exception
            );
        }
    }

    private static bool IsLabelFailure(Exception exception)
    {
        return exception is BoardTokenMissingException or GitHubInvalidResponseException or HttpRequestException;
    }
}
