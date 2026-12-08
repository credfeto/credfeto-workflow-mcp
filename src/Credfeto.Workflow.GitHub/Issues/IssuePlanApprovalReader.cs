using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.BodyRules;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Microsoft.Extensions.Options;

namespace Credfeto.Workflow.GitHub.Issues;

public sealed class IssuePlanApprovalReader : IIssuePlanApprovalReader
{
    private const string BOT_SUFFIX = "[bot]";

    // Sorted alphabetically
    private static readonly IReadOnlySet<string> TrustedAssociations = new HashSet<string>(
        ["COLLABORATOR", "MEMBER", "OWNER"],
        StringComparer.OrdinalIgnoreCase
    );

    private readonly IAuthStatusService _authStatusService;
    private readonly IRepoCollaboratorsService _collaboratorsService;
    private readonly GitHubApprovalOptions _options;
    private readonly IGitHubRestClient _restClient;

    public IssuePlanApprovalReader(
        IGitHubRestClient restClient,
        IAuthStatusService authStatusService,
        IRepoCollaboratorsService collaboratorsService,
        IOptions<GitHubOptions> options
    )
    {
        this._restClient = restClient;
        this._authStatusService = authStatusService;
        this._collaboratorsService = collaboratorsService;
        this._options = options.Value.Approval;
    }

    public async ValueTask<IssuePlanApproval> ReadAsync(
        string repository,
        int issue,
        CancellationToken cancellationToken
    )
    {
        IssueThreadContent thread = await IssueThreadReader.ReadAsync(
            restClient: this._restClient,
            repository: repository,
            issue: issue,
            cancellationToken: cancellationToken
        );

        int planIndex = LastPlanIndex(thread.Comments);

        if (planIndex < 0)
        {
            return new(Outcome: PlanApprovalOutcome.NotApproved, PlanAt: null, ApprovedBy: null, ApprovedAt: null);
        }

        IssueThreadComment plan = thread.Comments[planIndex];

        Approver approver = new(
            repository: thread.Repository,
            authStatusService: this._authStatusService,
            collaboratorsService: this._collaboratorsService
        );

        foreach (IssueThreadComment comment in thread.Comments.Skip(planIndex + 1))
        {
            if (
                this.IsCandidate(comment: comment, planAuthor: plan.Login)
                && await approver.IsTrustedAsync(login: comment.Login, cancellationToken: cancellationToken)
            )
            {
                return new(
                    Outcome: PlanApprovalOutcome.Approved,
                    PlanAt: plan.CreatedAt,
                    ApprovedBy: new(
                        Login: UpstreamText.ReplaceLineBreaking(comment.Login),
                        Association: UpstreamText.ReplaceLineBreaking(comment.Association),
                        Url: comment.Url
                    ),
                    ApprovedAt: comment.CreatedAt
                );
            }
        }

        return new(
            Outcome: PlanApprovalOutcome.NotApproved,
            PlanAt: plan.CreatedAt,
            ApprovedBy: null,
            ApprovedAt: null
        );
    }

    private static int LastPlanIndex(IReadOnlyList<IssueThreadComment> comments)
    {
        for (int index = comments.Count - 1; index >= 0; --index)
        {
            if (PlanHeading.IsMentioned(comments[index].Body))
            {
                return index;
            }
        }

        return -1;
    }

    // Checks that need no further GitHub call come first, so the auth and collaborator reads only happen when needed
    private bool IsCandidate(IssueThreadComment comment, string planAuthor)
    {
        string login = comment.Login;

        return !string.IsNullOrEmpty(login)
            && !login.EndsWith(value: BOT_SUFFIX, comparisonType: StringComparison.OrdinalIgnoreCase)
            && TrustedAssociations.Contains(comment.Association)
            && !IsSameLogin(x: login, y: planAuthor)
            && !IsSameLogin(x: login, y: this._options.EffectivePrCreatorLogin)
            && !this._options.IgnoredLogins.Any(ignored => IsSameLogin(x: login, y: ignored))
            && PlanApprovalMatcher.IsApproval(comment.Body);
    }

    private static bool IsSameLogin(string x, string y)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: x, y: y);
    }

    // Each GitHub read happens at most once per request, and only once a comment needs it
    private sealed class Approver
    {
        private readonly IAuthStatusService _authStatusService;
        private readonly IRepoCollaboratorsService _collaboratorsService;
        private readonly string _owner;
        private readonly string _repository;
        private string? _authenticatedLogin;
        private HashSet<string>? _collaborators;

        public Approver(
            string repository,
            IAuthStatusService authStatusService,
            IRepoCollaboratorsService collaboratorsService
        )
        {
            this._repository = repository;

            // The repository was validated as owner/name, so the owner is everything before the slash
            this._owner = repository[..repository.IndexOf(value: '/', comparisonType: StringComparison.Ordinal)];
            this._authStatusService = authStatusService;
            this._collaboratorsService = collaboratorsService;
        }

        public async ValueTask<bool> IsTrustedAsync(string login, CancellationToken cancellationToken)
        {
            // The account this server runs as cannot approve its own plans
            this._authenticatedLogin ??= (
                await this._authStatusService.ReadAsync(rateLimit: false, cancellationToken: cancellationToken)
            ).Login;

            if (IsSameLogin(x: login, y: this._authenticatedLogin))
            {
                return false;
            }

            if (IsSameLogin(x: login, y: this._owner))
            {
                return true;
            }

            this._collaborators ??= new HashSet<string>(
                (
                    await this._collaboratorsService.ListAsync(
                        repository: this._repository,
                        cancellationToken: cancellationToken
                    )
                ).Collaborators.Select(collaborator => collaborator.Login),
                StringComparer.OrdinalIgnoreCase
            );

            return this._collaborators.Contains(login);
        }
    }
}
