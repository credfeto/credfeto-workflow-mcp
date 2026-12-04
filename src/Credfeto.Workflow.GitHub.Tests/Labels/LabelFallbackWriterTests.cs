using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Labels;

public sealed class LabelFallbackWriterTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int ISSUE = 47;
    private const string ISSUE_URL = "https://github.com/" + REPOSITORY + "/issues/47";
    private const string COULD_NOT_SET = "could not set the labels of " + REPOSITORY + "#47 with the board token";

    private static readonly Uri IssueUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/47");

    private static HttpResponseMessage Answered(int number)
    {
        return Responses.Json(
            "{\"number\":"
                + number.ToString(CultureInfo.InvariantCulture)
                + ",\"html_url\":\""
                + ISSUE_URL
                + "\",\"assignees\":[],\"labels\":[{\"name\":\"bug\"},null,{\"name\":null},{\"name\":\"Low\"}]}"
        );
    }

    [Fact]
    public async Task ReplacesTheLabelsAndReturnsTheOnesGitHubAppliedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(ISSUE));

        IReadOnlyList<string> applied = await this.SetAsync(upstream: upstream, repository: REPOSITORY, issue: ISSUE);

        Assert.Equal(expected: ["bug", "Low"], actual: applied);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Patch, actual: request.Method);
        Assert.Equal(expected: IssueUri, actual: request.RequestUri);
        Assert.Equal(expected: """{"labels":["bug","Low"]}""", actual: request.Body);
    }

    [Fact]
    public async Task AnAnswerForAnotherIssueIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(48));

        LabelWriteException exception = await Assert.ThrowsAsync<LabelWriteException>(() =>
            this.SetAsync(upstream: upstream, repository: REPOSITORY, issue: ISSUE)
        );

        Assert.Equal(expected: COULD_NOT_SET, actual: exception.Message);
        GitHubInvalidResponseException inner = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Equal(expected: "GitHub answered for a different issue", actual: inner.Message);
    }

    [Fact]
    public async Task HttpFailureIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.Forbidden));

        LabelWriteException exception = await Assert.ThrowsAsync<LabelWriteException>(() =>
            this.SetAsync(upstream: upstream, repository: REPOSITORY, issue: ISSUE)
        );

        Assert.Equal(expected: COULD_NOT_SET, actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Theory]
    [InlineData("credfeto", 47, "repository")]
    [InlineData(REPOSITORY, 0, "issue")]
    [InlineData(REPOSITORY, -1, "issue")]
    public async Task AnInvalidTargetIsRefusedBeforeAnyRequestAsync(string repository, int issue, string parameter)
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(ISSUE));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.SetAsync(upstream: upstream, repository: repository, issue: issue)
        );

        Assert.Equal(expected: parameter, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("github_pat_board", true)]
    public void IsConfiguredFollowsTheBoardToken(string? token, bool expected)
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Answered(ISSUE));

        LabelFallbackWriter writer = this.CreateWriter(upstream: upstream, token: token);

        Assert.Equal(expected: expected, actual: writer.IsConfigured);
    }

    private Task<IReadOnlyList<string>> SetAsync(HttpMessageHandler upstream, string repository, int issue)
    {
        return this.CreateWriter(upstream)
            .SetLabelsAsync(
                repository: repository,
                issue: issue,
                labels: ["bug", "Low"],
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private LabelFallbackWriter CreateWriter(HttpMessageHandler upstream, string? token = "github_pat_board")
    {
        IOptions<GitHubOptions> options = Options.Create(
            new GitHubOptions { Board = new GitHubBoardOptions { Token = token } }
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
