using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.PullRequests;

public sealed class PrCreateService : IPrCreateService
{
    private readonly PullRequestOpener _opener;

    public PrCreateService(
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
        string validHead = GitHubNames.Branch(value: head, parameterName: nameof(head));
        string? validBase = baseBranch is null
            ? null
            : PullRequestOpener.ValidBase(
                head: validHead,
                baseBranch: GitHubNames.Branch(value: baseBranch, parameterName: nameof(baseBranch))
            );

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
            HeadRepository: null
        );

        return this._opener.OpenAsync(pullRequest: pullRequest, cancellationToken: cancellationToken);
    }
}
