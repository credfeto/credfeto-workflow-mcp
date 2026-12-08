using System;
using System.Collections.Generic;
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

public sealed class ClaimLabelWriterTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int ISSUE = 47;
    private const string LABEL = "claimed-by:octocat";

    private const string ALREADY_EXISTS = """
        {"message":"Validation Failed","errors":[{"resource":"Label","code":"already_exists","field":"name"}]}
        """;

    private static readonly Uri RepositoryLabelsUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/labels"
    );

    private static readonly Uri IssueLabelsUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/47/labels"
    );

    private static readonly Uri ClaimLabelUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues/47/labels/claimed-by%3Aoctocat"
    );

    private static HttpResponseMessage Labels()
    {
        return Responses.Json("""[{"name":"Low"},null,{"name":null},{"name":"claimed-by:octocat"}]""");
    }

    private static HttpResponseMessage Created()
    {
        return Responses.StatusWithJson(statusCode: HttpStatusCode.Created, json: """{"name":"claimed-by:octocat"}""");
    }

    private static RecordingHttpMessageHandler Flow(params Func<HttpResponseMessage>[] responses)
    {
        return new(index =>
            index < responses.Length ? responses[index]() : throw new InvalidOperationException("Unexpected request")
        );
    }

    [Fact]
    public async Task AddCreatesTheLabelThenAddsItToTheIssueAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(Created, Labels);

        IReadOnlyList<string> labels = await this.CreateWriter(upstream)
            .AddAsync(repository: REPOSITORY, issue: ISSUE, label: LABEL, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: ["Low", LABEL], actual: labels, comparer: StringComparer.Ordinal);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        Assert.Equal(expected: HttpMethod.Post, actual: upstream.Requests[0].Method);
        Assert.Equal(expected: RepositoryLabelsUri, actual: upstream.Requests[0].RequestUri);
        Assert.Equal(
            expected: """{"name":"claimed-by:octocat","color":"c5def5","description":"Claimed by a contributor who cannot be assigned"}""",
            actual: upstream.Requests[0].Body
        );
        Assert.Equal(expected: HttpMethod.Post, actual: upstream.Requests[1].Method);
        Assert.Equal(expected: IssueLabelsUri, actual: upstream.Requests[1].RequestUri);
        Assert.Equal(expected: """{"labels":["claimed-by:octocat"]}""", actual: upstream.Requests[1].Body);
    }

    [Fact]
    public async Task AddUsesALabelTheRepositoryAlreadyHasAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(
            static () => Responses.StatusWithJson(statusCode: HttpStatusCode.UnprocessableEntity, json: ALREADY_EXISTS),
            Labels
        );

        IReadOnlyList<string> labels = await this.CreateWriter(upstream)
            .AddAsync(repository: REPOSITORY, issue: ISSUE, label: LABEL, cancellationToken: this.CancellationToken());

        Assert.Contains(expected: LABEL, collection: labels, comparer: StringComparer.Ordinal);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AddFailureIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(Created, static () =>
            Responses.Status(HttpStatusCode.Forbidden)
        );

        LabelWriteException exception = await Assert.ThrowsAsync<LabelWriteException>(() =>
            this.CreateWriter(upstream)
                .AddAsync(
                    repository: REPOSITORY,
                    issue: ISSUE,
                    label: LABEL,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "could not add the label 'claimed-by:octocat' to " + REPOSITORY + "#47 with the board token",
            actual: exception.Message
        );
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task RemoveDeletesTheLabelFromTheIssueAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => Responses.Json("""[{"name":"Low"}]"""));

        IReadOnlyList<string> labels = await this.CreateWriter(upstream)
            .RemoveAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                label: LABEL,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: ["Low"], actual: labels, comparer: StringComparer.Ordinal);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Delete, actual: request.Method);
        Assert.Equal(expected: ClaimLabelUri, actual: request.RequestUri);
    }

    [Fact]
    public async Task RemoveFailureIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = Flow(static () => Responses.Status(HttpStatusCode.NotFound));

        LabelWriteException exception = await Assert.ThrowsAsync<LabelWriteException>(() =>
            this.CreateWriter(upstream)
                .RemoveAsync(
                    repository: REPOSITORY,
                    issue: ISSUE,
                    label: LABEL,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "could not remove the label 'claimed-by:octocat' from " + REPOSITORY + "#47 with the board token",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("credfeto", 47, LABEL, "repository")]
    [InlineData(REPOSITORY, 0, LABEL, "issue")]
    [InlineData(REPOSITORY, 47, " ", "label")]
    public async Task AnInvalidTargetIsRefusedBeforeAnyRequestAsync(
        string repository,
        int issue,
        string label,
        string parameter
    )
    {
        using RecordingHttpMessageHandler upstream = Flow(Labels);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateWriter(upstream)
                .AddAsync(
                    repository: repository,
                    issue: issue,
                    label: label,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: parameter, actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("github_pat_board", "octocat", true)]
    [InlineData("github_pat_board", "OctoCat", true)]
    [InlineData("github_pat_board", "someone-else", false)]
    [InlineData(null, "octocat", false)]
    public void IsAllowedNeedsTheBoardTokenAndTheLogin(string? token, string login, bool expected)
    {
        using RecordingHttpMessageHandler upstream = Flow();

        ClaimLabelWriter writer = this.CreateWriter(upstream: upstream, token: token);

        Assert.Equal(expected: expected, actual: writer.IsAllowed(login));
        Assert.Equal(expected: token is not null, actual: writer.IsConfigured);
    }

    private ClaimLabelWriter CreateWriter(HttpMessageHandler upstream, string? token = "github_pat_board")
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
