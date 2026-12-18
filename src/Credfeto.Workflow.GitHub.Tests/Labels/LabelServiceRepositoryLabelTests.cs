using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Labels;

public sealed class LabelServiceRepositoryLabelTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string MISSING_RULE = "the repository has no such label; create it first with label_create";
    private const string LIST_FAILED =
        "could not list the labels of credfeto/credfeto-workflow-mcp, so no label was changed";
    private const string REPOSITORY_URI = GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY;
    private const string ISSUE_LABELS_URI = REPOSITORY_URI + "/issues/5/labels";
    private const string REPOSITORY_LABELS =
        """[{"name":"Bug"},{"name":"app: publisher"},{"name":"Source: Support"}]""";

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private LabelService Service(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(rest);
    }

    private Task<LabelChangeResponse> AddAsync(RecordingHttpMessageHandler upstream, IReadOnlyList<string> labels)
    {
        return this.Service(upstream)
            .AddAsync(
                repository: REPOSITORY,
                pullRequest: 5,
                issue: null,
                labels: labels,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private Task<LabelChangeResponse> RemoveAsync(RecordingHttpMessageHandler upstream, IReadOnlyList<string> labels)
    {
        return this.Service(upstream)
            .RemoveAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: 5,
                labels: labels,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private static void AssertRequest(RecordedRequest request, HttpMethod method, string uri, string? body = null)
    {
        Assert.Equal(expected: method, actual: request.Method);
        Assert.Equal(expected: new Uri(uri), actual: request.RequestUri);
        Assert.Equal(expected: body, actual: request.Body);
    }

    [Fact]
    public async Task RepositoryLabelIsAddedInTheRepositorySpellingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(REPOSITORY_LABELS),
                1 => Responses.Json("""[{"name":"Bug"}]"""),
                2 => Responses.Json("""[{"name":"Bug"},{"name":"app: publisher"}]"""),
                _ => Unexpected(index),
            }
        );

        LabelChangeResponse response = await this.AddAsync(upstream: upstream, labels: ["bug", "App: Publisher"]);

        Assert.Equal(expected: ["Bug", "app: publisher"], actual: response.Labels, comparer: StringComparer.Ordinal);
        Assert.Collection(
            upstream.Requests,
            request =>
                AssertRequest(request: request, method: HttpMethod.Get, uri: REPOSITORY_URI + "/labels?per_page=100"),
            request =>
                AssertRequest(
                    request: request,
                    method: HttpMethod.Post,
                    uri: ISSUE_LABELS_URI,
                    body: """{"labels":["Bug"]}"""
                ),
            request =>
                AssertRequest(
                    request: request,
                    method: HttpMethod.Post,
                    uri: ISSUE_LABELS_URI,
                    body: """{"labels":["app: publisher"]}"""
                )
        );
    }

    [Fact]
    public async Task LabelTheRepositoryDoesNotHaveIsRefusedBeforeAnyIsAddedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(REPOSITORY_LABELS) : Unexpected(index)
        );

        LabelRefusedException exception = await Assert.ThrowsAsync<LabelRefusedException>(() =>
            this.AddAsync(upstream: upstream, labels: ["Bug", "Not Here"])
        );

        Assert.Equal(expected: "Not Here", actual: exception.Label);
        Assert.Equal(expected: MISSING_RULE, actual: exception.Rule);
        Assert.Equal(
            expected: "the label Not Here was refused: " + MISSING_RULE,
            actual: exception.Message,
            comparer: StringComparer.Ordinal
        );
        RecordedRequest request = Assert.Single(upstream.Requests);
        AssertRequest(request: request, method: HttpMethod.Get, uri: REPOSITORY_URI + "/labels?per_page=100");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task UnreadableRepositoryLabelsFailWithoutAddingAnyAsync(HttpStatusCode status)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Status(status) : Unexpected(index)
        );

        LabelChangeFailedException exception = await Assert.ThrowsAsync<LabelChangeFailedException>(() =>
            this.AddAsync(upstream: upstream, labels: ["app: publisher"])
        );

        Assert.Equal(expected: LIST_FAILED, actual: exception.Message, comparer: StringComparer.Ordinal);
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("Security")]
    [InlineData("urgent")]
    public async Task PriorityLabelIsStillRefusedAlongsideARepositoryLabelAsync(string priority)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        LabelRefusedException exception = await Assert.ThrowsAsync<LabelRefusedException>(() =>
            this.AddAsync(upstream: upstream, labels: ["app: publisher", priority])
        );

        Assert.Equal(
            expected: "a priority label may only be changed by a human; set it with pr_edit and priority, or copy a closing issue's labels with pr_sync_labels",
            actual: exception.Rule,
            comparer: StringComparer.Ordinal
        );
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task RepositoryLabelIsRemovedInTheSpellingTheItemCarriesAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json("""[{"name":"app: publisher"},{"name":"Bug"}]"""),
                1 => Responses.Json("""[{"name":"Bug"}]"""),
                _ => Unexpected(index),
            }
        );

        LabelChangeResponse response = await this.RemoveAsync(upstream: upstream, labels: ["APP: PUBLISHER"]);

        Assert.Equal(expected: ["Bug"], actual: response.Labels, comparer: StringComparer.Ordinal);
        Assert.Collection(
            upstream.Requests,
            request => AssertRequest(request: request, method: HttpMethod.Get, uri: ISSUE_LABELS_URI + "?per_page=100"),
            request =>
                AssertRequest(
                    request: request,
                    method: HttpMethod.Delete,
                    uri: ISSUE_LABELS_URI + "/app%3A%20publisher"
                )
        );
    }

    [Fact]
    public async Task RepositoryLabelTheItemDoesNotCarryIsLeftAloneAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json("""[{"name":"Bug"}]""") : Unexpected(index)
        );

        LabelChangeResponse response = await this.RemoveAsync(upstream: upstream, labels: ["app: publisher"]);

        Assert.Equal(expected: ["Bug"], actual: response.Labels, comparer: StringComparer.Ordinal);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task OnHoldIsStillRefusedForRemovalAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        LabelRefusedException exception = await Assert.ThrowsAsync<LabelRefusedException>(() =>
            this.RemoveAsync(upstream: upstream, labels: ["app: publisher", "on hold"])
        );

        Assert.Equal(expected: "On Hold may only be removed by a human", actual: exception.Rule);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task RepositoryLabelIsCreatedWithTheNameAsGivenAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0
                ? Responses.StatusWithJson(
                    statusCode: HttpStatusCode.Created,
                    json: """{"name":"app: publisher","color":"7b2fbe","description":"Changes to the publisher app"}"""
                )
                : Unexpected(index)
        );

        LabelCreateResponse response = await this.Service(upstream)
            .CreateAsync(
                repository: REPOSITORY,
                name: "app: publisher",
                description: "Changes to the publisher app",
                colour: "7B2FBE",
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(
            expected: new LabelCreateResponse(
                Outcome: LabelCreateOutcome.Created,
                Repository: REPOSITORY,
                Name: "app: publisher",
                Colour: "7b2fbe",
                Description: "Changes to the publisher app"
            ),
            actual: response
        );
        RecordedRequest request = Assert.Single(upstream.Requests);
        AssertRequest(
            request: request,
            method: HttpMethod.Post,
            uri: REPOSITORY_URI + "/labels",
            body: """{"name":"app: publisher","color":"7b2fbe","description":"Changes to the publisher app"}"""
        );
    }
}
