using System;
using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class ExportJsonTests : TestBase
{
    private const string REFERENCE = "credfeto/credfeto-workflow-mcp#262";

    private static PullRequestExport CreatePullRequest(PullRequestAutoMergeRequest? autoMergeRequest)
    {
        return new(
            View: new(
                Pr: REFERENCE,
                State: "OPEN",
                Draft: null,
                Title: null,
                Url: null,
                Base: null,
                Head: null,
                HeadSha: null,
                AutoMerge: autoMergeRequest is null ? "off" : "on",
                ReviewDecision: null,
                MergeState: null,
                Mergeable: null,
                CreatedAt: null,
                MergedAt: null,
                MergeCommit: null,
                Labels: null,
                Assignees: null,
                Author: null,
                CommitAuthors: null,
                ChangedFiles: null,
                Files: null,
                Body: null
            ),
            Comments: new(
                Pr: REFERENCE,
                ReviewDecision: "APPROVED",
                Comments: [],
                Reviews: [],
                Threads: [],
                Summary: new(Comments: 0, Reviews: 0, ReviewsEmpty: 0, Threads: 0, Unresolved: 0, Inline: 0)
            ),
            AutoMergeRequest: autoMergeRequest
        );
    }

    [Fact]
    public void APullRequestExportWithAutoMergeUsesStableNames()
    {
        PullRequestExport export = CreatePullRequest(
            new(EnabledAt: "2026-12-01T00:00:00Z", MergeMethod: "SQUASH", EnabledBy: "app/dependabot")
        );

        string json = JsonSerializer.Serialize(value: export, jsonTypeInfo: AppJsonContext.Default.PullRequestExport);

        Assert.Contains(
            expectedSubstring: "\"view\":{\"pr\":\"" + REFERENCE + "\",\"state\":\"OPEN\",\"autoMerge\":\"on\"}",
            actualString: json,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"comments\":{\"pr\":\"" + REFERENCE + "\",\"reviewDecision\":\"APPROVED\"",
            actualString: json,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"autoMergeRequest\":{\"enabledAt\":\"2026-12-01T00:00:00Z\",\"mergeMethod\":\"SQUASH\",\"enabledBy\":\"app/dependabot\"}",
            actualString: json,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void APullRequestExportRoundTrips()
    {
        PullRequestExport export = CreatePullRequest(
            new(EnabledAt: "2026-12-01T00:00:00Z", MergeMethod: "MERGE", EnabledBy: string.Empty)
        );

        string json = JsonSerializer.Serialize(value: export, jsonTypeInfo: AppJsonContext.Default.PullRequestExport);
        PullRequestExport? read = JsonSerializer.Deserialize(
            json: json,
            jsonTypeInfo: AppJsonContext.Default.PullRequestExport
        );

        Assert.NotNull(read);
        Assert.Equal(expected: export.AutoMergeRequest, actual: read.AutoMergeRequest);
        Assert.Equal(expected: export.View, actual: read.View);
    }

    [Fact]
    public void APullRequestExportWithoutAutoMergeLeavesTheRequestOut()
    {
        string json = JsonSerializer.Serialize(
            value: CreatePullRequest(null),
            jsonTypeInfo: AppJsonContext.Default.PullRequestExport
        );

        Assert.DoesNotContain(
            expectedSubstring: "\"autoMergeRequest\"",
            actualString: json,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"autoMerge\":\"off\"",
            actualString: json,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void AnIssueExportUsesStableNames()
    {
        IssueExport export = new(
            Issue: new(Issue: REFERENCE, Title: "Export", State: "OPEN", Labels: [], Assignees: [], Body: "body"),
            Comments:
            [
                new(
                    Id: "7",
                    Author: string.Empty,
                    Association: "NONE",
                    CreatedAt: "2026-12-01T00:00:00Z",
                    UpdatedAt: "2026-12-02T00:00:00Z",
                    Body: "text"
                ),
            ]
        );

        string json = JsonSerializer.Serialize(value: export, jsonTypeInfo: AppJsonContext.Default.IssueExport);

        Assert.Contains(
            expectedSubstring: "\"issue\":{\"issue\":\"" + REFERENCE + "\",\"title\":\"Export\"",
            actualString: json,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"comments\":[{\"id\":\"7\",\"author\":\"\",\"association\":\"NONE\",\"createdAt\":\"2026-12-01T00:00:00Z\",\"updatedAt\":\"2026-12-02T00:00:00Z\",\"body\":\"text\"}]",
            actualString: json,
            comparisonType: StringComparison.Ordinal
        );
    }
}
