using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using FunFair.Test.Common;
using ModelContextProtocol;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class WorkflowMcpExportFieldsToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const int NUMBER = 275;
    private const string REFERENCE = REPOSITORY + "#275";

    private static readonly IReadOnlyList<string> Fields = ["labels", "milestone"];

    private readonly IItemFieldExportService _service;

    public WorkflowMcpExportFieldsToolsTests()
    {
        this._service = GetSubstitute<IItemFieldExportService>();
    }

    [Fact]
    public async Task PrExportFieldsReturnsWhatTheServiceReadAsync()
    {
        JsonObject expected = new() { ["milestone"] = null };
        this._service.ExportPullRequestAsync(
                repository: REPOSITORY,
                pullRequest: NUMBER,
                fields: Fields,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        JsonObject actual = await this.PrExportFieldsAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task IssueExportFieldsReturnsWhatTheServiceReadAsync()
    {
        JsonObject expected = new() { ["title"] = "Export" };
        this._service.ExportIssueAsync(
                repository: REPOSITORY,
                issue: NUMBER,
                fields: Fields,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        JsonObject actual = await this.IssueExportFieldsAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task PrExportFieldsFailuresAreReportedToTheCallerAsync()
    {
        foreach (
            Exception failure in new Exception[]
            {
                new PullRequestNotFoundException("pull request " + REFERENCE + " was not found"),
                new PullRequestViewFailedException("the pull request " + REFERENCE + " could not be read completely"),
                ParameterValidationException.For(parameterName: "fields", rule: "it must only contain title"),
            }
        )
        {
            this.GivenPullRequestFailure(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.PrExportFieldsAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task IssueExportFieldsFailuresAreReportedToTheCallerAsync()
    {
        foreach (
            Exception failure in new Exception[]
            {
                new IssueNotFoundException("issue " + REFERENCE + " was not found"),
                new IssueViewFailedException("the issue " + REFERENCE + " could not be read completely"),
                ParameterValidationException.For(parameterName: "fields", rule: "it must only contain title"),
            }
        )
        {
            this.GivenIssueFailure(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.IssueExportFieldsAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task PrExportFieldsOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.GivenPullRequestFailure(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.PrExportFieldsAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public async Task IssueExportFieldsOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.GivenIssueFailure(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.IssueExportFieldsAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    [Fact]
    public void AnExportKeepsGitHubsNamesAndNulls()
    {
        JsonObject export = new()
        {
            ["author"] = new JsonObject { ["is_bot"] = true, ["login"] = "app/dependabot" },
            ["milestone"] = null,
            ["reviewRequests"] = new JsonArray(new JsonObject { ["__typename"] = "User", ["login"] = "alice" }),
        };

        string json = JsonSerializer.Serialize(value: export, jsonTypeInfo: AppJsonContext.Default.JsonObject);

        Assert.Equal(
            expected: """{"author":{"is_bot":true,"login":"app/dependabot"},"milestone":null,"reviewRequests":[{"__typename":"User","login":"alice"}]}""",
            actual: json
        );
    }

    private void GivenPullRequestFailure(Exception failure)
    {
        this._service.ExportPullRequestAsync(
                repository: REPOSITORY,
                pullRequest: NUMBER,
                fields: Fields,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private void GivenIssueFailure(Exception failure)
    {
        this._service.ExportIssueAsync(
                repository: REPOSITORY,
                issue: NUMBER,
                fields: Fields,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<JsonObject> PrExportFieldsAsync()
    {
        return WorkflowMcpTools.PrExportFieldsAsync(
            repo: REPOSITORY,
            pr: NUMBER,
            fields: Fields,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<JsonObject> IssueExportFieldsAsync()
    {
        return WorkflowMcpTools.IssueExportFieldsAsync(
            repo: REPOSITORY,
            issue: NUMBER,
            fields: Fields,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );
    }
}
