using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Validation;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Issues;

public sealed class IssueCreateTrackerServiceTests : IssueCreateServiceTestBase
{
    private const string AGENT = "steward-warden";

    private const string NOT_ASSIGNED_REASON = "GitHub leaves out an assignee who cannot be assigned in the repository";

    private static readonly Uri UserUri = new(GitHubServices.ApiBaseUrl + "user");

    public IssueCreateTrackerServiceTests()
    {
        // A configured board token must still never put a tracker on the board
        this.BoardFallbackWriter.IsConfigured.Returns(true);
    }

    // The repository has a priority among its labels, so a tracker that took one would find it there
    private static HttpResponseMessage RepositoryLabels()
    {
        return Responses.Json("""[{"name":"Medium"},{"name":"Bug"},{"name":"custom"}]""");
    }

    [Fact]
    public async Task ATrackerWithoutLabelsIsCreatedWithNoPriorityAndWithoutReadingTheLabelsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 0 ? CreatedIssue(ISSUE_URL) : Unexpected(index)
        );

        IssueCreateResponse response = await this.CreateTrackerAsync(upstream: upstream);

        Assert.Equal(expected: new IssueCreateResponse(Url: new Uri(ISSUE_URL), Note: null), actual: response);
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Post, actual: request.Method);
        Assert.Equal(expected: IssuesUri, actual: request.RequestUri);
        AssertIssueRequest(request: request, labels: "[]");
        await this.NeverTouchedTheBoardAsync();
    }

    [Fact]
    public async Task ATrackerWithLabelsChecksTheyExistThenCreatesTheIssueWithOnlyThoseLabelsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => RepositoryLabels(),
                1 => CreatedIssue(ISSUE_URL, "Bug", "custom"),
                _ => Unexpected(index),
            }
        );

        IssueCreateResponse response = await this.CreateTrackerAsync(upstream: upstream, labels: ["bug", "custom"]);

        Assert.Equal(expected: new IssueCreateResponse(Url: new Uri(ISSUE_URL), Note: null), actual: response);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        Assert.Equal(expected: HttpMethod.Get, actual: upstream.Requests[0].Method);
        Assert.Equal(expected: new Uri(LabelsUri + "?per_page=100"), actual: upstream.Requests[0].RequestUri);
        AssertIssueRequest(request: upstream.Requests[1], labels: """["Bug","custom"]""");
        await this.NeverTouchedTheBoardAsync();
    }

    [Fact]
    public async Task RepeatedLabelsAreDroppedWhateverTheirCaseAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => RepositoryLabels(),
                1 => CreatedIssue(ISSUE_URL, "Bug", "custom"),
                _ => Unexpected(index),
            }
        );

        await this.CreateTrackerAsync(upstream: upstream, labels: ["Bug", "BUG", "custom", "Custom"]);

        AssertIssueRequest(request: upstream.Requests[1], labels: """["Bug","custom"]""");
    }

    [Theory]
    [InlineData("CUSTOM")]
    [InlineData("custom")]
    public async Task ALabelIsFoundWhateverItsCaseInTheRepositoryAsync(string label)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => RepositoryLabels(),
                1 => CreatedIssue(ISSUE_URL, label),
                _ => Unexpected(index),
            }
        );

        IssueCreateResponse response = await this.CreateTrackerAsync(upstream: upstream, labels: [label]);

        Assert.Equal(expected: new Uri(ISSUE_URL), actual: response.Url);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ALabelTheRepositoryDoesNotHaveRefusesTheCreateBeforeAnythingIsWrittenAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 0 ? RepositoryLabels() : Unexpected(index)
        );

        IssueCreateFailedException exception = await Assert.ThrowsAsync<IssueCreateFailedException>(() =>
            this.CreateTrackerAsync(upstream: upstream, labels: ["Bug", "missing", "also-missing"])
        );

        Assert.Equal(
            expected: "the label 'missing' does not exist in " + REPOSITORY + ", so the issue was not created",
            actual: exception.Message
        );
        _ = Assert.Single(upstream.Requests);
        await this.NeverTouchedTheBoardAsync();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "[]")]
    [InlineData(HttpStatusCode.OK, "[null]")]
    public async Task ALabelListingFailureCreatesNothingAsync(HttpStatusCode status, string json)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.StatusWithJson(statusCode: status, json: json) : Unexpected(index)
        );

        IssueCreateFailedException exception = await Assert.ThrowsAsync<IssueCreateFailedException>(() =>
            this.CreateTrackerAsync(upstream: upstream, labels: ["Bug"])
        );

        Assert.Equal(expected: "could not list the labels of " + REPOSITORY, actual: exception.Message);
        Assert.IsType<LabelListFailedException>(exception.InnerException);
        _ = Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ARepositoryThatCannotBeSeenCreatesNothingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index == 0
                ? Responses.StatusWithJson(statusCode: HttpStatusCode.NotFound, json: """{"message":"Not Found"}""")
                : Unexpected(index)
        );

        await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
            this.CreateTrackerAsync(upstream: upstream, labels: ["Bug"])
        );

        _ = Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("high")]
    [InlineData("Medium")]
    [InlineData("SECURITY")]
    public async Task APriorityGivenAsALabelIsRefusedAsync(string label)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateTrackerAsync(upstream: upstream, labels: ["Bug", label])
        );

        Assert.Equal(
            expected: "'" + label + "' is a priority; a tracker issue has no priority label",
            actual: exception.Message
        );
        Assert.Equal(expected: "labels", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task APriorityGitHubPutOnTheTrackerIsReportedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => RepositoryLabels(),
                1 => CreatedIssue(ISSUE_URL, "Bug", "Medium"),
                _ => Unexpected(index),
            }
        );

        IssueCreateResponse response = await this.CreateTrackerAsync(upstream: upstream, labels: ["Bug"]);

        Assert.Equal(expected: ISSUE_URL + " also has the priority 'Medium'", actual: response.Note);
    }

    [Fact]
    public async Task ALabelGitHubLeftOutIsReportedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => RepositoryLabels(),
                1 => CreatedIssue(ISSUE_URL, "Bug"),
                _ => Unexpected(index),
            }
        );

        IssueCreateResponse response = await this.CreateTrackerAsync(upstream: upstream, labels: ["Bug", "custom"]);

        Assert.Equal(expected: "the label 'custom' was not applied to " + ISSUE_URL, actual: response.Note);
    }

    [Fact]
    public async Task EveryLabelTheTitleAndTheBodyAreLeakCheckedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => RepositoryLabels(),
                1 => CreatedIssue(ISSUE_URL, "Bug", "custom"),
                _ => Unexpected(index),
            }
        );

        await this.CreateTrackerAsync(upstream: upstream, labels: ["bug", "custom"]);

        this.LeakChecker.Received(1).CheckBody(BODY);
        this.LeakChecker.Received(1).CheckValue(subject: LeakSubject.TITLE, value: TITLE);
        this.LeakChecker.Received(1).CheckValue(subject: LeakSubject.LABEL, value: "Bug");
        this.LeakChecker.Received(1).CheckValue(subject: LeakSubject.LABEL, value: "custom");
        await this
            .LeakChecker.Received(1)
            .CheckRepositoryReferencesAsync(
                repository: REPOSITORY,
                subject: LeakSubject.LABEL,
                text: "Bug",
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task AnOnlyLabelThatLeaksIsRefusedBeforeAnythingIsWrittenAsync()
    {
        this.LeakChecker.CheckValue(subject: LeakSubject.LABEL, value: "leaky")
            .Returns(new LeakRefusal(Subject: LeakSubject.LABEL, Rule: LeakRule.TOKEN, LineNumber: 1));
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        IssueCreateRefusedException exception = await Assert.ThrowsAsync<IssueCreateRefusedException>(() =>
            this.CreateTrackerAsync(upstream: upstream, labels: ["leaky"])
        );

        Assert.Equal(expected: "label refused: token", actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ABodyThatLeaksIsRefusedBeforeAnythingIsWrittenAsync()
    {
        this.LeakChecker.CheckBody(BODY)
            .Returns(new LeakRefusal(Subject: LeakSubject.BODY, Rule: LeakRule.HOST_PATH, LineNumber: 2));
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        IssueCreateRefusedException exception = await Assert.ThrowsAsync<IssueCreateRefusedException>(() =>
            this.CreateTrackerAsync(upstream: upstream)
        );

        Assert.Equal(expected: "body refused: host path (line 2)", actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ATitleNamingAPrivateRepositoryIsRefusedBeforeAnythingIsWrittenAsync()
    {
        this.LeakChecker.CheckRepositoryReferencesAsync(
                repository: REPOSITORY,
                subject: LeakSubject.TITLE,
                text: TITLE,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(new LeakRefusal(Subject: LeakSubject.TITLE, Rule: LeakRule.PRIVATE_REPOSITORY, LineNumber: 1));
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        IssueCreateRefusedException exception = await Assert.ThrowsAsync<IssueCreateRefusedException>(() =>
            this.CreateTrackerAsync(upstream: upstream)
        );

        Assert.Equal(expected: "title refused: private repository", actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("credfeto")]
    [InlineData("credfeto/repo/extra")]
    public async Task AnInvalidRepositoryIsRejectedAsync(string repository)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateTrackerAsync(upstream: upstream, repository: repository)
        );

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ATitleWithoutThePrefixIsRejectedForTheListedOwnersAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateTrackerAsync(upstream: upstream, title: "Track the nightly run")
        );

        Assert.Equal(expected: TitleValidator.INVALID_ISSUE_TITLE_MESSAGE, actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ABlankBodyIsRejectedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.CreateTrackerAsync(upstream: upstream, body: " \n ")
        );

        Assert.Equal(expected: "the body is empty", actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AssignSelfReadsTheSignedInAccountAndSendsItWithTheAssigneesAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json("{\"login\":\"" + AGENT + "\"}"),
                1 => Responses.Json(
                    "{\"html_url\":\""
                        + ISSUE_URL
                        + "\",\"assignees\":[{\"login\":\"octocat\"},{\"login\":\""
                        + AGENT
                        + "\"}],\"labels\":[]}"
                ),
                _ => Unexpected(index),
            }
        );

        IssueCreateResponse response = await this.CreateTrackerAsync(
            upstream: upstream,
            assignees: ["octocat"],
            assignSelf: true
        );

        Assert.Equal(expected: new IssueCreateResponse(Url: new Uri(ISSUE_URL), Note: null), actual: response);
        Assert.Equal(expected: UserUri, actual: upstream.Requests[0].RequestUri);
        Assert.Equal(
            expected: """{"title":"feat(mcp): add issue create","body":"## Summary\n\nCreate an issue.","labels":[],"assignees":["octocat","steward-warden"]}""",
            actual: upstream.Requests[1].Body
        );
    }

    [Fact]
    public async Task AnAssigneeGitHubLeftOutFailsWithTheUrlAndTheLabelNoteAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => RepositoryLabels(),
                1 => CreatedIssue(ISSUE_URL),
                _ => Unexpected(index),
            }
        );

        IssueCreateNotAssignedException exception = await Assert.ThrowsAsync<IssueCreateNotAssignedException>(() =>
            this.CreateTrackerAsync(upstream: upstream, labels: ["Bug"], assignees: ["octocat"])
        );

        Assert.Equal(
            expected: "octocat was not assigned; "
                + NOT_ASSIGNED_REASON
                + "; the label 'Bug' was not applied to "
                + ISSUE_URL
                + "; the issue was created: "
                + ISSUE_URL,
            actual: exception.Message
        );
        Assert.Equal(expected: new Uri(ISSUE_URL), actual: exception.Url);
        await this.NeverTouchedTheBoardAsync();
    }

    private async Task NeverTouchedTheBoardAsync()
    {
        await this
            .BoardResolver.DidNotReceiveWithAnyArgs()
            .ResolveAsync(repository: default!, cancellationToken: default);
        await this
            .BoardFallbackWriter.DidNotReceiveWithAnyArgs()
            .CheckNotStartedAsync(repository: default!, cancellationToken: default);
        await this
            .BoardFallbackWriter.DidNotReceiveWithAnyArgs()
            .AddAsNotStartedAsync(
                repository: default!,
                contentNodeId: default!,
                url: default!,
                cancellationToken: default
            );
        await this.DidNotWriteTheBoardAsync();
    }

    private static void AssertIssueRequest(RecordedRequest request, string labels)
    {
        Assert.Equal(
            expected: """{"title":"feat(mcp): add issue create","body":"## Summary\n\nCreate an issue.","labels":"""
                + labels
                + "}",
            actual: request.Body
        );
    }
}
