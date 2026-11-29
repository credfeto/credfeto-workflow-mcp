using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Auth;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Repositories;

public sealed class RepoForkService : IRepoForkService
{
    private const string RULE_OWN_REPOSITORY = "the caller owns the repository";

    private readonly IGitHubRestClient _restClient;

    public RepoForkService(IGitHubRestClient restClient)
    {
        this._restClient = restClient;
    }

    // The repository is validated before anything is read, so an invalid one is reported as such rather than as a
    // failed fork
    public ValueTask<RepoForkResult> ForkAsync(string repository, CancellationToken cancellationToken)
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        int separator = validRepository.IndexOf('/', StringComparison.Ordinal);

        Upstream upstream = new(
            Repository: validRepository,
            Owner: validRepository[..separator],
            Name: validRepository[(separator + 1)..]
        );

        return this.ForkOrFailAsync(upstream: upstream, cancellationToken: cancellationToken);
    }

    private async ValueTask<RepoForkResult> ForkOrFailAsync(Upstream upstream, CancellationToken cancellationToken)
    {
        try
        {
            return await this.DecideAsync(upstream: upstream, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new RepoForkFailedException(
                message: $"could not fork the repository {upstream.Repository}",
                innerException: exception
            );
        }
    }

    private async ValueTask<RepoForkResult> DecideAsync(Upstream upstream, CancellationToken cancellationToken)
    {
        string login = await this.ReadLoginAsync(cancellationToken);

        // GitHub logins ignore case, so a differently cased owner is still the caller's own repository
        if (StringComparer.OrdinalIgnoreCase.Equals(x: upstream.Owner, y: login))
        {
            return new(
                Outcome: RepoForkOutcome.Refused,
                Message: "fork refused: " + RULE_OWN_REPOSITORY,
                Fork: null,
                CloneUrl: null,
                Rule: RULE_OWN_REPOSITORY
            );
        }

        RepoForkResponse? existing = await this.ReadCallerRepositoryAsync(
            login: login,
            name: upstream.Name,
            cancellationToken: cancellationToken
        );

        if (existing is not null && IsForkOf(response: existing, repository: upstream.Repository))
        {
            Fork fork = ValidFork(existing);

            return new(
                Outcome: RepoForkOutcome.Existing,
                Message: $"{fork.FullName} is already a fork of {upstream.Repository}",
                Fork: fork.FullName,
                CloneUrl: fork.CloneUrl,
                Rule: null
            );
        }

        return await this.CreateAsync(upstream: upstream, cancellationToken: cancellationToken);
    }

    private async ValueTask<string> ReadLoginAsync(CancellationToken cancellationToken)
    {
        AuthenticatedUserResponse user = await this._restClient.GetAsync(
            relativeUri: "user",
            responseTypeInfo: GitHubJsonContext.Default.AuthenticatedUserResponse,
            cancellationToken: cancellationToken
        );

        // The login goes into the next request's path, so one GitHub returned malformed is never trusted
        try
        {
            return GitHubNames.Owner(value: user.Login ?? string.Empty, parameterName: nameof(user.Login));
        }
        catch (ParameterValidationException exception)
        {
            throw new GitHubInvalidResponseException(
                message: "GitHub returned an invalid login for the caller",
                innerException: exception
            );
        }
    }

    // Null when the caller has no repository of that name, so there is no fork to reuse
    private async ValueTask<RepoForkResponse?> ReadCallerRepositoryAsync(
        string login,
        string name,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await this._restClient.GetAsync(
                relativeUri: $"repos/{login}/{name}",
                responseTypeInfo: GitHubJsonContext.Default.RepoForkResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // GitHub repository names ignore case, so the parent is matched the same way
    private static bool IsForkOf(RepoForkResponse response, string repository)
    {
        return response.Fork is true
            && StringComparer.OrdinalIgnoreCase.Equals(x: response.Parent?.FullName, y: repository);
    }

    private async ValueTask<RepoForkResult> CreateAsync(Upstream upstream, CancellationToken cancellationToken)
    {
        RepoForkResponse response;

        try
        {
            response = await this._restClient.PostAsync(
                relativeUri: $"repos/{upstream.Repository}/forks",
                body: new RepoForkRequest(),
                requestTypeInfo: GitHubJsonContext.Default.RepoForkRequest,
                responseTypeInfo: GitHubJsonContext.Default.RepoForkResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return new(
                Outcome: RepoForkOutcome.NotFound,
                Message: $"the repository {upstream.Repository} was not found, or the caller cannot see it",
                Fork: null,
                CloneUrl: null,
                Rule: null
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // Asking again is safe: GitHub answers a fork that already exists with that fork
            throw new RepoForkFailedException(
                message: $"the fork request for {upstream.Repository} failed, and may still have reached GitHub",
                innerException: exception
            );
        }

        Fork fork = CreatedFork(upstream: upstream, response: response);

        return new(
            Outcome: RepoForkOutcome.Created,
            Message: $"Forked {upstream.Repository} into {fork.FullName}; GitHub creates the fork in the background, so it can take a few minutes before it can be cloned",
            Fork: fork.FullName,
            CloneUrl: fork.CloneUrl,
            Rule: null
        );
    }

    private static Fork CreatedFork(Upstream upstream, RepoForkResponse response)
    {
        try
        {
            return ValidFork(response);
        }
        catch (GitHubInvalidResponseException exception)
        {
            throw new RepoForkFailedException(
                message: $"unexpected result for the fork of {upstream.Repository}, which may have been created",
                innerException: exception
            );
        }
    }

    // The name and URL are returned to the caller, so ones GitHub returned in an unexpected shape are never passed on
    private static Fork ValidFork(RepoForkResponse response)
    {
        string fullName;

        try
        {
            fullName = GitHubNames.Repository(
                value: response.FullName ?? string.Empty,
                parameterName: nameof(response.FullName)
            );
        }
        catch (ParameterValidationException exception)
        {
            throw new GitHubInvalidResponseException(
                message: "GitHub returned an invalid name for the fork",
                innerException: exception
            );
        }

        return new(FullName: fullName, CloneUrl: ValidCloneUrl(response.CloneUrl));
    }

    private static Uri ValidCloneUrl(string? cloneUrl)
    {
        return Uri.TryCreate(uriString: cloneUrl, uriKind: UriKind.Absolute, out Uri? uri) && UriSchemes.IsHttps(uri)
            ? uri
            : throw new GitHubInvalidResponseException("GitHub returned an invalid clone URL for the fork");
    }

    private static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Repository}")]
    private readonly record struct Upstream(string Repository, string Owner, string Name);

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{FullName}: {CloneUrl}")]
    private readonly record struct Fork(string FullName, Uri CloneUrl);
}
