using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Xunit;

namespace Credfeto.Workflow.Mcp.Server.Tests;

public sealed class ToolModeEndpointTests : TestBase
{
    private const string LIST_TOOLS = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";

    private const string CALL_BODY_CHECK_WITHOUT_ARGUMENTS =
        """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"body_check","arguments":{}}}""";

    private const string CALL_PING =
        """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"ping","arguments":{}}}""";

    private const string CALL_PR_VIEW = """
        {"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"pr_view","arguments":{"repo":"credfeto/credfeto-workflow-mcp","pr":1}}}
        """;

    private const string CALL_COMMENT_ADD_ON_PR = """
        {"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"comment_add","arguments":{"repo":"credfeto/credfeto-workflow-mcp","body":"text","pr":1}}}
        """;

    private const string CALL_LABEL_ADD_ON_PR = """
        {"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"label_add","arguments":{"repo":"credfeto/credfeto-workflow-mcp","labels":["Bug"],"pr":1}}}
        """;

    private const string CALL_LABEL_REMOVE_ON_PR = """
        {"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"label_remove","arguments":{"repo":"credfeto/credfeto-workflow-mcp","labels":["Bug"],"pr":1}}}
        """;

    private const string CALL_PR_VIEW_WITHOUT_ARGUMENTS =
        """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"pr_view","arguments":{}}}""";

    private const string CALL_COMMENT_ADD_WITH_A_GUESSED_PARAMETER = """
        {"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"comment_add","arguments":{"repo":"credfeto/credfeto-workflow-mcp","text":"text"}}}
        """;

    private const string CALL_PROJECT_CREATE = """
        {"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"workflow_project_create","arguments":{"repo":"credfeto/credfeto-workflow-mcp"}}}
        """;

    // The project administration tools, which only the restricted Admin mode lists
    private static readonly string[] AdminOnlyTools =
    [
        "repo_projects_enable",
        "workflow_project_create",
        "workflow_project_invite_collaborator",
        "workflow_project_link",
    ];

    private static readonly string[] IssuesTools =
    [
        "body_check",
        "comment_add",
        "comment_edit",
        "comment_view",
        "issue_add_sub_issue",
        "issue_block",
        "issue_create",
        "issue_create_tracker",
        "issue_edit",
        "issue_export",
        "issue_export_fields",
        "issue_list",
        "issue_plan_approval",
        "issue_plan_status",
        "issue_post_plan",
        "issue_search",
        "issue_view",
        "label_add",
        "label_history",
        "label_list",
        "label_remove",
        "workflow_status_history",
    ];

    [Fact]
    public async Task WithoutAModeEveryToolIsListedAsync()
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(null);

        ToolNameAssert.SameTools(expected: await RegisteredToolNamesOutsideAdminAsync(), actual: tools);
        Assert.Contains(expected: "pr_view", collection: tools, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "issue_close", collection: tools, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("Issues")]
    [InlineData("issues")]
    [InlineData("ISSUES")]
    public async Task IssuesModeListsExactlyTheIssueToolsAsync(string mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        ToolNameAssert.SameTools(expected: IssuesTools, actual: tools);
    }

    [Theory]
    [InlineData("All")]
    [InlineData("all")]
    public async Task AllModeListsEveryToolButTheAdminToolsAsync(string mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        ToolNameAssert.SameTools(expected: await RegisteredToolNamesOutsideAdminAsync(), actual: tools);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("admin")]
    public async Task AdminModeListsEveryToolAsync(string mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        ToolNameAssert.SameTools(expected: await RegisteredToolNamesAsync(), actual: tools);
        Assert.Contains(expected: "workflow_project_create", collection: tools, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(null, "All")]
    [InlineData("All", "All")]
    [InlineData("Issues", "Issues")]
    public async Task AnAdminToolIsRefusedOutsideTheAdminModeAsync(string? mode, string name)
    {
        using JsonDocument response = await this.CallAsync(mode: mode, request: CALL_PROJECT_CREATE);

        JsonElement error = response.RootElement.GetProperty("error");
        Assert.Equal(expected: -32602, actual: error.GetProperty("code").GetInt32());
        Assert.StartsWith(
            expectedStartString: "The tool is not available in X-Mode " + name,
            actualString: error.GetProperty("message").GetString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("All")]
    [InlineData("Issues")]
    [InlineData("Admin")]
    public async Task ToolsAreListedInNameOrderAsync(string? mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);
        string[] sorted = [.. tools.Order(StringComparer.OrdinalIgnoreCase)];

        Assert.Equal(expected: sorted, actual: tools);
    }

    [Theory]
    [InlineData("Issue")]
    [InlineData("Unknown")]
    [InlineData("")]
    [InlineData("Issues, All")]
    public async Task AnUnknownModeIsRejectedAsync(string mode)
    {
        (HttpStatusCode status, string body) = await this.SendAsync(mode: mode, request: LIST_TOOLS);

        Assert.Equal(expected: HttpStatusCode.BadRequest, actual: status);
        Assert.Contains(
            expectedSubstring: "The X-Mode header must be one of: All, Issues",
            actualString: body,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnIssuesToolCanBeCalledInIssuesModeAsync()
    {
        using JsonDocument response = await this.CallAsync(mode: "Issues", request: CALL_BODY_CHECK_WITHOUT_ARGUMENTS);

        JsonElement result = response.RootElement.GetProperty("result");
        string[] texts =
        [
            .. result
                .GetProperty("content")
                .EnumerateArray()
                .Select(static block => block.GetProperty("text").GetString() ?? string.Empty),
        ];

        Assert.Contains(
            expected: "Missing required parameter repo",
            collection: texts,
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("All")]
    [InlineData("Issues")]
    public async Task ThePingToolIsNotListedAsync(string? mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        Assert.DoesNotContain(expected: "ping", collection: tools, comparer: StringComparer.Ordinal);
    }

    // pr_checks gives each check run's app and status and the running count, so it replaced commit_check_runs
    [Theory]
    [InlineData(null)]
    [InlineData("All")]
    public async Task TheCommitCheckRunsToolIsNotListedWhilePrChecksIsAsync(string? mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        Assert.DoesNotContain(expected: "commit_check_runs", collection: tools, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "pr_checks", collection: tools, comparer: StringComparer.Ordinal);
    }

    // pr_checks lists a branch's required check names in its required-only mode, so it replaced branch_required_checks
    [Theory]
    [InlineData(null)]
    [InlineData("All")]
    public async Task TheBranchRequiredChecksToolIsNotListedWhilePrChecksIsAsync(string? mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        Assert.DoesNotContain(expected: "branch_required_checks", collection: tools, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "pr_checks", collection: tools, comparer: StringComparer.Ordinal);
    }

    // pr_status gives when the pull request became ready and when auto-merge was last enabled, so it replaced
    // pr_ready_at and pr_auto_merge_at
    [Theory]
    [InlineData(null)]
    [InlineData("All")]
    public async Task TheReadyAtAndAutoMergeAtToolsAreNotListedWhilePrStatusIsAsync(string? mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        Assert.DoesNotContain(expected: "pr_ready_at", collection: tools, comparer: StringComparer.Ordinal);
        Assert.DoesNotContain(expected: "pr_auto_merge_at", collection: tools, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "pr_status", collection: tools, comparer: StringComparer.Ordinal);
    }

    // release_list gives each release's URL and which one is the latest, so it replaced release_view
    [Theory]
    [InlineData(null)]
    [InlineData("All")]
    public async Task TheReleaseViewToolIsNotListedWhileReleaseListIsAsync(string? mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        Assert.DoesNotContain(expected: "release_view", collection: tools, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "release_list", collection: tools, comparer: StringComparer.Ordinal);
    }

    // repo_list filters by text in the repository name and description, so it replaced repo_search
    [Theory]
    [InlineData(null)]
    [InlineData("All")]
    public async Task TheRepoSearchToolIsNotListedWhileRepoListIsAsync(string? mode)
    {
        IReadOnlyList<string> tools = await this.ListToolsAsync(mode);

        Assert.DoesNotContain(expected: "repo_search", collection: tools, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "repo_list", collection: tools, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task ThePingToolCannotBeCalledAsync()
    {
        (_, string body) = await this.SendAsync(mode: null, request: CALL_PING);

        Assert.DoesNotContain(expectedSubstring: "pong", actualString: body, comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public async Task AToolOutsideTheModeIsRefusedNamingTheModeAsync()
    {
        using JsonDocument response = await this.CallAsync(mode: "Issues", request: CALL_PR_VIEW);

        JsonElement error = response.RootElement.GetProperty("error");
        Assert.Equal(expected: -32602, actual: error.GetProperty("code").GetInt32());
        Assert.StartsWith(
            expectedStartString: "The tool is not available in X-Mode Issues",
            actualString: error.GetProperty("message").GetString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task CommentAddOnAPullRequestIsRefusedInIssuesModeAsync()
    {
        using JsonDocument response = await this.CallAsync(mode: "Issues", request: CALL_COMMENT_ADD_ON_PR);

        string text = response.RootElement.GetRawText();
        Assert.Contains(
            expectedSubstring: "comment_add cannot comment on a pull request in X-Mode Issues",
            actualString: text,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(CALL_LABEL_ADD_ON_PR, "label_add")]
    [InlineData(CALL_LABEL_REMOVE_ON_PR, "label_remove")]
    public async Task LabelChangeOnAPullRequestIsRefusedInIssuesModeAsync(string request, string tool)
    {
        using JsonDocument response = await this.CallAsync(mode: "Issues", request: request);

        string text = response.RootElement.GetRawText();
        Assert.Contains(
            expectedSubstring: tool + " cannot change the labels of a pull request in X-Mode Issues",
            actualString: text,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AToolOutsideTheModeIsRefusedBeforeItsArgumentsAreCheckedAsync()
    {
        using JsonDocument response = await this.CallAsync(mode: "Issues", request: CALL_PR_VIEW_WITHOUT_ARGUMENTS);

        JsonElement error = response.RootElement.GetProperty("error");
        Assert.StartsWith(
            expectedStartString: "The tool is not available in X-Mode Issues",
            actualString: error.GetProperty("message").GetString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task WrongArgumentsAreNamedInAToolErrorAsync()
    {
        using JsonDocument response = await this.CallAsync(
            mode: null,
            request: CALL_COMMENT_ADD_WITH_A_GUESSED_PARAMETER
        );

        JsonElement result = response.RootElement.GetProperty("result");
        string[] texts =
        [
            .. result
                .GetProperty("content")
                .EnumerateArray()
                .Select(static block => block.GetProperty("text").GetString() ?? string.Empty),
        ];

        Assert.True(result.GetProperty("isError").GetBoolean(), userMessage: "wrong arguments are a tool error");
        Assert.Contains(
            expected: "Missing required parameter body",
            collection: texts,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(collection: texts, filter: static text =>
            text.StartsWith(
                value: "Unknown parameter text; this tool takes: ",
                comparisonType: StringComparison.Ordinal
            )
        );
    }

    // Every tool the server registers, so the expected list follows the tool methods and never needs editing
    private static async Task<IReadOnlyList<string>> RegisteredToolNamesAsync()
    {
        await using WebApplication app = TestAppFactory.BuildLoopbackApp();

        return [.. app.Services.GetServices<McpServerTool>().Select(static tool => tool.ProtocolTool.Name)];
    }

    private static async Task<IReadOnlyList<string>> RegisteredToolNamesOutsideAdminAsync()
    {
        IReadOnlyList<string> registered = await RegisteredToolNamesAsync();

        return [.. registered.Except(second: AdminOnlyTools, comparer: StringComparer.Ordinal)];
    }

    private async Task<IReadOnlyList<string>> ListToolsAsync(string? mode)
    {
        using JsonDocument response = await this.CallAsync(mode: mode, request: LIST_TOOLS);

        return
        [
            .. response
                .RootElement.GetProperty("result")
                .GetProperty("tools")
                .EnumerateArray()
                .Select(static tool => tool.GetProperty("name").GetString() ?? string.Empty),
        ];
    }

    private async Task<JsonDocument> CallAsync(string? mode, string request)
    {
        (HttpStatusCode status, string body) = await this.SendAsync(mode: mode, request: request);

        Assert.Equal(expected: HttpStatusCode.OK, actual: status);

        return JsonDocument.Parse(JsonRpcMessage(body));
    }

    // The streamable HTTP transport may answer as a server-sent event; the JSON-RPC message is its data line
    private static string JsonRpcMessage(string body)
    {
        string? data = body.Split('\n')
            .Select(static line => line.TrimEnd('\r'))
            .FirstOrDefault(static line => line.StartsWith(value: "data:", comparisonType: StringComparison.Ordinal));

        return data is null ? body : data["data:".Length..].Trim();
    }

    private async Task<(HttpStatusCode Status, string Body)> SendAsync(string? mode, string request)
    {
        await using WebApplication app = TestAppFactory.BuildLoopbackApp();
        await app.StartAsync(this.CancellationToken());

        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            using HttpRequestMessage message = new(
                method: HttpMethod.Post,
                requestUri: new Uri(uriString: "/mcp", uriKind: UriKind.Relative)
            );
            message.Headers.Accept.ParseAdd("application/json");
            message.Headers.Accept.ParseAdd("text/event-stream");
            message.Headers.Authorization = new AuthenticationHeaderValue(scheme: "Bearer", parameter: "caller-token");

            if (mode is not null)
            {
                _ = message.Headers.TryAddWithoutValidation(name: "X-Mode", value: mode);
            }

            message.Content = new StringContent(
                content: request,
                encoding: Encoding.UTF8,
                mediaType: "application/json"
            );

            using HttpResponseMessage response = await client.SendAsync(
                request: message,
                cancellationToken: this.CancellationToken()
            );

            string body = await response.Content.ReadAsStringAsync(this.CancellationToken());

            return (response.StatusCode, body);
        }
        finally
        {
            await app.StopAsync(this.CancellationToken());
        }
    }
}
