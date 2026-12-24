using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Configuration;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Labels;

public sealed class BoardLabelCreatorTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string BOARD_TOKEN = "github_pat_board";
    private const string COULD_NOT_CREATE = "could not create a label in " + REPOSITORY + " with the board token";

    private const string ALREADY_EXISTS = """
        {"message":"Validation Failed","errors":[{"resource":"Label","code":"already_exists","field":"name"}]}
        """;

    private static readonly Uri LabelsUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/labels");

    private static readonly Uri LabelsFileUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/contents/.github/labels.yml"
    );

    private static readonly StandardLabel Docs = new(Name: "docs", Colour: "abcdef", Description: "Documentation");

    [Fact]
    public async Task ALabelIsCreatedWithItsDefinitionAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            Responses.StatusWithJson(statusCode: HttpStatusCode.Created, json: """{"name":"docs"}""")
        );

        bool created = await this.CreateAsync(upstream: upstream, repository: REPOSITORY);

        Assert.True(condition: created, userMessage: "A 201 answer means the label was created");
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Post, actual: request.Method);
        Assert.Equal(expected: LabelsUri, actual: request.RequestUri);
        Assert.Equal(
            expected: """{"name":"docs","color":"abcdef","description":"Documentation"}""",
            actual: request.Body
        );
    }

    [Fact]
    public async Task ALabelThatAlreadyExistsIsNotReportedAsCreatedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            Responses.StatusWithJson(statusCode: HttpStatusCode.UnprocessableEntity, json: ALREADY_EXISTS)
        );

        bool created = await this.CreateAsync(upstream: upstream, repository: REPOSITORY);

        Assert.False(condition: created, userMessage: "A label that already exists was not created by this call");
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ACreateFailureIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.Forbidden));

        LabelWriteException exception = await Assert.ThrowsAsync<LabelWriteException>(() =>
            this.CreateAsync(upstream: upstream, repository: REPOSITORY)
        );

        Assert.Equal(expected: COULD_NOT_CREATE, actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task AnInvalidCreateAnswerIsWrappedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            Responses.StatusWithJson(statusCode: HttpStatusCode.Created, json: "null")
        );

        LabelWriteException exception = await Assert.ThrowsAsync<LabelWriteException>(() =>
            this.CreateAsync(upstream: upstream, repository: REPOSITORY)
        );

        Assert.Equal(expected: COULD_NOT_CREATE, actual: exception.Message);
        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Fact]
    public async Task TheLabelsFileIsReadFromTheDefaultBranchAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            Responses.WithContentType(body: "- name: docs\n", contentType: "application/vnd.github.raw")
        );

        string? text = await this.ReadAsync(upstream: upstream, repository: REPOSITORY);

        Assert.Equal(expected: "- name: docs\n", actual: text);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Get, actual: request.Method);
        Assert.Equal(expected: LabelsFileUri, actual: request.RequestUri);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AFileReadFailureIsNoFileAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Status(statusCode));

        string? text = await this.ReadAsync(upstream: upstream, repository: REPOSITORY);

        Assert.Null(text);
    }

    [Fact]
    public async Task AnInvalidRepositoryIsRefusedBeforeACreateAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.Created));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateAsync(upstream: upstream, repository: "credfeto")
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AnInvalidRepositoryIsRefusedBeforeAFileReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.OK));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ReadAsync(upstream: upstream, repository: "credfeto")
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(BOARD_TOKEN, true)]
    public void IsConfiguredFollowsTheBoardToken(string? token, bool expected)
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.OK));

        BoardLabelCreator creator = this.CreateCreator(upstream: upstream, token: token);

        Assert.Equal(expected: expected, actual: creator.IsConfigured);
    }

    private Task<bool> CreateAsync(HttpMessageHandler upstream, string repository)
    {
        return this.CreateCreator(upstream: upstream, token: BOARD_TOKEN)
            .CreateLabelAsync(repository: repository, label: Docs, cancellationToken: this.CancellationToken())
            .AsTask();
    }

    private Task<string?> ReadAsync(HttpMessageHandler upstream, string repository)
    {
        return this.CreateCreator(upstream: upstream, token: BOARD_TOKEN)
            .ReadLabelsFileAsync(repository: repository, cancellationToken: this.CancellationToken())
            .AsTask();
    }

    private BoardLabelCreator CreateCreator(HttpMessageHandler upstream, string? token)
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
