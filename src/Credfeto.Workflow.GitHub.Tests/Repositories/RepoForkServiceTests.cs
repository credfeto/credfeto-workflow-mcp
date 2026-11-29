using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Repositories;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Repositories;

public sealed class RepoForkServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string LOGIN = "agent";
    private const string FORK = LOGIN + "/credfeto-workflow-mcp";
    private const string CLONE_URL = "https://github.com/" + FORK + ".git";
    private const string USER_URI = GitHubServices.ApiBaseUrl + "user";
    private const string CALLER_REPOSITORY_URI = GitHubServices.ApiBaseUrl + "repos/" + FORK;
    private const string FORKS_URI = GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/forks";
    private const string FAILED = "could not fork the repository " + REPOSITORY;
    private const string REQUEST_FAILED =
        "the fork request for " + REPOSITORY + " failed, and may still have reached GitHub";
    private const string UNEXPECTED =
        "unexpected result for the fork of " + REPOSITORY + ", which may have been created";
    private const string CREATED_MESSAGE =
        "; GitHub creates the fork in the background, so it can take a few minutes before it can be cloned";

    [Theory]
    [InlineData("")]
    [InlineData("credfeto")]
    [InlineData("credfeto/name/extra")]
    public async Task InvalidRepositoryIsRejectedWithoutRequestAsync(string repository)
    {
        using RecordingHttpMessageHandler upstream = Respond();

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ForkAsync(upstream: upstream, repository: repository)
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ANewForkIsCreatedAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            static () => Responses.Status(HttpStatusCode.NotFound),
            static () => Forking(Repository(fullName: FORK, cloneUrl: CLONE_URL))
        );

        RepoForkResult result = await this.ForkAsync(upstream);

        Assert.Equal(expected: Created(fork: FORK, cloneUrl: CLONE_URL), actual: result);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertRequest(request: upstream.Requests[0], method: HttpMethod.Get, uri: USER_URI);
        AssertRequest(request: upstream.Requests[1], method: HttpMethod.Get, uri: CALLER_REPOSITORY_URI);
        AssertRequest(request: upstream.Requests[2], method: HttpMethod.Post, uri: FORKS_URI);
        Assert.Equal(expected: "{}", actual: upstream.Requests[2].Body);
    }

    [Theory]
    [InlineData(REPOSITORY)]
    [InlineData("Credfeto/Credfeto-Workflow-MCP")]
    public async Task AnExistingForkIsReportedWithoutForkingAgainAsync(string parent)
    {
        List<RepoForkResult> results = [];

        for (int call = 0; call < 2; ++call)
        {
            using RecordingHttpMessageHandler upstream = Respond(
                static () => User(LOGIN),
                () => Responses.Json(Repository(fullName: FORK, cloneUrl: CLONE_URL, fork: "true", parent: parent))
            );

            results.Add(await this.ForkAsync(upstream));

            Assert.Equal(expected: 2, actual: upstream.Requests.Count);
            Assert.DoesNotContain(collection: upstream.Requests, filter: static r => r.Method == HttpMethod.Post);
        }

        RepoForkResult expected = new(
            Outcome: RepoForkOutcome.Existing,
            Message: FORK + " is already a fork of " + REPOSITORY,
            Fork: FORK,
            CloneUrl: new(CLONE_URL),
            Rule: null
        );
        Assert.Equal(expected: expected, actual: results[0]);
        Assert.Equal(expected: expected, actual: results[1]);
    }

    [Fact]
    public async Task ARenamedForkIsTakenFromTheForkResponseAsync()
    {
        const string renamed = LOGIN + "/renamed-fork";
        const string renamedCloneUrl = "https://github.com/" + renamed + ".git";

        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            static () => Responses.Status(HttpStatusCode.NotFound),
            static () => Forking(Repository(fullName: renamed, cloneUrl: renamedCloneUrl))
        );

        RepoForkResult result = await this.ForkAsync(upstream);

        Assert.Equal(expected: Created(fork: renamed, cloneUrl: renamedCloneUrl), actual: result);
    }

    [Theory]
    [InlineData("false", "null")]
    [InlineData("true", "null")]
    [InlineData("true", "{\"full_name\":null}")]
    [InlineData("true", "{\"full_name\":\"someone/credfeto-workflow-mcp\"}")]
    public async Task ACallerRepositoryThatIsNotAForkOfTheRepositoryIsForkedAsync(string fork, string parent)
    {
        const string created = LOGIN + "/credfeto-workflow-mcp-1";
        const string createdCloneUrl = "https://github.com/" + created + ".git";

        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            () => Responses.Json(RepositoryWithRawParent(fork: fork, parent: parent)),
            static () => Forking(Repository(fullName: created, cloneUrl: createdCloneUrl))
        );

        RepoForkResult result = await this.ForkAsync(upstream);

        Assert.Equal(expected: Created(fork: created, cloneUrl: createdCloneUrl), actual: result);
        Assert.Equal(expected: HttpMethod.Post, actual: upstream.Requests[^1].Method);
    }

    [Theory]
    [InlineData("credfeto")]
    [InlineData("Credfeto")]
    [InlineData("CREDFETO")]
    public async Task TheCallersOwnRepositoryIsRefusedWithoutForkingAsync(string login)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => User(login));

        RepoForkResult result = await this.ForkAsync(upstream);

        Assert.Equal(
            expected: new RepoForkResult(
                Outcome: RepoForkOutcome.Refused,
                Message: "fork refused: the caller owns the repository",
                Fork: null,
                CloneUrl: null,
                Rule: "the caller owns the repository"
            ),
            actual: result
        );
        RecordedRequest request = Assert.Single(upstream.Requests);
        AssertRequest(request: request, method: HttpMethod.Get, uri: USER_URI);
    }

    [Fact]
    public async Task AMissingRepositoryIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            static () => Responses.Status(HttpStatusCode.NotFound),
            static () => Responses.Status(HttpStatusCode.NotFound)
        );

        RepoForkResult result = await this.ForkAsync(upstream);

        Assert.Equal(
            expected: new RepoForkResult(
                Outcome: RepoForkOutcome.NotFound,
                Message: "the repository " + REPOSITORY + " was not found, or the caller cannot see it",
                Fork: null,
                CloneUrl: null,
                Rule: null
            ),
            actual: result
        );
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AFailedUserReadIsAFailureAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Status(statusCode));

        RepoForkFailedException exception = await this.ForkFailedAsync(upstream: upstream, message: FAILED);

        Assert.IsType<HttpRequestException>(exception.InnerException, exactMatch: false);
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("{\"login\":null}")]
    [InlineData("{\"login\":\"\"}")]
    [InlineData("{\"login\":\"../other\"}")]
    [InlineData("{\"login\":\"agent[bot]\"}")]
    public async Task AnInvalidLoginIsAFailureAsync(string user)
    {
        using RecordingHttpMessageHandler upstream = Respond(() => Responses.Json(user));

        RepoForkFailedException exception = await this.ForkFailedAsync(upstream: upstream, message: FAILED);

        Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AFailedCallerRepositoryReadIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            static () => Responses.Status(HttpStatusCode.InternalServerError)
        );

        _ = await this.ForkFailedAsync(upstream: upstream, message: FAILED);

        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData(null, CLONE_URL)]
    [InlineData(FORK, null)]
    [InlineData(FORK, "http://github.com/" + FORK + ".git")]
    [InlineData("not-a-repository", CLONE_URL)]
    public async Task AnInvalidExistingForkIsAFailureAsync(string? fullName, string? cloneUrl)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            () => Responses.Json(Repository(fullName: fullName, cloneUrl: cloneUrl, fork: "true", parent: REPOSITORY))
        );

        RepoForkFailedException exception = await this.ForkFailedAsync(upstream: upstream, message: FAILED);

        Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AFailedForkRequestIsAFailureAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            static () => Responses.Status(HttpStatusCode.NotFound),
            () => Responses.Status(statusCode)
        );

        RepoForkFailedException exception = await this.ForkFailedAsync(upstream: upstream, message: REQUEST_FAILED);

        Assert.IsType<HttpRequestException>(exception.InnerException, exactMatch: false);
    }

    [Fact]
    public async Task AnUnreadableForkResponseIsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            static () => Responses.Status(HttpStatusCode.NotFound),
            static () => Forking("not json")
        );

        RepoForkFailedException exception = await this.ForkFailedAsync(upstream: upstream, message: REQUEST_FAILED);

        Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Theory]
    [InlineData(null, CLONE_URL)]
    [InlineData(FORK, null)]
    [InlineData(FORK, "not a url")]
    [InlineData(FORK, "ssh://github.com/" + FORK + ".git")]
    [InlineData("agent/fork\nInjected", CLONE_URL)]
    public async Task AnInvalidForkResponseIsAFailureAsync(string? fullName, string? cloneUrl)
    {
        using RecordingHttpMessageHandler upstream = Respond(
            static () => User(LOGIN),
            static () => Responses.Status(HttpStatusCode.NotFound),
            () => Forking(Repository(fullName: fullName, cloneUrl: cloneUrl))
        );

        RepoForkFailedException exception = await this.ForkFailedAsync(upstream: upstream, message: UNEXPECTED);

        Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    private async Task<RepoForkFailedException> ForkFailedAsync(RecordingHttpMessageHandler upstream, string message)
    {
        RepoForkFailedException exception = await Assert.ThrowsAsync<RepoForkFailedException>(() =>
            this.ForkAsync(upstream)
        );

        Assert.Equal(expected: message, actual: exception.Message);

        return exception;
    }

    private async Task<RepoForkResult> ForkAsync(RecordingHttpMessageHandler upstream, string repository = REPOSITORY)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return await new RepoForkService(rest).ForkAsync(
            repository: repository,
            cancellationToken: this.CancellationToken()
        );
    }

    private static RepoForkResult Created(string fork, string cloneUrl)
    {
        return new(
            Outcome: RepoForkOutcome.Created,
            Message: "Forked " + REPOSITORY + " into " + fork + CREATED_MESSAGE,
            Fork: fork,
            CloneUrl: new(cloneUrl),
            Rule: null
        );
    }

    private static void AssertRequest(RecordedRequest request, HttpMethod method, string uri)
    {
        Assert.Equal(expected: method, actual: request.Method);
        Assert.Equal(expected: new Uri(uri), actual: request.RequestUri);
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

    private static HttpResponseMessage User(string login)
    {
        return Responses.Json("{\"login\":" + JsonString(login) + "}");
    }

    private static HttpResponseMessage Forking(string json)
    {
        return Responses.StatusWithJson(statusCode: HttpStatusCode.Accepted, json: json);
    }

    private static string Repository(string? fullName, string? cloneUrl, string fork = "true", string? parent = null)
    {
        return RepositoryWithRawParent(
            fork: fork,
            parent: "{\"full_name\":" + JsonString(parent) + "}",
            fullName: fullName,
            cloneUrl: cloneUrl
        );
    }

    private static string RepositoryWithRawParent(
        string fork,
        string parent,
        string? fullName = FORK,
        string? cloneUrl = CLONE_URL
    )
    {
        return "{\"full_name\":"
            + JsonString(fullName)
            + ",\"clone_url\":"
            + JsonString(cloneUrl)
            + ",\"fork\":"
            + fork
            + ",\"parent\":"
            + parent
            + "}";
    }

    private static string JsonString(string? value)
    {
        return value is null ? "null" : "\"" + JsonEncodedText.Encode(value) + "\"";
    }
}
