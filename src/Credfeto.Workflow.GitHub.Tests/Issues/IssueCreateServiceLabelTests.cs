using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Issues;

public sealed class IssueCreateServiceLabelTests : IssueCreateServiceTestBase
{
    private const string NOT_ASSIGNED_REASON = "GitHub leaves out an assignee who cannot be assigned in the repository";

    private static RecordingHttpMessageHandler CreatedWithLabels(params IReadOnlyList<string> labels)
    {
        return new(index =>
            index switch
            {
                0 => Responses.Json("""[{"name":"Medium"},{"name":"Urgent"},{"name":"Bug"},{"name":"custom"}]"""),
                1 => CreatedIssue(ISSUE_URL, labels),
                _ => Unexpected(index),
            }
        );
    }

    private void BoardTokenAnswers(IReadOnlyList<string> labels, params IReadOnlyList<string> answer)
    {
        this.LabelFallbackWriter.IsConfigured.Returns(true);
        this.LabelFallbackWriter.SetLabelsAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                labels: Arg.Is<IReadOnlyList<string>>(sent => sent.SequenceEqual(labels)),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(answer);
    }

    private Task DidNotUseTheBoardTokenAsync()
    {
        return this
            .LabelFallbackWriter.DidNotReceiveWithAnyArgs()
            .SetLabelsAsync(repository: default!, issue: default, labels: default!, cancellationToken: default)
            .AsTask();
    }

    [Fact]
    public async Task LabelsKeptInAnotherCaseNeedNoBoardTokenAsync()
    {
        this.LabelFallbackWriter.IsConfigured.Returns(true);
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("medium", "BUG");

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["Bug"]);

        Assert.Equal(expected: new IssueCreateResponse(Url: new Uri(ISSUE_URL), Note: null), actual: response);
        await this.DidNotUseTheBoardTokenAsync();
    }

    [Fact]
    public async Task LabelsDroppedByGitHubAreSetWithTheBoardTokenAsync()
    {
        this.BoardTokenAnswers(labels: ["Medium", "Bug"], "Medium", "Bug");
        using RecordingHttpMessageHandler upstream = CreatedWithLabels();

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["bug"]);

        Assert.Equal(expected: new IssueCreateResponse(Url: new Uri(ISSUE_URL), Note: null), actual: response);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        IReadOnlyList<string> expected = ["Medium", "Bug"];
        await this
            .LabelFallbackWriter.Received(1)
            .SetLabelsAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                labels: Arg.Is<IReadOnlyList<string>>(sent => sent.SequenceEqual(expected)),
                cancellationToken: Arg.Any<CancellationToken>()
            );
        await this.ReceivedBoardWriteAsync(owner: OWNER, repo: NAME, number: ISSUE);
    }

    [Fact]
    public async Task LabelsTheBoardTokenSetsKeepTheOtherLabelsGitHubAppliedAsync()
    {
        this.BoardTokenAnswers(labels: ["Medium", "Bug", "custom"], "Medium", "Bug", "custom");
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("custom", "Urgent");

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["Bug"]);

        Assert.Null(response.Note);
        IReadOnlyList<string> expected = ["Medium", "Bug", "custom"];
        await this
            .LabelFallbackWriter.Received(1)
            .SetLabelsAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                labels: Arg.Is<IReadOnlyList<string>>(sent => sent.SequenceEqual(expected)),
                cancellationToken: Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task LabelsDroppedWithoutABoardTokenAreCreatedWithANoteAsync()
    {
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("Medium");

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["Bug", "custom"]);

        Assert.Equal(
            expected: new IssueCreateResponse(
                Url: new Uri(ISSUE_URL),
                Note: "the labels 'Bug', 'custom' were not applied to " + ISSUE_URL
            ),
            actual: response
        );
        await this.DidNotUseTheBoardTokenAsync();
        await this.ReceivedBoardWriteAsync(owner: OWNER, repo: NAME, number: ISSUE);
    }

    [Fact]
    public async Task LabelsTheBoardTokenCannotSetAreCreatedWithANoteAsync()
    {
        this.LabelFallbackWriter.IsConfigured.Returns(true);
        this.LabelFallbackWriter.SetLabelsAsync(
                repository: REPOSITORY,
                issue: ISSUE,
                labels: Arg.Any<IReadOnlyList<string>>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new LabelWriteException("could not set the labels"));
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("Bug");

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["Bug"]);

        Assert.Equal(expected: "the label 'Medium' was not applied to " + ISSUE_URL, actual: response.Note);
    }

    [Fact]
    public async Task LabelsStillMissingAfterTheBoardTokenAreCreatedWithANoteAsync()
    {
        this.BoardTokenAnswers(labels: ["Medium", "Bug"], "Bug", "Urgent");
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("Bug");

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["Bug"]);

        Assert.Equal(
            expected: "the label 'Medium' was not applied to "
                + ISSUE_URL
                + "; "
                + ISSUE_URL
                + " also has the priority 'Urgent'",
            actual: response.Note
        );
    }

    [Fact]
    public async Task AnotherPriorityOnTheCreatedIssueIsReplacedWithTheBoardTokenAsync()
    {
        this.BoardTokenAnswers(labels: ["Medium", "Bug"], "Medium", "Bug");
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("Medium", "Bug", "Urgent");

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["Bug"]);

        Assert.Null(response.Note);
    }

    [Fact]
    public async Task AnotherPriorityWithoutABoardTokenIsNotedAsync()
    {
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("Medium", "Bug", "Urgent", "Low");

        IssueCreateResponse response = await this.CreateAsync(upstream: upstream, labels: ["Bug"]);

        Assert.Equal(expected: ISSUE_URL + " also has the priorities 'Urgent', 'Low'", actual: response.Note);
    }

    [Fact]
    public async Task LabelsDroppedAlongsideAnAssigneeLeftOutAreBothReportedAsync()
    {
        using RecordingHttpMessageHandler upstream = CreatedWithLabels("Medium");

        IssueCreateNotAssignedException exception = await Assert.ThrowsAsync<IssueCreateNotAssignedException>(() =>
            this.CreateAsync(upstream: upstream, labels: ["Bug"], assignees: ["octocat"])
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
        Assert.Equal(expected: HttpMethod.Post, actual: upstream.Requests[1].Method);
    }
}
