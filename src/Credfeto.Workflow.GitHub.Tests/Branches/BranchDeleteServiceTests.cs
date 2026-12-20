using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Branches;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Branches;

public sealed class BranchDeleteServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string BRANCH = "feat/217-delete";
    private const string DEFAULT_BRANCH = "main";
    private const string REPOSITORY_URL = GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY;

    private const string CHECK_FAILED =
        "could not check whether the branch " + BRANCH + " of " + REPOSITORY + " may be deleted; nothing was changed";

    private const string DELETE_FAILED =
        "the delete request for the branch "
        + BRANCH
        + " of "
        + REPOSITORY
        + " failed, and may still have reached GitHub";

    private const string RULESETS_UNAVAILABLE =
        """{"message":"Upgrade to GitHub Pro or make this repository public to enable this feature.","documentation_url":"https://docs.github.com/rest","status":"403"}""";

    private const string NO_RULES = "[]";
    private const string NO_PULL_REQUESTS = "[]";

    private static readonly Uri RepositoryUri = new(REPOSITORY_URL);
    private static readonly Uri BranchUri = new(REPOSITORY_URL + "/branches/" + BRANCH);
    private static readonly Uri RulesUri = new(REPOSITORY_URL + "/rules/branches/" + BRANCH + "?per_page=100");

    private static readonly Uri PullsUri = new(
        REPOSITORY_URL + "/pulls?state=all&head=credfeto%3Afeat%2F217-delete&per_page=100"
    );

    private static readonly Uri CompareUri = new(
        REPOSITORY_URL + "/compare/" + DEFAULT_BRANCH + "..." + BRANCH + "?per_page=100"
    );

    private static readonly Uri DeleteUri = new(REPOSITORY_URL + "/git/refs/heads/" + BRANCH);

    private static Uri PullCommitsUri(int number)
    {
        return new(
            REPOSITORY_URL + "/pulls/" + number.ToString(CultureInfo.InvariantCulture) + "/commits?per_page=100"
        );
    }

    private static string Sha(int index)
    {
        return index.ToString(format: "x40", provider: CultureInfo.InvariantCulture);
    }

    private static string RepositoryBody(string defaultBranch = "\"" + DEFAULT_BRANCH + "\"")
    {
        return "{\"full_name\":\"" + REPOSITORY + "\",\"default_branch\":" + defaultBranch + "}";
    }

    private static string BranchBody(string isProtected = "false")
    {
        return "{\"name\":\"" + BRANCH + "\",\"protected\":" + isProtected + "}";
    }

    private static string PullRequest(
        string number,
        string state,
        string headRef = BRANCH,
        string headRepository = REPOSITORY
    )
    {
        return "{\"number\":"
            + number
            + ",\"state\":\""
            + state
            + "\",\"head\":{\"ref\":\""
            + headRef
            + "\",\"repo\":{\"full_name\":\""
            + headRepository
            + "\"}}}";
    }

    private static string JsonArray(params string[] items)
    {
        return "[" + string.Join(separator: ",", values: items) + "]";
    }

    private static string Commits(params string[] shas)
    {
        return JsonArray([.. shas.Select(sha => "{\"sha\":\"" + sha + "\"}")]);
    }

    private static string ComparisonTotalling(string totalCommits, params string[] shas)
    {
        return "{\"total_commits\":" + totalCommits + ",\"commits\":" + Commits(shas) + "}";
    }

    private static string Comparison(params string[] shas)
    {
        return ComparisonTotalling(totalCommits: shas.Length.ToString(CultureInfo.InvariantCulture), shas: shas);
    }

    private static RecordingHttpMessageHandler Respond(params Func<HttpResponseMessage>[] responses)
    {
        return new(index =>
            index < responses.Length
                ? responses[index]()
                : throw new InvalidOperationException(
                    "Unexpected request " + index.ToString(CultureInfo.InvariantCulture)
                )
        );
    }

    // Every read the checks make for a branch one commit ahead that the closed pull request #7 carried
    private static List<Func<HttpResponseMessage>> ReadsOfAReviewedBranch()
    {
        return
        [
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(JsonArray(PullRequest(number: "7", state: "closed"))),
            () => Responses.Json(Comparison(Sha(1))),
            () => Responses.Json(Commits(Sha(1))),
        ];
    }

    private static string Refused(string rule, string reason)
    {
        return "deleting the branch "
            + BRANCH
            + " of "
            + REPOSITORY
            + " was refused by the "
            + rule
            + " rule: "
            + reason
            + "; nothing was changed";
    }

    private BranchDeleteService CreateService(HttpMessageHandler upstream)
    {
        GitHubRestClient client = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(restClient: client);
    }

    private async Task<BranchDeleteResult> DeleteAsync(
        HttpMessageHandler upstream,
        string repository = REPOSITORY,
        string branch = BRANCH
    )
    {
        return await this.CreateService(upstream)
            .DeleteAsync(repository: repository, branch: branch, cancellationToken: this.CancellationToken());
    }

    private async Task<TException> DeleteThrowsAsync<TException>(RecordingHttpMessageHandler upstream, string message)
        where TException : Exception
    {
        TException exception = await Assert.ThrowsAsync<TException>(() => this.DeleteAsync(upstream));

        Assert.Equal(expected: message, actual: exception.Message);
        AssertNothingDeleted(upstream);

        return exception;
    }

    private async Task<BranchDeleteRefusedException> DeleteRefusedAsync(
        RecordingHttpMessageHandler upstream,
        string rule,
        string reason
    )
    {
        BranchDeleteRefusedException exception = await this.DeleteThrowsAsync<BranchDeleteRefusedException>(
            upstream: upstream,
            message: Refused(rule: rule, reason: reason)
        );

        Assert.Equal(expected: rule, actual: exception.Rule);

        return exception;
    }

    private static void AssertNothingDeleted(RecordingHttpMessageHandler upstream)
    {
        Assert.DoesNotContain(collection: upstream.Requests, filter: r => r.Method == HttpMethod.Delete);
    }

    private static void AssertRequests(RecordingHttpMessageHandler upstream, params Uri[] expected)
    {
        Assert.Equal(expected: expected, actual: upstream.Requests.Select(request => request.RequestUri));
    }

    private static void AssertDeleted(RecordingHttpMessageHandler upstream, BranchDeleteResult result)
    {
        Assert.Equal(
            expected: new BranchDeleteResult(Repo: REPOSITORY, Branch: BRANCH, Ref: "refs/heads/" + BRANCH),
            actual: result
        );

        RecordedRequest delete = upstream.Requests[^1];
        Assert.Equal(expected: HttpMethod.Delete, actual: delete.Method);
        Assert.Equal(expected: DeleteUri, actual: delete.RequestUri);
        Assert.Null(delete.Body);
        Assert.Single(upstream.Requests, request => request.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task ABranchWhoseCommitsAClosedPullRequestCarriedIsDeletedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond([
            .. ReadsOfAReviewedBranch(),
            () => Responses.Status(HttpStatusCode.NoContent),
        ]);

        BranchDeleteResult result = await this.DeleteAsync(upstream);

        AssertDeleted(upstream: upstream, result: result);
        AssertRequests(
            upstream,
            RepositoryUri,
            BranchUri,
            RulesUri,
            PullsUri,
            CompareUri,
            PullCommitsUri(7),
            DeleteUri
        );
        Assert.All(upstream.Requests.Take(upstream.Requests.Count - 1), request =>
            Assert.Equal(expected: HttpMethod.Get, actual: request.Method)
        );
    }

    [Fact]
    public async Task ABranchWithNothingAheadAndNoPullRequestIsDeletedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(NO_PULL_REQUESTS),
            () => Responses.Json(Comparison()),
            () => Responses.Status(HttpStatusCode.NoContent)
        );

        BranchDeleteResult result = await this.DeleteAsync(upstream);

        AssertDeleted(upstream: upstream, result: result);
        AssertRequests(upstream, RepositoryUri, BranchUri, RulesUri, PullsUri, CompareUri, DeleteUri);
    }

    [Fact]
    public async Task TheDefaultBranchIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody(defaultBranch: "\"" + BRANCH + "\"")),
            () => Responses.Json(BranchBody())
        );

        await this.DeleteRefusedAsync(
            upstream: upstream,
            rule: "default branch",
            reason: "it is the repository's default branch"
        );

        AssertRequests(upstream, RepositoryUri, BranchUri);
    }

    [Fact]
    public async Task AProtectedBranchIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody(isProtected: "true"))
        );

        await this.DeleteRefusedAsync(
            upstream: upstream,
            rule: "protected branch",
            reason: "it is protected by branch protection"
        );

        AssertRequests(upstream, RepositoryUri, BranchUri);
    }

    [Fact]
    public async Task ABranchARulesetAppliesToIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json("""[null,{"type":"deletion"}]""")
        );

        await this.DeleteRefusedAsync(upstream: upstream, rule: "ruleset", reason: "a ruleset applies to it");

        AssertRequests(upstream, RepositoryUri, BranchUri, RulesUri);
    }

    [Fact]
    public async Task OnlyEmptyRuleEntriesAreNoRulesetAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json("[null]"),
            () => Responses.Json(NO_PULL_REQUESTS),
            () => Responses.Json(Comparison()),
            () => Responses.Status(HttpStatusCode.NoContent)
        );

        BranchDeleteResult result = await this.DeleteAsync(upstream);

        AssertDeleted(upstream: upstream, result: result);
    }

    [Fact]
    public async Task RulesetsTheRepositoryCannotHaveAreNoRulesetAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.StatusWithJson(statusCode: HttpStatusCode.Forbidden, json: RULESETS_UNAVAILABLE),
            () => Responses.Json(NO_PULL_REQUESTS),
            () => Responses.Json(Comparison()),
            () => Responses.Status(HttpStatusCode.NoContent)
        );

        BranchDeleteResult result = await this.DeleteAsync(upstream);

        AssertDeleted(upstream: upstream, result: result);
    }

    [Fact]
    public async Task RulesetsThatCannotBeReadForAnotherReasonFailAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () =>
                Responses.StatusWithJson(
                    statusCode: HttpStatusCode.Forbidden,
                    json: """{"message":"Resource not accessible by integration"}"""
                )
        );

        BranchDeleteFailedException exception = await this.DeleteThrowsAsync<BranchDeleteFailedException>(
            upstream: upstream,
            message: CHECK_FAILED
        );

        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task TheHeadOfAnOpenPullRequestIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () =>
                Responses.Json(
                    JsonArray(PullRequest(number: "3", state: "closed"), PullRequest(number: "12", state: "open"))
                )
        );

        await this.DeleteRefusedAsync(
            upstream: upstream,
            rule: "open pull request",
            reason: "it is the head of the open pull request #12; close it with pr_close first"
        );

        AssertRequests(upstream, RepositoryUri, BranchUri, RulesUri, PullsUri);
    }

    [Fact]
    public async Task PullRequestsFromAnotherRepositoryOrBranchAreNotThisBranchsAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () =>
                Responses.Json(
                    JsonArray(
                        PullRequest(number: "12", state: "open", headRepository: "fork/credfeto-workflow-mcp"),
                        PullRequest(number: "13", state: "open", headRef: "feat/217-DELETE"),
                        PullRequest(number: "14", state: "closed", headRepository: "fork/credfeto-workflow-mcp")
                    )
                ),
            () => Responses.Json(Comparison(Sha(1)))
        );

        await this.DeleteRefusedAsync(
            upstream: upstream,
            rule: "unreviewed commits",
            reason: "the commits " + Sha(1) + " are not on main and are in no closed or merged pull request"
        );

        AssertRequests(upstream, RepositoryUri, BranchUri, RulesUri, PullsUri, CompareUri);
    }

    [Fact]
    public async Task TheHeadRepositoryIsMatchedWhateverItsCaseAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () =>
                Responses.Json(
                    JsonArray(
                        PullRequest(number: "7", state: "closed", headRepository: "Credfeto/Credfeto-Workflow-MCP")
                    )
                ),
            () => Responses.Json(Comparison(Sha(1))),
            () => Responses.Json(Commits(Sha(1))),
            () => Responses.Status(HttpStatusCode.NoContent)
        );

        BranchDeleteResult result = await this.DeleteAsync(upstream);

        AssertDeleted(upstream: upstream, result: result);
    }

    [Fact]
    public async Task CommitsNoClosedPullRequestCarriedAreRefusedByNameAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(JsonArray(PullRequest(number: "7", state: "closed"))),
            () => Responses.Json(Comparison(Sha(1), Sha(2), Sha(3))),
            () => Responses.Json(Commits(Sha(2), Sha(9)))
        );

        await this.DeleteRefusedAsync(
            upstream: upstream,
            rule: "unreviewed commits",
            reason: "the commits "
                + Sha(1)
                + ", "
                + Sha(3)
                + " are not on main and are in no closed or merged pull request"
        );

        AssertRequests(upstream, RepositoryUri, BranchUri, RulesUri, PullsUri, CompareUri, PullCommitsUri(7));
    }

    [Theory]
    [InlineData(10, "")]
    [InlineData(11, " and 1 more")]
    [InlineData(13, " and 3 more")]
    public async Task OnlyTheFirstTenUnreviewedCommitsAreNamedAsync(int count, string more)
    {
        string[] shas = [.. Enumerable.Range(start: 1, count: count).Select(Sha)];
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(NO_PULL_REQUESTS),
            () => Responses.Json(Comparison(shas))
        );

        await this.DeleteRefusedAsync(
            upstream: upstream,
            rule: "unreviewed commits",
            reason: "the commits "
                + string.Join(separator: ", ", values: shas.Take(10))
                + more
                + " are not on main and are in no closed or merged pull request"
        );
    }

    [Fact]
    public async Task CommitsSpreadOverSeveralClosedPullRequestsAreAllReviewedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () =>
                Responses.Json(
                    JsonArray(
                        PullRequest(number: "7", state: "closed"),
                        PullRequest(number: "8", state: "closed"),
                        PullRequest(number: "9", state: "closed")
                    )
                ),
            () => Responses.Json(Comparison(Sha(1), Sha(2))),
            () => Responses.Json(Commits(Sha(2))),
            () => Responses.Json(Commits(Sha(1))),
            () => Responses.Status(HttpStatusCode.NoContent)
        );

        BranchDeleteResult result = await this.DeleteAsync(upstream);

        AssertDeleted(upstream: upstream, result: result);
        AssertRequests(
            upstream,
            RepositoryUri,
            BranchUri,
            RulesUri,
            PullsUri,
            CompareUri,
            PullCommitsUri(7),
            PullCommitsUri(8),
            DeleteUri
        );
    }

    [Fact]
    public async Task EveryPageOfTheComparisonIsReadAsync()
    {
        string secondPage = CompareUri.AbsoluteUri + "&page=2";
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(NO_PULL_REQUESTS),
            () =>
                Responses.Json(
                    json: ComparisonTotalling(totalCommits: "2", Sha(1)),
                    nextLink: "<" + secondPage + ">; rel=\"next\""
                ),
            () => Responses.Json(ComparisonTotalling(totalCommits: "2", Sha(2)))
        );

        await this.DeleteRefusedAsync(
            upstream: upstream,
            rule: "unreviewed commits",
            reason: "the commits "
                + Sha(1)
                + ", "
                + Sha(2)
                + " are not on main and are in no closed or merged pull request"
        );

        Assert.Equal(expected: new Uri(secondPage), actual: upstream.Requests[^1].RequestUri);
    }

    [Theory]
    [InlineData("""{"total_commits":2,"commits":[{"sha":"0000000000000000000000000000000000000001"}]}""")]
    [InlineData("""{"total_commits":0,"commits":[{"sha":"0000000000000000000000000000000000000001"}]}""")]
    [InlineData("""{"total_commits":null,"commits":[]}""")]
    [InlineData("""{"commits":[]}""")]
    [InlineData("""{"total_commits":1,"commits":[{"sha":"not-a-sha"}]}""")]
    [InlineData("""{"total_commits":1,"commits":[null]}""")]
    public async Task AComparisonThatCannotBeTrustedFailsAsync(string comparison)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(NO_PULL_REQUESTS),
            () => Responses.Json(comparison)
        );

        BranchDeleteFailedException exception = await this.DeleteThrowsAsync<BranchDeleteFailedException>(
            upstream: upstream,
            message: CHECK_FAILED
        );

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task PagesOfTheComparisonThatDisagreeOnTheTotalFailAsync()
    {
        string secondPage = CompareUri.AbsoluteUri + "&page=2";
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(NO_PULL_REQUESTS),
            () =>
                Responses.Json(
                    json: ComparisonTotalling(totalCommits: "2", Sha(1)),
                    nextLink: "<" + secondPage + ">; rel=\"next\""
                ),
            () => Responses.Json(ComparisonTotalling(totalCommits: "3", Sha(2)))
        );

        await this.DeleteThrowsAsync<BranchDeleteFailedException>(upstream: upstream, message: CHECK_FAILED);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData(
        """[{"number":1,"state":"draft","head":{"ref":"feat/217-delete","repo":{"full_name":"credfeto/credfeto-workflow-mcp"}}}]"""
    )]
    [InlineData(
        """[{"number":1,"head":{"ref":"feat/217-delete","repo":{"full_name":"credfeto/credfeto-workflow-mcp"}}}]"""
    )]
    [InlineData(
        """[{"number":0,"state":"open","head":{"ref":"feat/217-delete","repo":{"full_name":"credfeto/credfeto-workflow-mcp"}}}]"""
    )]
    [InlineData(
        """[{"state":"open","head":{"ref":"feat/217-delete","repo":{"full_name":"credfeto/credfeto-workflow-mcp"}}}]"""
    )]
    public async Task PullRequestsThatCannotBeTrustedFailAsync(string pullRequests)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(pullRequests)
        );

        BranchDeleteFailedException exception = await this.DeleteThrowsAsync<BranchDeleteFailedException>(
            upstream: upstream,
            message: CHECK_FAILED
        );

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task AClosedPullRequestWithoutAValidNumberFailsAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody()),
            () => Responses.Json(NO_RULES),
            () => Responses.Json(JsonArray(PullRequest(number: "-1", state: "closed"))),
            () => Responses.Json(Comparison(Sha(1)))
        );

        await this.DeleteThrowsAsync<BranchDeleteFailedException>(upstream: upstream, message: CHECK_FAILED);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"-main\"")]
    public async Task ARepositoryWithoutAUsableDefaultBranchFailsAsync(string defaultBranch)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody(defaultBranch: defaultBranch)),
            () => Responses.Json(BranchBody())
        );

        await this.DeleteThrowsAsync<BranchDeleteFailedException>(upstream: upstream, message: CHECK_FAILED);
    }

    [Fact]
    public async Task ABranchWithoutItsProtectedFlagFailsAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Json(BranchBody(isProtected: "null"))
        );

        BranchDeleteFailedException exception = await this.DeleteThrowsAsync<BranchDeleteFailedException>(
            upstream: upstream,
            message: CHECK_FAILED
        );

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task AMissingRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Status(HttpStatusCode.NotFound));

        await this.DeleteThrowsAsync<RepositoryNotFoundException>(
            upstream: upstream,
            message: "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
        );

        AssertRequests(upstream, RepositoryUri);
    }

    [Fact]
    public async Task AMissingBranchIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            () => Responses.Json(RepositoryBody()),
            () => Responses.Status(HttpStatusCode.NotFound)
        );

        await this.DeleteThrowsAsync<BranchNotFoundException>(
            upstream: upstream,
            message: "the branch " + BRANCH + " was not found in " + REPOSITORY
        );

        AssertRequests(upstream, RepositoryUri, BranchUri);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task AnyReadThatFailsRefusesTheDeleteAsync(int failing)
    {
        List<Func<HttpResponseMessage>> responses = ReadsOfAReviewedBranch();
        responses[failing] = () => Responses.Status(HttpStatusCode.InternalServerError);
        using RecordingHttpMessageHandler upstream = Respond([.. responses]);

        BranchDeleteFailedException exception = await this.DeleteThrowsAsync<BranchDeleteFailedException>(
            upstream: upstream,
            message: CHECK_FAILED
        );

        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(expected: failing + 1, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ADeleteThatFailsIsReportedAsMaybeAppliedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond([
            .. ReadsOfAReviewedBranch(),
            () => Responses.Status(HttpStatusCode.UnprocessableEntity),
        ]);

        BranchDeleteFailedException exception = await Assert.ThrowsAsync<BranchDeleteFailedException>(() =>
            this.DeleteAsync(upstream)
        );

        Assert.Equal(expected: DELETE_FAILED, actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(expected: DeleteUri, actual: upstream.Requests[^1].RequestUri);
    }

    [Theory]
    [InlineData("credfeto", BRANCH, "repository")]
    [InlineData(REPOSITORY, "HEAD", "branch")]
    [InlineData(REPOSITORY, "feat..x", "branch")]
    public async Task InvalidArgumentsAreRefusedBeforeAnyReadAsync(
        string repository,
        string branch,
        string parameterName
    )
    {
        using RecordingHttpMessageHandler upstream = Respond();

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.DeleteAsync(upstream: upstream, repository: repository, branch: branch)
        );

        Assert.Equal(expected: parameterName, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }
}
