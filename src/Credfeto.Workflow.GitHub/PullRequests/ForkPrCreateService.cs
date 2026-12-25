using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Repositories;

namespace Credfeto.Workflow.GitHub.PullRequests;

public sealed class ForkPrCreateService : IForkPrCreateService
{
    private readonly PullRequestOpener _opener;
    private readonly IGitHubRestClient _restClient;

    public ForkPrCreateService(
        IGitHubRestClient restClient,
        IGitHubGraphQlClient graphQlClient,
        ILeakChecker leakChecker,
        IWorkflowBoardResolver boardResolver,
        IWorkflowStatusResolver statusResolver,
        IWorkflowBoardReader boardReader,
        IBoardWriter boardWriter,
        IBoardFallbackWriter boardFallbackWriter,
        IPullRequestListService pullRequestList,
        TimeProvider timeProvider
    )
    {
        this._restClient = restClient;
        this._opener = new(
            restClient: restClient,
            graphQlClient: graphQlClient,
            leakChecker: leakChecker,
            boardResolver: boardResolver,
            statusResolver: statusResolver,
            boardReader: boardReader,
            boardWriter: boardWriter,
            boardFallbackWriter: boardFallbackWriter,
            pullRequestList: pullRequestList,
            timeProvider: timeProvider
        );
    }

    public ValueTask<PrCreateResponse> CreateAsync(
        string repository,
        string headRepository,
        string head,
        string? baseBranch,
        string title,
        string body,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string validHeadRepository = ValidHeadRepository(
            repository: validRepository,
            headRepository: GitHubNames.Repository(value: headRepository, parameterName: nameof(headRepository))
        );
        string validHead = GitHubNames.Branch(value: head, parameterName: nameof(head));

        // The head is in another repository, so a base of the same name is a different branch
        string? validBase = baseBranch is null
            ? null
            : GitHubNames.Branch(value: baseBranch, parameterName: nameof(baseBranch));

        // GitHubNames.Repository guarantees exactly one separator between a non-empty owner and name
        int separator = validRepository.IndexOf('/', StringComparison.Ordinal);

        PullRequestOpener.NewPullRequest pullRequest = new(
            Repository: validRepository,
            Owner: validRepository[..separator],
            Name: validRepository[(separator + 1)..],
            Head: validHead,
            Base: validBase,
            Title: PullRequestOpener.ValidTitle(title),
            Body: PullRequestOpener.ValidBody(body),
            HeadRepository: validHeadRepository
        );

        return this.CreateFromForkAsync(pullRequest: pullRequest, cancellationToken: cancellationToken);
    }

    // GitHub repository names ignore case, so a differently cased headRepository is still the repository itself
    private static string ValidHeadRepository(string repository, string headRepository)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: repository, y: headRepository)
            ? throw PullRequestOpener.Usage(
                parameterName: nameof(headRepository),
                message: "headRepo must be a fork of repo, not repo itself: use pr_create for a branch of repo"
            )
            : headRepository;
    }

    private async ValueTask<PrCreateResponse> CreateFromForkAsync(
        PullRequestOpener.NewPullRequest pullRequest,
        CancellationToken cancellationToken
    )
    {
        string fork = await this.ReadForkAsync(pullRequest: pullRequest, cancellationToken: cancellationToken);

        return await this._opener.OpenAsync(
            pullRequest: pullRequest with
            {
                HeadRepository = fork,
            },
            cancellationToken: cancellationToken
        );
    }

    // The fork is checked before anything else, so a pull request is never opened from a repository that is not a fork
    // of the target; the name GitHub returns is the one used from then on
    private async ValueTask<string> ReadForkAsync(
        PullRequestOpener.NewPullRequest pullRequest,
        CancellationToken cancellationToken
    )
    {
        string headRepository = pullRequest.HeadRepository ?? string.Empty;
        RepoForkResponse response;

        try
        {
            response = await this._restClient.GetAsync(
                relativeUri: $"repos/{headRepository}",
                responseTypeInfo: GitHubJsonContext.Default.RepoForkResponse,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            throw new RepositoryNotFoundException(
                message: $"the repository {headRepository} was not found, or the caller cannot see it",
                innerException: exception
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new PrCreateFailedException(
                message: $"could not read the repository {headRepository}",
                innerException: exception
            );
        }

        // GitHub repository names ignore case, so the parent is matched the same way
        if (
            response.Fork is not true
            || !StringComparer.OrdinalIgnoreCase.Equals(x: response.Parent?.FullName, y: pullRequest.Repository)
        )
        {
            throw new PrCreateFailedException(
                $"{headRepository} is not a fork of {pullRequest.Repository}, so no pull request was opened"
            );
        }

        return ValidForkName(headRepository: headRepository, fullName: response.FullName);
    }

    private static string ValidForkName(string headRepository, string? fullName)
    {
        try
        {
            return GitHubNames.Repository(value: fullName ?? string.Empty, parameterName: nameof(fullName));
        }
        catch (ParameterValidationException exception)
        {
            throw new PrCreateFailedException(
                message: $"unexpected result for the repository {headRepository}",
                innerException: exception
            );
        }
    }

    private static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubInvalidResponseException or HttpRequestException;
    }
}
