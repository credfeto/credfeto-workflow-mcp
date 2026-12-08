using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Assignees;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Assignees;

public sealed class AssigneeFallbackWriterTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int ISSUE = 47;
    private const string COULD_NOT_ASSIGN = "could not assign octocat to " + REPOSITORY + "#47 with the board token";

    private static readonly Uri AssigneesUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/47/assignees"
    );

    private static HttpResponseMessage Answered(int number)
    {
        return Responses.StatusWithJson(
            statusCode: HttpStatusCode.Created,
            json: "{\"number\":"
                + number.ToString(CultureInfo.InvariantCulture)
                + ",\"assignees\":[{\"login\":\"credfeto\"},null,{\"login\":null},{\"login\":\"octocat\"}]}"
        );
    }

    [Fact]
    public async Task AddsTheAssigneeAndReturnsTheOnesGitHubKeptAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(ISSUE));

        IReadOnlyList<string> assignees = await this.AssignAsync(
            upstream: upstream,
            repository: REPOSITORY,
            issue: ISSUE,
            login: "octocat"
        );

        Assert.Equal(expected: ["credfeto", "octocat"], actual: assignees, comparer: StringComparer.Ordinal);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Post, actual: request.Method);
        Assert.Equal(expected: AssigneesUri, actual: request.RequestUri);
        Assert.Equal(expected: """{"assignees":["octocat"]}""", actual: request.Body);
    }

    [Fact]
    public async Task AnAnswerForAnotherIssueIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(48));

        AssigneeWriteException exception = await Assert.ThrowsAsync<AssigneeWriteException>(() =>
            this.AssignAsync(upstream: upstream, repository: REPOSITORY, issue: ISSUE, login: "octocat")
        );

        Assert.Equal(expected: COULD_NOT_ASSIGN, actual: exception.Message);
        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task HttpFailureIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.Forbidden));

        AssigneeWriteException exception = await Assert.ThrowsAsync<AssigneeWriteException>(() =>
            this.AssignAsync(upstream: upstream, repository: REPOSITORY, issue: ISSUE, login: "octocat")
        );

        Assert.Equal(expected: COULD_NOT_ASSIGN, actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Theory]
    [InlineData("credfeto", 47, "octocat", "repository")]
    [InlineData(REPOSITORY, 0, "octocat", "issue")]
    [InlineData(REPOSITORY, 47, "octo cat", "login")]
    public async Task AnInvalidTargetIsRefusedBeforeAnyRequestAsync(
        string repository,
        int issue,
        string login,
        string parameter
    )
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(ISSUE));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.AssignAsync(upstream: upstream, repository: repository, issue: issue, login: login)
        );

        Assert.Equal(expected: parameter, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("github_pat_board", "octocat", true)]
    [InlineData("github_pat_board", "OctoCat", true)]
    [InlineData("github_pat_board", "someone-else", false)]
    [InlineData(null, "octocat", false)]
    public void IsAllowedNeedsTheBoardTokenAndAnAllowedLogin(string? token, string login, bool expected)
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(ISSUE));

        AssigneeFallbackWriter writer = this.CreateWriter(upstream: upstream, token: token);

        Assert.Equal(expected: expected, actual: writer.IsAllowed(login));
    }

    private Task<IReadOnlyList<string>> AssignAsync(
        HttpMessageHandler upstream,
        string repository,
        int issue,
        string login
    )
    {
        return this.CreateWriter(upstream)
            .AddAssigneeAsync(
                repository: repository,
                issue: issue,
                login: login,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private AssigneeFallbackWriter CreateWriter(HttpMessageHandler upstream, string? token = "github_pat_board")
    {
        IOptions<GitHubOptions> options = Options.Create(
            new GitHubOptions
            {
                Board = new GitHubBoardOptions { Token = token },
                Claim = new GitHubClaimOptions { Allowed = ["octocat"] },
            }
        );

        GitHubRestClient client = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(
                upstream: upstream,
                httpClientName: GitHubSetup.BoardHttpClientName
            ),
            options: options,
            httpClientName: GitHubSetup.BoardHttpClientName,
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(restClient: client, options: options);
    }
}
