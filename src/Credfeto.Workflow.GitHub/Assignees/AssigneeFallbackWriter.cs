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
using Microsoft.Extensions.Options;

namespace Credfeto.Workflow.GitHub.Assignees;

// Every request goes through the board client, so it only ever adds the one login it is given to one issue's assignees;
// the issues endpoint serves pull requests too
[DebuggerDisplay("IsConfigured: {IsConfigured}")]
public sealed class AssigneeFallbackWriter : IAssigneeFallbackWriter
{
    private readonly IOptions<GitHubOptions> _options;
    private readonly IGitHubRestClient _restClient;

    public AssigneeFallbackWriter(IGitHubRestClient restClient, IOptions<GitHubOptions> options)
    {
        this._restClient = restClient;
        this._options = options;
    }

    public bool IsConfigured => this._options.Value.Board.IsConfigured;

    public bool IsAllowed(string login)
    {
        return this.IsConfigured
            && this._options.Value.Claim.Allowed.Contains(value: login, comparer: StringComparer.OrdinalIgnoreCase);
    }

    public async ValueTask<IReadOnlyList<string>> AddAssigneeAsync(
        string repository,
        int issue,
        string login,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (issue <= 0)
        {
            throw ParameterValidationException.For(parameterName: nameof(issue), rule: "must be above 0");
        }

        if (!GitHubNames.IsLogin(login))
        {
            throw ParameterValidationException.For(parameterName: nameof(login), rule: "must be a GitHub login");
        }

        string number = issue.ToString(CultureInfo.InvariantCulture);

        try
        {
            IssueEditResponse response = await this._restClient.PostAsync(
                relativeUri: $"repos/{validRepository}/issues/{number}/assignees",
                body: new AssigneesAddRequest([login]),
                requestTypeInfo: GitHubJsonContext.Default.AssigneesAddRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueEditResponse,
                cancellationToken: cancellationToken
            );

            return response.Number == issue
                ? [.. response.Assignees?.Select(static assignee => assignee?.Login).OfType<string>() ?? []]
                : throw new GitHubInvalidResponseException("GitHub answered for a different issue");
        }
        catch (Exception exception) when (IsAssigneeFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new AssigneeWriteException(
                message: $"could not assign {login} to {validRepository}#{number} with the board token",
                innerException: exception
            );
        }
    }

    private static bool IsAssigneeFailure(Exception exception)
    {
        return exception is BoardTokenMissingException or GitHubInvalidResponseException or HttpRequestException;
    }
}
