using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Labels;

public sealed class RepositoryLabelEnsurerTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";

    private const string RAW = "application/vnd.github.raw";

    private const string ALREADY_EXISTS = """
        {"message":"Validation Failed","errors":[{"resource":"Label","code":"already_exists","field":"name"}]}
        """;

    private const string LABELS_FILE = """
        - name: Low
          color: "123456"
          description: Defined low
        - name: Bug
          color: d73a4a
        - name: docs
          color: abcdef
        - name: DOCS
          color: "000000"
        - name: extra
          color: "111111"
          description: Extra label
        """;

    private const string LOW_STANDARD = """{"name":"Low","color":"cc8899","description":"Low Priority"}""";

    private static readonly Uri LabelsUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/labels");

    private static readonly Uri LabelsListUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/labels?per_page=100"
    );

    private static readonly Uri LabelsFileUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/contents/.github/labels.yml"
    );

    private readonly IBoardLabelCreator _boardLabelCreator;

    public RepositoryLabelEnsurerTests()
    {
        // A substitute reports no board token unless a test configures one
        this._boardLabelCreator = GetSubstitute<IBoardLabelCreator>();
    }

    [Fact]
    public async Task NothingIsReadOrCreatedWhenEveryNeededLabelExistsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("""[{"name":"low"},{"name":"Bug"}]"""),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low", "bug"]);

        Assert.Empty(created);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Get, actual: request.Method);
        Assert.Equal(expected: LabelsListUri, actual: request.RequestUri);
    }

    [Fact]
    public async Task EveryMissingLabelTheFileDefinesIsCreatedWithTheNeededOnesFirstAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("""[{"name":"Bug"}]"""),
                1 => Responses.WithContentType(body: LABELS_FILE, contentType: RAW),
                2 => Created("Low"),
                3 => Created("custom"),
                4 => Created("docs"),
                5 => Created("extra"),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(
            upstream: upstream,
            neededLabels: ["Low", "custom", "low"]
        );

        Assert.Equal(expected: ["Low", "custom", "docs", "extra"], actual: created);
        Assert.Equal(expected: 6, actual: upstream.Requests.Count);
        Assert.Equal(expected: LabelsFileUri, actual: upstream.Requests[1].RequestUri);
        AssertCreateRequest(
            request: upstream.Requests[2],
            json: """{"name":"Low","color":"123456","description":"Defined low"}"""
        );
        AssertCreateRequest(request: upstream.Requests[3], json: """{"name":"custom"}""");
        AssertCreateRequest(
            request: upstream.Requests[4],
            json: """{"name":"docs","color":"abcdef","description":""}"""
        );
        AssertCreateRequest(
            request: upstream.Requests[5],
            json: """{"name":"extra","color":"111111","description":"Extra label"}"""
        );
    }

    [Fact]
    public async Task ANeededStandardLabelTheFileDoesNotDefineIsCreatedWithItsStandardDefinitionAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.WithContentType(body: "- name: docs\n  color: abcdef\n", contentType: RAW),
                2 => Created("Low"),
                3 => Created("docs"),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Equal(expected: ["Low", "docs"], actual: created);
        AssertCreateRequest(request: upstream.Requests[2], json: LOW_STANDARD);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task WithoutALabelsFileOnlyTheNeededLabelIsCreatedAsync(HttpStatusCode statusCode)
    {
        this.BoardTokenIsConfigured();
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(statusCode),
                2 => Created("Low"),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Equal(expected: ["Low"], actual: created);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertCreateRequest(request: upstream.Requests[2], json: LOW_STANDARD);
        await this.DidNotReadTheFileWithTheBoardTokenAsync();
    }

    [Fact]
    public async Task AnUnparseableLabelsFileCreatesOnlyTheNeededLabelAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.WithContentType(body: "labels:\n  - name: docs\n", contentType: RAW),
                2 => Created("Low"),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Equal(expected: ["Low"], actual: created);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        AssertCreateRequest(request: upstream.Requests[2], json: LOW_STANDARD);
    }

    [Fact]
    public async Task ALabelsFileTheCallerIsRefusedIsReadWithTheBoardTokenAsync()
    {
        this.BoardTokenIsConfigured();
        this._boardLabelCreator.ReadLabelsFileAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns("- name: docs\n  color: abcdef\n");
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.Forbidden),
                2 => Created("Low"),
                3 => Created("docs"),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Equal(expected: ["Low", "docs"], actual: created);
        Assert.Equal(expected: 4, actual: upstream.Requests.Count);
        await this
            ._boardLabelCreator.Received(1)
            .ReadLabelsFileAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ALabelsFileTheCallerIsRefusedWithoutABoardTokenCreatesOnlyTheNeededLabelAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.Forbidden),
                2 => Created("Low"),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Equal(expected: ["Low"], actual: created);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
        await this.DidNotReadTheFileWithTheBoardTokenAsync();
    }

    [Fact]
    public async Task ALabelThatAlreadyExistsIsNotReportedAsCreatedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.NotFound),
                2 => Responses.StatusWithJson(statusCode: HttpStatusCode.UnprocessableEntity, json: ALREADY_EXISTS),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Empty(created);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ALabelTheCallerIsRefusedIsCreatedWithTheBoardTokenAsync(HttpStatusCode statusCode)
    {
        this.BoardTokenIsConfigured();
        this._boardLabelCreator.CreateLabelAsync(
                repository: Arg.Any<string>(),
                label: Arg.Any<StandardLabel>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(true);
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.NotFound),
                2 => Responses.Status(statusCode),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["low"]);

        Assert.Equal(expected: ["low"], actual: created);
        await this
            ._boardLabelCreator.Received(1)
            .CreateLabelAsync(
                repository: REPOSITORY,
                label: new StandardLabel(Name: "low", Colour: "cc8899", Description: "Low Priority"),
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task ALabelTheBoardTokenFindsAlreadyExistsIsNotReportedAsCreatedAsync()
    {
        this.BoardTokenIsConfigured();
        this._boardLabelCreator.CreateLabelAsync(
                repository: Arg.Any<string>(),
                label: Arg.Any<StandardLabel>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(false);
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.NotFound),
                2 => Responses.Status(HttpStatusCode.Forbidden),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Empty(created);
    }

    [Fact]
    public async Task ANeededLabelRefusedWithoutABoardTokenFailsWithTheCallersErrorAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.NotFound),
                2 => Responses.Status(HttpStatusCode.Forbidden),
                _ => Unexpected(index),
            }
        );

        RepositoryLabelsException exception = await Assert.ThrowsAsync<RepositoryLabelsException>(() =>
            this.EnsureAsync(upstream: upstream, neededLabels: ["Low"])
        );

        Assert.Equal(expected: "could not create the label 'Low' in " + REPOSITORY, actual: exception.Message);
        HttpRequestException inner = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(expected: HttpStatusCode.Forbidden, actual: inner.StatusCode);
        await this.DidNotCreateWithTheBoardTokenAsync();
    }

    [Fact]
    public async Task ANonStandardLabelIsNeverCreatedWithTheBoardTokenAsync()
    {
        this.BoardTokenIsConfigured();
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.NotFound),
                2 => Responses.Status(HttpStatusCode.Forbidden),
                _ => Unexpected(index),
            }
        );

        RepositoryLabelsException exception = await Assert.ThrowsAsync<RepositoryLabelsException>(() =>
            this.EnsureAsync(upstream: upstream, neededLabels: ["custom"])
        );

        Assert.Equal(expected: "could not create the label 'custom' in " + REPOSITORY, actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
        AssertCreateRequest(request: upstream.Requests[2], json: """{"name":"custom"}""");
        await this.DidNotCreateWithTheBoardTokenAsync();
    }

    [Fact]
    public async Task ANeededLabelTheBoardTokenCannotCreateFailsWithTheBoardErrorAsync()
    {
        this.BoardTokenIsConfigured();
        LabelWriteException failure = new("could not create a label in " + REPOSITORY + " with the board token");
        this._boardLabelCreator.CreateLabelAsync(
                repository: Arg.Any<string>(),
                label: Arg.Any<StandardLabel>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.Status(HttpStatusCode.NotFound),
                2 => Responses.Status(HttpStatusCode.Forbidden),
                _ => Unexpected(index),
            }
        );

        RepositoryLabelsException exception = await Assert.ThrowsAsync<RepositoryLabelsException>(() =>
            this.EnsureAsync(upstream: upstream, neededLabels: ["Low"])
        );

        Assert.Equal(expected: "could not create the label 'Low' in " + REPOSITORY, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    [Fact]
    public async Task AFailureDoesNotStopTheRestAndOnlyANeededLabelFailsTheCallAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("[]"),
                1 => Responses.WithContentType(body: LABELS_FILE, contentType: RAW),
                2 => Responses.Status(HttpStatusCode.InternalServerError),
                3 => Responses.Status(HttpStatusCode.BadGateway),
                4 => Created("Bug"),
                5 => Created("docs"),
                6 => Created("extra"),
                _ => Unexpected(index),
            }
        );

        RepositoryLabelsException exception = await Assert.ThrowsAsync<RepositoryLabelsException>(() =>
            this.EnsureAsync(upstream: upstream, neededLabels: ["Low", "custom"])
        );

        Assert.Equal(expected: "could not create the label 'Low' in " + REPOSITORY, actual: exception.Message);
        HttpRequestException inner = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(expected: HttpStatusCode.InternalServerError, actual: inner.StatusCode);
        Assert.Equal(expected: 7, actual: upstream.Requests.Count);
        AssertCreateRequest(request: upstream.Requests[3], json: """{"name":"custom"}""");
        AssertCreateRequest(
            request: upstream.Requests[6],
            json: """{"name":"extra","color":"111111","description":"Extra label"}"""
        );
    }

    [Fact]
    public async Task AFailureOnALabelTheCallDoesNotNeedIsNotReportedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("""[{"name":"Bug"},{"name":"docs"}]"""),
                1 => Responses.WithContentType(body: LABELS_FILE, contentType: RAW),
                2 => Created("Low"),
                3 => Responses.StatusWithJson(statusCode: HttpStatusCode.Created, json: "null"),
                _ => Unexpected(index),
            }
        );

        IReadOnlyList<string> created = await this.EnsureAsync(upstream: upstream, neededLabels: ["Low"]);

        Assert.Equal(expected: ["Low"], actual: created);
        Assert.Equal(expected: 4, actual: upstream.Requests.Count);
        AssertCreateRequest(
            request: upstream.Requests[3],
            json: """{"name":"extra","color":"111111","description":"Extra label"}"""
        );
    }

    [Theory]
    [InlineData("""[{"name":"Bug"},null]""")]
    [InlineData("""[{"name":null}]""")]
    public async Task ALabelListWithoutANameFailsBeforeAnythingIsCreatedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(json));

        RepositoryLabelsException exception = await Assert.ThrowsAsync<RepositoryLabelsException>(() =>
            this.EnsureAsync(upstream: upstream, neededLabels: ["Low"])
        );

        Assert.Equal(expected: "could not read the labels of " + REPOSITORY, actual: exception.Message);
        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ALabelListFailureFailsBeforeAnythingIsCreatedAsync()
    {
        this.BoardTokenIsConfigured();
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.Forbidden));

        RepositoryLabelsException exception = await Assert.ThrowsAsync<RepositoryLabelsException>(() =>
            this.EnsureAsync(upstream: upstream, neededLabels: ["Low"])
        );

        Assert.Equal(expected: "could not read the labels of " + REPOSITORY, actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
        _ = Assert.Single(upstream.Requests);
        await this.DidNotReadTheFileWithTheBoardTokenAsync();
        await this.DidNotCreateWithTheBoardTokenAsync();
    }

    [Fact]
    public async Task AnInvalidRepositoryIsRefusedBeforeAnyRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Json("[]"));

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.EnsureAsync(upstream: upstream, neededLabels: ["Low"], repository: "credfeto")
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    private static HttpResponseMessage Created(string name)
    {
        return Responses.StatusWithJson(statusCode: HttpStatusCode.Created, json: "{\"name\":\"" + name + "\"}");
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private static void AssertCreateRequest(RecordedRequest request, string json)
    {
        Assert.Equal(expected: HttpMethod.Post, actual: request.Method);
        Assert.Equal(expected: LabelsUri, actual: request.RequestUri);
        Assert.Equal(expected: json, actual: request.Body);
    }

    private void BoardTokenIsConfigured()
    {
        this._boardLabelCreator.IsConfigured.Returns(true);
    }

    private Task DidNotReadTheFileWithTheBoardTokenAsync()
    {
        return this
            ._boardLabelCreator.DidNotReceiveWithAnyArgs()
            .ReadLabelsFileAsync(repository: default!, cancellationToken: default)
            .AsTask();
    }

    private Task DidNotCreateWithTheBoardTokenAsync()
    {
        return this
            ._boardLabelCreator.DidNotReceiveWithAnyArgs()
            .CreateLabelAsync(repository: default!, label: default!, cancellationToken: default)
            .AsTask();
    }

    private Task<IReadOnlyList<string>> EnsureAsync(
        RecordingHttpMessageHandler upstream,
        IReadOnlyList<string> neededLabels,
        string repository = REPOSITORY
    )
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        RepositoryLabelEnsurer ensurer = new(restClient: rest, boardLabelCreator: this._boardLabelCreator);

        return ensurer
            .EnsureAsync(
                repository: repository,
                neededLabels: neededLabels,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }
}
