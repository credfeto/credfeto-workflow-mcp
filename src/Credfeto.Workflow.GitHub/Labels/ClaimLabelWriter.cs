using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Json;
using Microsoft.Extensions.Options;

namespace Credfeto.Workflow.GitHub.Labels;

// Every request goes through the board client, so it only ever adds or removes the one label it is given on one issue,
// and creates that label in the repository when it is missing
[DebuggerDisplay("IsConfigured: {IsConfigured}")]
public sealed class ClaimLabelWriter : IClaimLabelWriter
{
    private const string ALREADY_EXISTS = "already_exists";

    private const string COLOUR = "c5def5";

    private const string DESCRIPTION = "Claimed by a contributor who cannot be assigned";

    private readonly IOptions<GitHubOptions> _options;
    private readonly IGitHubRestClient _restClient;

    public ClaimLabelWriter(IGitHubRestClient restClient, IOptions<GitHubOptions> options)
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

    public async ValueTask<IReadOnlyList<string>> AddAsync(
        string repository,
        int issue,
        string label,
        CancellationToken cancellationToken
    )
    {
        ClaimTarget target = Target(repository: repository, issue: issue, label: label);

        try
        {
            await this.CreateLabelAsync(target: target, cancellationToken: cancellationToken);

            IssueLabelResponse?[] response = await this._restClient.PostAsync(
                relativeUri: target.IssueLabelsUri,
                body: new LabelAddRequest([target.Label]),
                requestTypeInfo: GitHubJsonContext.Default.LabelAddRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueLabelResponseArray,
                cancellationToken: cancellationToken
            );

            return LabelNames(response);
        }
        catch (Exception exception) when (IsLabelFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new LabelWriteException(
                message: $"could not add the label '{target.Label}' to {target.Reference} with the board token",
                innerException: exception
            );
        }
    }

    public async ValueTask<IReadOnlyList<string>> RemoveAsync(
        string repository,
        int issue,
        string label,
        CancellationToken cancellationToken
    )
    {
        ClaimTarget target = Target(repository: repository, issue: issue, label: label);

        try
        {
            IssueLabelResponse?[] response = await this._restClient.DeleteAsync(
                relativeUri: target.IssueLabelsUri + "/" + Uri.EscapeDataString(target.Label),
                responseTypeInfo: GitHubJsonContext.Default.IssueLabelResponseArray,
                cancellationToken: cancellationToken
            );

            return LabelNames(response);
        }
        catch (Exception exception) when (IsLabelFailure(exception))
        {
            throw new LabelWriteException(
                message: $"could not remove the label '{target.Label}' from {target.Reference} with the board token",
                innerException: exception
            );
        }
    }

    private async ValueTask CreateLabelAsync(ClaimTarget target, CancellationToken cancellationToken)
    {
        try
        {
            _ = await this._restClient.PostAsync(
                relativeUri: $"repos/{target.Repository}/labels",
                body: new LabelCreateRequest(Name: target.Label, Color: COLOUR, Description: DESCRIPTION),
                requestTypeInfo: GitHubJsonContext.Default.LabelCreateRequest,
                responseTypeInfo: GitHubJsonContext.Default.IssueLabelResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception)
            when (GitHubHttpFailure.HasErrorCode(exception: exception, code: ALREADY_EXISTS))
        {
            // The repository already has the label, which is what was wanted
        }
    }

    private static ClaimTarget Target(string repository, int issue, string label)
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        if (issue <= 0)
        {
            throw ParameterValidationException.For(parameterName: nameof(issue), rule: "must be above 0");
        }

        return string.IsNullOrWhiteSpace(label)
            ? throw ParameterValidationException.For(parameterName: nameof(label), rule: "must not be blank")
            : new(Repository: validRepository, Number: issue.ToString(CultureInfo.InvariantCulture), Label: label);
    }

    private static IReadOnlyList<string> LabelNames(IEnumerable<IssueLabelResponse?>? response)
    {
        return [.. response?.Select(static label => label?.Name).OfType<string>() ?? []];
    }

    private static bool IsLabelFailure(Exception exception)
    {
        return exception is BoardTokenMissingException or GitHubInvalidResponseException or HttpRequestException;
    }

    [DebuggerDisplay("{Reference}: {Label}")]
    private sealed record ClaimTarget(string Repository, string Number, string Label)
    {
        public string Reference => $"{this.Repository}#{this.Number}";

        public string IssueLabelsUri => $"repos/{this.Repository}/issues/{this.Number}/labels";
    }
}
