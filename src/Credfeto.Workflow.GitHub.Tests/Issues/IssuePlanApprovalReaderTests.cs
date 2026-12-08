using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Issues;

public sealed class IssuePlanApprovalReaderTests : GitHubClientTestBase
{
    private const string OWNER = "credfeto";
    private const string REPOSITORY = OWNER + "/credfeto-workflow-mcp";
    private const int ISSUE = 17;
    private const string NOT_FOUND = "issue credfeto/credfeto-workflow-mcp#17 was not found";
    private const string FAILED = "could not read issue credfeto/credfeto-workflow-mcp#17";
    private const string ISSUE_URL = "https://github.com/credfeto/credfeto-workflow-mcp/issues/17";
    private const string PLAN_CREATED = "2026-01-02T03:04:05Z";
    private const string APPROVAL_CREATED = "2026-01-03T00:00:00Z";
    private const string PLAN = "Some intro\n## Implementation Plan\n1. Do it";
    private const string PLANNER = "planner";
    private const string APPROVER = "alice";
    private const string SERVER_LOGIN = "workflow-runner";

    // Built from fragments so this file does not itself read as a plan sign-off when quoted in a review
    private const string APPROVAL = "appro" + "ved";

    private static readonly Uri IssueUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/17");

    private readonly IAuthStatusService _authStatusService;
    private readonly IRepoCollaboratorsService _collaboratorsService;

    public IssuePlanApprovalReaderTests()
    {
        this._authStatusService = GetSubstitute<IAuthStatusService>();
        this._collaboratorsService = GetSubstitute<IRepoCollaboratorsService>();

        this._authStatusService.ReadAsync(rateLimit: false, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(new AuthStatusResponse(Login: SERVER_LOGIN, Host: "github.com", Version: "1", RateLimits: null));

        this.CollaboratorsAre(APPROVER, PLANNER, SERVER_LOGIN, "prpixie", "configured-creator", "ignored-user");
    }

    private void CollaboratorsAre(params string[] logins)
    {
        this._collaboratorsService.ListAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(
                new RepoCollaboratorsResponse(
                    Repository: REPOSITORY,
                    Collaborators: Array.ConvertAll(logins, static login => new RepoCollaborator(
                        Login: login,
                        Role: "write"
                    ))
                )
            );
    }

    private static string Text(string value)
    {
        return "\"" + JsonEncodedText.Encode(value).ToString() + "\"";
    }

    private static string CommentUrl(long id)
    {
        return ISSUE_URL + "#issuecomment-" + id.ToString(CultureInfo.InvariantCulture);
    }

    private static string Issue(string pullRequest = "null")
    {
        return "{\"html_url\":\"" + ISSUE_URL + "\",\"labels\":[],\"pull_request\":" + pullRequest + "}";
    }

    private static string Comment(
        long id,
        string body,
        string? login = APPROVER,
        string association = "COLLABORATOR",
        string createdAt = APPROVAL_CREATED
    )
    {
        string user = login is null ? "null" : "{\"login\":" + Text(login) + ",\"type\":\"User\"}";

        return "{\"id\":"
            + id.ToString(CultureInfo.InvariantCulture)
            + ",\"user\":"
            + user
            + ",\"author_association\":"
            + Text(association)
            + ",\"created_at\":"
            + Text(createdAt)
            + ",\"html_url\":"
            + Text(CommentUrl(id))
            + ",\"body\":"
            + Text(body)
            + "}";
    }

    private static string PlanComment(long id = 1, string body = PLAN, string login = PLANNER)
    {
        return Comment(id: id, body: body, login: login, association: "MEMBER", createdAt: PLAN_CREATED);
    }

    private static string Page(params string[] comments)
    {
        return "[" + string.Join(separator: ',', values: comments) + "]";
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private static Func<int, HttpResponseMessage> Serve(string comments, string? issue = null)
    {
        string issueJson = issue ?? Issue();

        return index =>
            index switch
            {
                0 => Responses.Json(issueJson),
                1 => Responses.Json(comments),
                _ => Unexpected(index),
            };
    }

    private async Task<IssuePlanApproval> ReadAsync(
        RecordingHttpMessageHandler upstream,
        GitHubApprovalOptions? approval = null,
        string repository = REPOSITORY,
        int issue = ISSUE
    )
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        IssuePlanApprovalReader reader = new(
            restClient: rest,
            authStatusService: this._authStatusService,
            collaboratorsService: this._collaboratorsService,
            options: Options.Create(new GitHubOptions { Approval = approval ?? new GitHubApprovalOptions() })
        );

        return await reader.ReadAsync(
            repository: repository,
            issue: issue,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task<IssuePlanApproval> ReadCommentsAsync(GitHubApprovalOptions? approval, params string[] comments)
    {
        using RecordingHttpMessageHandler upstream = new(Serve(Page(comments)));

        return await this.ReadAsync(upstream: upstream, approval: approval);
    }

    private Task<IssuePlanApproval> ReadAfterPlanAsync(string approval, GitHubApprovalOptions? options = null)
    {
        return this.ReadCommentsAsync(options, PlanComment(), approval);
    }

    private static void AssertNotApproved(IssuePlanApproval result)
    {
        Assert.Equal(expected: PlanApprovalOutcome.NotApproved, actual: result.Outcome);
        Assert.Equal(expected: PLAN_CREATED, actual: result.PlanAt);
        Assert.Null(result.ApprovedBy);
        Assert.Null(result.ApprovedAt);
    }

    private Task ReceivedAuthReadAsync(int count)
    {
        return this
            ._authStatusService.Received(count)
            .ReadAsync(rateLimit: false, cancellationToken: Arg.Any<CancellationToken>())
            .AsTask();
    }

    private Task ReceivedCollaboratorReadAsync(int count)
    {
        return this
            ._collaboratorsService.Received(count)
            .ListAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .AsTask();
    }

    private async Task ReceivedNoServiceReadAsync()
    {
        await this
            ._authStatusService.DidNotReceive()
            .ReadAsync(rateLimit: Arg.Any<bool>(), cancellationToken: Arg.Any<CancellationToken>());
        await this
            ._collaboratorsService.DidNotReceive()
            .ListAsync(repository: Arg.Any<string>(), cancellationToken: Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CollaboratorKeywordAfterPlanApprovesAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Serve(Page(PlanComment(), Comment(id: 2, body: APPROVAL))));

        IssuePlanApproval result = await this.ReadAsync(upstream);

        Assert.Equal(expected: PlanApprovalOutcome.Approved, actual: result.Outcome);
        Assert.Equal(expected: PLAN_CREATED, actual: result.PlanAt);
        Assert.Equal(expected: APPROVAL_CREATED, actual: result.ApprovedAt);
        Assert.Equal(
            expected: new PlanAuthor(Login: APPROVER, Association: "COLLABORATOR", Url: new Uri(CommentUrl(2))),
            actual: result.ApprovedBy
        );
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        Assert.Equal(expected: IssueUri, actual: upstream.Requests[0].RequestUri);
        await this.ReceivedAuthReadAsync(1);
        await this.ReceivedCollaboratorReadAsync(1);
    }

    [Theory]
    [InlineData("OWNER")]
    [InlineData("MEMBER")]
    [InlineData("COLLABORATOR")]
    [InlineData("collaborator")]
    public async Task TrustedAssociationApprovesAsync(string association)
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(
            Comment(id: 2, body: APPROVAL, association: association)
        );

        Assert.Equal(expected: PlanApprovalOutcome.Approved, actual: result.Outcome);
        Assert.Equal(expected: association, actual: result.ApprovedBy?.Association);
    }

    [Theory]
    [InlineData("CONTRIBUTOR")]
    [InlineData("FIRST_TIME_CONTRIBUTOR")]
    [InlineData("FIRST_TIMER")]
    [InlineData("NONE")]
    public async Task UntrustedAssociationDoesNotApproveAsync(string association)
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(
            Comment(id: 2, body: APPROVAL, association: association)
        );

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Fact]
    public async Task NoCommentsReportsNoPlanAsync()
    {
        IssuePlanApproval result = await this.ReadCommentsAsync(approval: null);

        Assert.Equal(
            expected: new IssuePlanApproval(
                Outcome: PlanApprovalOutcome.NotApproved,
                PlanAt: null,
                ApprovedBy: null,
                ApprovedAt: null
            ),
            actual: result
        );
        await this.ReceivedNoServiceReadAsync();
    }

    [Fact]
    public async Task KeywordWithoutPlanDoesNotApproveAsync()
    {
        IssuePlanApproval result = await this.ReadCommentsAsync(
            null,
            Comment(id: 1, body: "Some thoughts", login: PLANNER),
            Comment(id: 2, body: APPROVAL)
        );

        Assert.Equal(expected: PlanApprovalOutcome.NotApproved, actual: result.Outcome);
        Assert.Null(result.PlanAt);
        await this.ReceivedNoServiceReadAsync();
    }

    [Theory]
    [InlineData("## Implementation Plan")]
    [InlineData("## implementation plan")]
    [InlineData("Intro\n ## IMPLEMENTATION PLAN v2\nStep")]
    [InlineData("Intro\r\n## Implementation Plan\r\nStep")]
    public async Task HeadingTextAnywhereInAnyCaseIsAPlanAsync(string body)
    {
        IssuePlanApproval result = await this.ReadCommentsAsync(
            null,
            PlanComment(body: body),
            Comment(id: 2, body: APPROVAL)
        );

        Assert.Equal(expected: PlanApprovalOutcome.Approved, actual: result.Outcome);
        Assert.Equal(expected: PLAN_CREATED, actual: result.PlanAt);
    }

    [Fact]
    public async Task KeywordBeforePlanDoesNotApproveAsync()
    {
        IssuePlanApproval result = await this.ReadCommentsAsync(
            null,
            Comment(id: 1, body: APPROVAL),
            PlanComment(id: 2)
        );

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Fact]
    public async Task KeywordOnlyForAnEarlierPlanDoesNotApproveAsync()
    {
        IssuePlanApproval result = await this.ReadCommentsAsync(
            null,
            PlanComment(id: 1, login: "older"),
            Comment(id: 2, body: APPROVAL),
            PlanComment(id: 3),
            Comment(id: 4, body: "Questions")
        );

        AssertNotApproved(result);
    }

    [Fact]
    public async Task FirstQualifyingCommentIsTheApprovalAsync()
    {
        IssuePlanApproval result = await this.ReadCommentsAsync(
            null,
            PlanComment(),
            Comment(id: 2, body: "Not " + APPROVAL, login: "bob"),
            Comment(id: 3, body: APPROVAL, createdAt: "2026-01-04T00:00:00Z"),
            Comment(id: 4, body: APPROVAL, createdAt: "2026-01-05T00:00:00Z")
        );

        Assert.Equal(expected: PlanApprovalOutcome.Approved, actual: result.Outcome);
        Assert.Equal(expected: "2026-01-04T00:00:00Z", actual: result.ApprovedAt);
        Assert.Equal(expected: new Uri(CommentUrl(3)), actual: result.ApprovedBy?.Url);
    }

    [Theory]
    [InlineData("> " + APPROVAL)]
    [InlineData("`" + APPROVAL + "`")]
    [InlineData("```\n" + APPROVAL + "\n```")]
    [InlineData("~~~\n" + APPROVAL + "\n~~~")]
    [InlineData(APPROVAL + "?")]
    [InlineData("not " + APPROVAL)]
    [InlineData(APPROVAL + " once tests pass")]
    [InlineData("un" + APPROVAL)]
    [InlineData("Looks fine")]
    public async Task BodyThatIsNotPlainApprovalDoesNotApproveAsync(string body)
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: body));

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Theory]
    [InlineData("dependabot[bot]")]
    [InlineData("alice[BOT]")]
    public async Task BotDoesNotApproveAsync(string login)
    {
        this.CollaboratorsAre(login);

        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: APPROVAL, login: login));

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Fact]
    public async Task DeletedAuthorDoesNotApproveAsync()
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: APPROVAL, login: null));

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    // The plan author and the default PR creator, each in any case
    [Theory]
    [InlineData(PLANNER)]
    [InlineData("PLANNER")]
    [InlineData("prpixie")]
    [InlineData("PrPixie")]
    public async Task PlanAuthorOrDefaultPrCreatorDoesNotApproveAsync(string login)
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: APPROVAL, login: login));

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankPrCreatorFallsBackToDefaultAsync(string configured)
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(
            approval: Comment(id: 2, body: APPROVAL, login: "prpixie"),
            options: new GitHubApprovalOptions { PrCreatorLogin = configured }
        );

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Fact]
    public async Task ConfiguredPrCreatorDoesNotApproveAsync()
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(
            approval: Comment(id: 2, body: APPROVAL, login: "configured-creator"),
            options: new GitHubApprovalOptions { PrCreatorLogin = " Configured-Creator " }
        );

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Fact]
    public async Task DefaultPrCreatorApprovesWhenAnotherCreatorIsConfiguredAsync()
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(
            approval: Comment(id: 2, body: APPROVAL, login: "prpixie"),
            options: new GitHubApprovalOptions { PrCreatorLogin = "configured-creator" }
        );

        Assert.Equal(expected: PlanApprovalOutcome.Approved, actual: result.Outcome);
    }

    [Theory]
    [InlineData("ignored-user")]
    [InlineData("IGNORED-USER")]
    public async Task IgnoredLoginDoesNotApproveAsync(string login)
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(
            approval: Comment(id: 2, body: APPROVAL, login: login),
            options: new GitHubApprovalOptions { IgnoredLogins = ["someone-else", "ignored-user"] }
        );

        AssertNotApproved(result);
        await this.ReceivedNoServiceReadAsync();
    }

    [Theory]
    [InlineData(SERVER_LOGIN)]
    [InlineData("Workflow-Runner")]
    public async Task ServerAccountDoesNotApproveAsync(string login)
    {
        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: APPROVAL, login: login));

        AssertNotApproved(result);
        await this.ReceivedAuthReadAsync(1);
        await this.ReceivedCollaboratorReadAsync(0);
    }

    [Fact]
    public async Task NonCollaboratorDoesNotApproveAsync()
    {
        this.CollaboratorsAre("someone-else");

        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: APPROVAL));

        AssertNotApproved(result);
        await this.ReceivedCollaboratorReadAsync(1);
    }

    [Fact]
    public async Task CollaboratorLoginMatchesInAnyCaseAsync()
    {
        this.CollaboratorsAre("ALICE");

        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: APPROVAL));

        Assert.Equal(expected: PlanApprovalOutcome.Approved, actual: result.Outcome);
    }

    [Theory]
    [InlineData(OWNER)]
    [InlineData("CredFeto")]
    public async Task RepositoryOwnerApprovesWithoutCollaboratorReadAsync(string login)
    {
        this.CollaboratorsAre("someone-else");

        IssuePlanApproval result = await this.ReadAfterPlanAsync(Comment(id: 2, body: APPROVAL, login: login));

        Assert.Equal(expected: PlanApprovalOutcome.Approved, actual: result.Outcome);
        Assert.Equal(expected: login, actual: result.ApprovedBy?.Login);
        await this.ReceivedAuthReadAsync(1);
        await this.ReceivedCollaboratorReadAsync(0);
    }

    [Fact]
    public async Task EachServiceIsReadOnceForManyCandidatesAsync()
    {
        this.CollaboratorsAre("someone-else");

        IssuePlanApproval result = await this.ReadCommentsAsync(
            null,
            PlanComment(),
            Comment(id: 2, body: APPROVAL, login: "bob"),
            Comment(id: 3, body: APPROVAL, login: "carol"),
            Comment(id: 4, body: APPROVAL, login: "dave")
        );

        AssertNotApproved(result);
        await this.ReceivedAuthReadAsync(1);
        await this.ReceivedCollaboratorReadAsync(1);
    }

    [Fact]
    public async Task ControlCharactersInApproverAreReplacedAsync()
    {
        this.CollaboratorsAre("al\nice");

        IssuePlanApproval result = await this.ReadAfterPlanAsync(
            Comment(id: 2, body: APPROVAL, login: "al\nice", association: "COLLABORATOR")
        );

        Assert.Equal(expected: "al ice", actual: result.ApprovedBy?.Login);
    }

    [Fact]
    public async Task AuthFailurePropagatesAsync()
    {
        this._authStatusService.ReadAsync(rateLimit: false, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(new AuthStatusFailedException("could not read the authenticated user"));

        using RecordingHttpMessageHandler upstream = new(Serve(Page(PlanComment(), Comment(id: 2, body: APPROVAL))));

        AuthStatusFailedException exception = await Assert.ThrowsAsync<AuthStatusFailedException>(() =>
            this.ReadAsync(upstream)
        );

        Assert.Equal(expected: "could not read the authenticated user", actual: exception.Message);
    }

    [Fact]
    public async Task CollaboratorFailurePropagatesAsync()
    {
        this._collaboratorsService.ListAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(new RepoCollaboratorsFailedException("could not list collaborators"));

        using RecordingHttpMessageHandler upstream = new(Serve(Page(PlanComment(), Comment(id: 2, body: APPROVAL))));

        RepoCollaboratorsFailedException exception = await Assert.ThrowsAsync<RepoCollaboratorsFailedException>(() =>
            this.ReadAsync(upstream)
        );

        Assert.Equal(expected: "could not list collaborators", actual: exception.Message);
    }

    [Fact]
    public async Task PullRequestReportsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(
            Serve(comments: Page(), issue: Issue(pullRequest: "{\"url\":\"https://api.github.com/x\"}"))
        );

        IssueNotFoundException exception = await Assert.ThrowsAsync<IssueNotFoundException>(() =>
            this.ReadAsync(upstream)
        );

        Assert.Equal(expected: NOT_FOUND, actual: exception.Message);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task MissingIssueReportsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.NotFound));

        IssueNotFoundException exception = await Assert.ThrowsAsync<IssueNotFoundException>(() =>
            this.ReadAsync(upstream)
        );

        Assert.Equal(expected: NOT_FOUND, actual: exception.Message);
    }

    [Fact]
    public async Task InvalidCommentsReportViewFailedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Serve("not json"));

        IssueViewFailedException exception = await Assert.ThrowsAsync<IssueViewFailedException>(() =>
            this.ReadAsync(upstream)
        );

        Assert.Equal(expected: FAILED, actual: exception.Message);
        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task MalformedRepositoryIsRejectedWithoutRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ReadAsync(upstream: upstream, repository: "credfeto")
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task IssueNotAboveZeroIsRejectedWithoutRequestAsync(int issue)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ReadAsync(upstream: upstream, issue: issue)
        );

        Assert.Equal(expected: "issue", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }
}
