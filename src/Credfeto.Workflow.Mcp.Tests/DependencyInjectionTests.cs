using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.Mcp.Arguments;
using Credfeto.Workflow.Mcp.Modes;
using FunFair.Test.Common;
using FunFair.Test.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class DependencyInjectionTests : DependencyInjectionTestsBase
{
    private static readonly string[] ExpectedIssuesToolNames =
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

    // The project administration tools, listed only in the restricted Admin mode
    private static readonly string[] ExpectedAdminOnlyToolNames =
    [
        "repo_projects_enable",
        "workflow_project_create",
        "workflow_project_invite_collaborator",
        "workflow_project_link",
    ];

    public DependencyInjectionTests(ITestOutputHelper output)
        : base(output: output, dependencyInjectionRegistration: Configure) { }

    [Fact]
    public void AllToolsMustBeRegistered()
    {
        IEnumerable<McpServerTool> tools = this.ServiceProvider.GetServices<McpServerTool>();

        string[] names = [.. tools.Select(static tool => tool.ProtocolTool.Name)];

        ToolNameAssert.SameTools(expected: DeclaredToolNames.All, actual: names);
    }

    [Fact]
    public void TheDeclaredToolsAreReadFromTheToolMethods()
    {
        Assert.Contains(expected: "pr_view", collection: DeclaredToolNames.All, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "issue_close", collection: DeclaredToolNames.All, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void ThePingToolIsNotRegistered()
    {
        string[] names =
        [
            .. this.ServiceProvider.GetServices<McpServerTool>().Select(static tool => tool.ProtocolTool.Name),
        ];

        Assert.DoesNotContain(expected: "ping", collection: names, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void TheIssueCommentsToolIsNotRegistered()
    {
        string[] names =
        [
            .. this.ServiceProvider.GetServices<McpServerTool>().Select(static tool => tool.ProtocolTool.Name),
        ];

        Assert.DoesNotContain(expected: "issue_comments", collection: names, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void TheBranchRequiredChecksToolIsNotRegistered()
    {
        string[] names =
        [
            .. this.ServiceProvider.GetServices<McpServerTool>().Select(static tool => tool.ProtocolTool.Name),
        ];

        Assert.DoesNotContain(expected: "branch_required_checks", collection: names, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("pr_ready_at")]
    [InlineData("pr_auto_merge_at")]
    public void ToolsPrStatusReplacedAreNotRegistered(string replaced)
    {
        string[] names =
        [
            .. this.ServiceProvider.GetServices<McpServerTool>().Select(static tool => tool.ProtocolTool.Name),
        ];

        Assert.DoesNotContain(expected: replaced, collection: names, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "pr_status", collection: names, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void TheReleaseViewToolIsNotRegisteredWhileReleaseListIs()
    {
        string[] names =
        [
            .. this.ServiceProvider.GetServices<McpServerTool>().Select(static tool => tool.ProtocolTool.Name),
        ];

        Assert.DoesNotContain(expected: "release_view", collection: names, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "release_list", collection: names, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void TheRepoSearchToolIsNotRegisteredWhileRepoListIs()
    {
        string[] names =
        [
            .. this.ServiceProvider.GetServices<McpServerTool>().Select(static tool => tool.ProtocolTool.Name),
        ];

        Assert.DoesNotContain(expected: "repo_search", collection: names, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "repo_list", collection: names, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void EveryToolDeclaresItsModesAndIsAvailableWithoutAModeUnlessItIsAnAdminTool()
    {
        foreach (McpServerTool tool in this.ServiceProvider.GetServices<McpServerTool>())
        {
            string name = tool.ProtocolTool.Name;

            Assert.Single(tool.Metadata.OfType<InModesAttribute>());

            ToolModes expected = ExpectedAdminOnlyToolNames.Contains(value: name, comparer: StringComparer.Ordinal)
                ? ToolModes.Admin
                : ToolModes.All;
            Assert.True(
                (ToolModeCatalog.ModesOf(tool) & expected) == expected,
                userMessage: name + " must be available in " + ToolModeHeader.NameOf(expected)
            );
        }
    }

    [Fact]
    public void EveryToolButTheAdminToolsIsInTheAllMode()
    {
        ToolModeCatalog catalog = this.ServiceProvider.GetRequiredService<ToolModeCatalog>();

        ToolNameAssert.SameTools(
            expected:
            [
                .. DeclaredToolNames.All.Except(second: ExpectedAdminOnlyToolNames, comparer: StringComparer.Ordinal),
            ],
            actual: catalog.ToolsIn(ToolModes.All)
        );
    }

    [Fact]
    public void EveryToolIsInTheAdminMode()
    {
        ToolModeCatalog catalog = this.ServiceProvider.GetRequiredService<ToolModeCatalog>();

        ToolNameAssert.SameTools(expected: DeclaredToolNames.All, actual: catalog.ToolsIn(ToolModes.Admin));
    }

    [Theory]
    [InlineData("repo_projects_enable")]
    [InlineData("workflow_project_create")]
    [InlineData("workflow_project_invite_collaborator")]
    [InlineData("workflow_project_link")]
    public void AdminToolsAreOnlyAvailableInTheAdminMode(string name)
    {
        ToolModeCatalog catalog = this.ServiceProvider.GetRequiredService<ToolModeCatalog>();

        Assert.True(catalog.IsAvailable(name: name, mode: ToolModes.Admin), userMessage: name + " is an Admin tool");
        Assert.False(catalog.IsAvailable(name: name, mode: ToolModes.All), userMessage: name + " is not in All");
        Assert.False(catalog.IsAvailable(name: name, mode: ToolModes.Issues), userMessage: name + " is not in Issues");
    }

    [Theory]
    [InlineData("workflow_item_add")]
    [InlineData("workflow_field_set")]
    public void BoardWriteToolsAreInTheAllAndAdminModesOnly(string name)
    {
        ToolModeCatalog catalog = this.ServiceProvider.GetRequiredService<ToolModeCatalog>();

        Assert.True(catalog.IsAvailable(name: name, mode: ToolModes.All), userMessage: name + " is in All");
        Assert.True(catalog.IsAvailable(name: name, mode: ToolModes.Admin), userMessage: name + " is in Admin");
        Assert.False(catalog.IsAvailable(name: name, mode: ToolModes.Issues), userMessage: name + " is not in Issues");
    }

    [Fact]
    public void AnUnknownToolNameIsPassedOnInTheAdminModeAsInAll()
    {
        ToolModeCatalog catalog = this.ServiceProvider.GetRequiredService<ToolModeCatalog>();

        Assert.True(catalog.IsAvailable(name: "no_such_tool", mode: ToolModes.Admin), userMessage: "as in All");
        Assert.False(catalog.IsAvailable(name: "no_such_tool", mode: ToolModes.Issues), userMessage: "refused");
    }

    [Fact]
    public void IssuesModeHasExactlyTheIssueTools()
    {
        ToolModeCatalog catalog = this.ServiceProvider.GetRequiredService<ToolModeCatalog>();

        ToolNameAssert.SameTools(expected: ExpectedIssuesToolNames, actual: catalog.ToolsIn(ToolModes.Issues));
    }

    [Theory]
    [InlineData("issue_close")]
    [InlineData("issue_reopen")]
    [InlineData("label_create")]
    [InlineData("pr_view")]
    [InlineData("pr_export")]
    [InlineData("pr_export_fields")]
    [InlineData("run_list")]
    [InlineData("release_list")]
    [InlineData("repo_list")]
    [InlineData("repo_view")]
    [InlineData("repo_fork")]
    [InlineData("repo_sync")]
    [InlineData("branch_delete")]
    [InlineData("repo_invitation_list")]
    [InlineData("repo_invitation_accept")]
    [InlineData("fork_pr_create")]
    [InlineData("auth_status")]
    [InlineData("code_search")]
    [InlineData("no_such_tool")]
    public void IssuesModeRefusesEverythingElse(string name)
    {
        ToolModeCatalog catalog = this.ServiceProvider.GetRequiredService<ToolModeCatalog>();

        Assert.False(
            catalog.IsAvailable(name: name, mode: ToolModes.Issues),
            userMessage: name + " is not an Issues tool"
        );
    }

    [Fact]
    public void AToolWithoutModesIsInNoMode()
    {
        McpServerTool tool = McpServerTool.Create(
            (Func<string>)(static () => "ok"),
            new McpServerToolCreateOptions { Name = "undeclared" }
        );

        Assert.Equal(expected: ToolModes.None, actual: ToolModeCatalog.ModesOf(tool));
        Assert.False(
            new ToolModeCatalog([tool]).IsAvailable(name: "undeclared", mode: ToolModes.All),
            userMessage: "a tool without modes is never available"
        );
    }

    [Theory]
    [InlineData("pr_comments")]
    [InlineData("pr_view")]
    [InlineData("pr_diff")]
    [InlineData("pr_list")]
    [InlineData("branch_compare")]
    [InlineData("issue_view")]
    [InlineData("issue_list")]
    [InlineData("issue_search")]
    [InlineData("pr_search")]
    [InlineData("code_search")]
    [InlineData("repo_list")]
    [InlineData("workflow_list")]
    [InlineData("repo_dependabot_alerts")]
    [InlineData("repo_advisories")]
    [InlineData("advisory_view")]
    [InlineData("image_digest")]
    [InlineData("repo_file")]
    [InlineData("label_history")]
    [InlineData("label_list")]
    [InlineData("repo_collaborators")]
    [InlineData("issue_plan_status")]
    [InlineData("issue_plan_approval")]
    [InlineData("pr_checks")]
    [InlineData("pr_checks_wait")]
    [InlineData("pr_post_merge_runs")]
    [InlineData("pr_status")]
    [InlineData("pr_export")]
    [InlineData("issue_export")]
    [InlineData("pr_export_fields")]
    [InlineData("issue_export_fields")]
    [InlineData("workflow_status_check")]
    [InlineData("workflow_board_items")]
    [InlineData("workflow_status_history")]
    [InlineData("workflow_project_list")]
    [InlineData("workflow_node_id")]
    [InlineData("repo_projects_status")]
    [InlineData("body_check")]
    [InlineData("closing_issue_labels")]
    [InlineData("run_list")]
    [InlineData("run_view")]
    [InlineData("run_log")]
    [InlineData("tag_view")]
    [InlineData("release_list")]
    [InlineData("repo_view")]
    [InlineData("auth_status")]
    [InlineData("comment_view")]
    public void ReadingToolsMustBeReadOnly(string name)
    {
        McpServerTool tool = this.GetTool(name);

        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: name + " should be read only");
    }

    [Fact]
    public void PrViewTakesRepoAndPrAndOptionalFields()
    {
        JsonElement schema = this.GetTool("pr_view").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["exactCheckNames", "fields", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
        Assert.Contains(
            expectedSubstring: "\"array\"",
            actualString: schema.GetProperty("properties").GetProperty("fields").GetProperty("type").GetRawText(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void PrPostMergeRunsTakesRepoAndPr()
    {
        JsonElement schema = this.GetTool("pr_post_merge_runs").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrListTakesRepoAndOptionalFilters()
    {
        JsonElement schema = this.GetTool("pr_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["closingIssues", "head", "issue", "labels", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
        Assert.Contains(
            expectedSubstring: "\"array\"",
            actualString: schema.GetProperty("properties").GetProperty("labels").GetProperty("type").GetRawText(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void IssueViewTakesRepoAndIssueAndOptionalCommentsAndFilters()
    {
        JsonElement schema = this.GetTool("issue_view").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["author", "comments", "issue", "repo", "since"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["issue", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueExportTakesRepoAndIssue()
    {
        JsonElement schema = this.GetTool("issue_export").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["issue", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrExportTakesRepoAndPr()
    {
        JsonElement schema = this.GetTool("pr_export").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueExportFieldsTakesRepoIssueAndFields()
    {
        JsonElement schema = this.GetTool("issue_export_fields").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["fields", "issue", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["fields", "issue", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrExportFieldsTakesRepoPrAndFields()
    {
        JsonElement schema = this.GetTool("pr_export_fields").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["fields", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["fields", "pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssuePlanStatusTakesRepoAndIssue()
    {
        JsonElement schema = this.GetTool("issue_plan_status").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["issue", "repo"], actual: RequiredNames(schema));
    }

    // The ignored logins and PR creator come from server configuration, so the caller cannot pass them
    [Fact]
    public void IssuePlanApprovalTakesRepoAndIssue()
    {
        JsonElement schema = this.GetTool("issue_plan_approval").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["issue", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueAddSubIssueTakesRepoAndIssueAndSubIssue()
    {
        JsonElement schema = this.GetTool("issue_add_sub_issue").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "repo", "subIssue"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["issue", "repo", "subIssue"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueAddSubIssueIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("issue_add_sub_issue");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "issue_add_sub_issue writes the issue");
        Assert.False(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "issue_add_sub_issue only adds a link"
        );
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "issue_add_sub_issue is idempotent");
    }

    [Fact]
    public void IssueCloseTakesRepoAndIssueAndReasonAndOptionalComment()
    {
        JsonElement schema = this.GetTool("issue_close").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["comment", "issue", "reason", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["issue", "reason", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueCloseIsAnIdempotentDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("issue_close");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "issue_close writes the issue");
        Assert.True(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "issue_close is destructive");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "issue_close is idempotent");
    }

    [Fact]
    public void IssueReopenTakesRepoAndIssueAndOptionalComment()
    {
        JsonElement schema = this.GetTool("issue_reopen").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["comment", "issue", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["issue", "repo"], actual: RequiredNames(schema));
    }

    [Theory]
    [InlineData("pr_close")]
    [InlineData("pr_reopen")]
    public void PrStateToolsTakeRepoAndPrAndOptionalComment(string name)
    {
        JsonElement schema = this.GetTool(name).ProtocolTool.InputSchema;

        Assert.Equal(expected: ["comment", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Theory]
    [InlineData("issue_reopen")]
    [InlineData("pr_reopen")]
    public void ReopenToolsAreIdempotentNonDestructiveWrites(string name)
    {
        McpServerTool tool = this.GetTool(name);

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: name + " changes the state");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: name + " is not destructive");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: name + " is idempotent");
    }

    [Fact]
    public void PrCloseIsAnIdempotentDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_close");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_close writes the pull request");
        Assert.True(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "pr_close is destructive");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "pr_close is idempotent");
    }

    [Fact]
    public void IssueSearchTakesRepoAndTextAndOptionalStateLimitAndTitleOnly()
    {
        JsonElement schema = this.GetTool("issue_search").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["limit", "repo", "state", "text", "titleOnly"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "text"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrSearchTakesRepoAndTextAndOptionalStateAndLimit()
    {
        JsonElement schema = this.GetTool("pr_search").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["limit", "repo", "state", "text"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "text"], actual: RequiredNames(schema));
    }

    [Fact]
    public void CodeSearchTakesRepoAndTextAndOptionalLimit()
    {
        JsonElement schema = this.GetTool("code_search").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["limit", "repo", "text"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "text"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoFileTakesRepoAndPathAndOptionalRef()
    {
        JsonElement schema = this.GetTool("repo_file").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["path", "ref", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["path", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void TagViewTakesRepoAndTag()
    {
        JsonElement schema = this.GetTool("tag_view").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo", "tag"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "tag"], actual: RequiredNames(schema));
    }

    [Fact]
    public void ReleaseListTakesRepo()
    {
        JsonElement schema = this.GetTool("release_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoListTakesOwnerAndOptionalArchivedAndText()
    {
        JsonElement schema = this.GetTool("repo_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["includeArchived", "owner", "text"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["owner"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowListTakesRepo()
    {
        JsonElement schema = this.GetTool("workflow_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoDependabotAlertsTakesRepoAndOptionalFilters()
    {
        JsonElement schema = this.GetTool("repo_dependabot_alerts").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["limit", "repo", "severity", "state"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoDependabotAlertDismissTakesRepoAlertsReasonCommentAndOptionalPackage()
    {
        JsonElement schema = this.GetTool("repo_dependabot_alert_dismiss").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["alerts", "comment", "package", "reason", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["alerts", "comment", "reason", "repo"], actual: RequiredNames(schema));
        Assert.Contains(
            expectedSubstring: "\"array\"",
            actualString: schema.GetProperty("properties").GetProperty("alerts").GetProperty("type").GetRawText(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void RepoDependabotAlertDismissIsANonIdempotentDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("repo_dependabot_alert_dismiss");

        Assert.False(
            tool.ProtocolTool.Annotations?.ReadOnlyHint,
            userMessage: "repo_dependabot_alert_dismiss writes the alerts"
        );
        Assert.True(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "repo_dependabot_alert_dismiss is destructive"
        );
        Assert.False(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "repo_dependabot_alert_dismiss is not idempotent"
        );
    }

    [Fact]
    public void RepoAdvisoriesTakesRepo()
    {
        JsonElement schema = this.GetTool("repo_advisories").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void AdvisoryViewTakesGhsa()
    {
        JsonElement schema = this.GetTool("advisory_view").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["ghsa"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["ghsa"], actual: RequiredNames(schema));
    }

    [Fact]
    public void ImageDigestTakesReferenceAndOptionalPlatform()
    {
        JsonElement schema = this.GetTool("image_digest").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["platform", "reference"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["reference"], actual: RequiredNames(schema));
    }

    [Fact]
    public void LabelHistoryTakesRepoAndOptionalItemAndLabel()
    {
        JsonElement schema = this.GetTool("label_history").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "label", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowStatusHistoryTakesRepoAndOptionalItem()
    {
        JsonElement schema = this.GetTool("workflow_status_history").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void LabelListTakesRepo()
    {
        JsonElement schema = this.GetTool("label_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowProjectListTakesRepo()
    {
        JsonElement schema = this.GetTool("workflow_project_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowNodeIdTakesRepoAndOptionalTarget()
    {
        JsonElement schema = this.GetTool("workflow_node_id").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "pr", "project", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoProjectsStatusTakesRepo()
    {
        JsonElement schema = this.GetTool("repo_projects_status").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoCollaboratorsTakesRepo()
    {
        JsonElement schema = this.GetTool("repo_collaborators").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoViewTakesRepo()
    {
        JsonElement schema = this.GetTool("repo_view").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoForkTakesRepo()
    {
        JsonElement schema = this.GetTool("repo_fork").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoForkIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("repo_fork");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "repo_fork creates a fork");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "repo_fork is not destructive");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "repo_fork is idempotent");
    }

    [Fact]
    public void RepoSyncTakesRepoAndOptionalBranch()
    {
        JsonElement schema = this.GetTool("repo_sync").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["branch", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoSyncIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("repo_sync");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "repo_sync updates a branch");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "repo_sync only fast-forwards");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "repo_sync is idempotent");
    }

    [Fact]
    public void RepoInvitationListTakesTheOwner()
    {
        JsonElement schema = this.GetTool("repo_invitation_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["owner"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["owner"], actual: RequiredNames(schema));
        Assert.True(
            this.GetTool("repo_invitation_list").ProtocolTool.Annotations?.ReadOnlyHint,
            userMessage: "repo_invitation_list only reads"
        );
    }

    [Fact]
    public void RepoInvitationAcceptTakesTheOwnerAndId()
    {
        JsonElement schema = this.GetTool("repo_invitation_accept").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["id", "owner"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["id", "owner"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RepoInvitationAcceptIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("repo_invitation_accept");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "repo_invitation_accept accepts");
        Assert.False(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "repo_invitation_accept never declines"
        );
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "repo_invitation_accept is idempotent");
    }

    [Fact]
    public void AuthStatusTakesAnOptionalRateLimit()
    {
        JsonElement schema = this.GetTool("auth_status").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["rateLimit"], actual: PropertyNames(schema));
        Assert.False(
            schema.TryGetProperty(propertyName: "required", value: out JsonElement required)
                && required.GetArrayLength() > 0,
            userMessage: "rateLimit should be optional"
        );
    }

    [Fact]
    public void IssueListTakesRepo()
    {
        JsonElement schema = this.GetTool("issue_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RunListTakesRepoAndOptionalFilters()
    {
        JsonElement schema = this.GetTool("run_list").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["branch", "limit", "repo", "sha", "workflow"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RunViewTakesRepoAndRun()
    {
        JsonElement schema = this.GetTool("run_view").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo", "run"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "run"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RunLogTakesRepoAndRunAndOptionalJobLinesAndSearch()
    {
        JsonElement schema = this.GetTool("run_log").ProtocolTool.InputSchema;

        Assert.Equal(
            expected: ["context", "fromLine", "grep", "job", "lines", "maxMatches", "repo", "run"],
            actual: PropertyNames(schema)
        );
        Assert.Equal(expected: ["repo", "run"], actual: RequiredNames(schema));
    }

    [Fact]
    public void RunRerunTakesRepoAndRun()
    {
        JsonElement schema = this.GetTool("run_rerun").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo", "run"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "run"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowRunTakesRepoAndWorkflowAndOptionalRefAndInputs()
    {
        JsonElement schema = this.GetTool("workflow_run").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["inputs", "ref", "repo", "workflow"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "workflow"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowRunIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("workflow_run");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "workflow_run starts a run");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "workflow_run is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "workflow_run is not idempotent");
    }

    [Fact]
    public void RunRerunIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("run_rerun");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "run_rerun starts a run attempt");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "run_rerun is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "run_rerun is not idempotent");
    }

    [Fact]
    public void BodyCheckTakesRepoAndBody()
    {
        JsonElement schema = this.GetTool("body_check").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueCreateTakesRepoPriorityTitleBodyAndOptionalLabelsAndAssignees()
    {
        JsonElement schema = this.GetTool("issue_create").ProtocolTool.InputSchema;

        Assert.Equal(
            expected: ["assignSelf", "assignees", "body", "labels", "priority", "repo", "title"],
            actual: PropertyNames(schema)
        );
        Assert.Equal(expected: ["body", "priority", "repo", "title"], actual: RequiredNames(schema));
        Assert.Contains(
            expectedSubstring: "\"array\"",
            actualString: schema.GetProperty("properties").GetProperty("labels").GetProperty("type").GetRawText(),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"array\"",
            actualString: schema.GetProperty("properties").GetProperty("assignees").GetProperty("type").GetRawText(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void IssueCreateIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("issue_create");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "issue_create writes an issue");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "issue_create is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "issue_create is not idempotent");
    }

    [Fact]
    public void IssueCreateTrackerTakesRepoTitleBodyAndOptionalLabelsAndAssigneesButNoPriority()
    {
        JsonElement schema = this.GetTool("issue_create_tracker").ProtocolTool.InputSchema;

        Assert.Equal(
            expected: ["assignSelf", "assignees", "body", "labels", "repo", "title"],
            actual: PropertyNames(schema)
        );
        Assert.Equal(expected: ["body", "repo", "title"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueCreateTrackerIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("issue_create_tracker");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "issue_create_tracker writes an issue");
        Assert.False(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "issue_create_tracker is not destructive"
        );
        Assert.False(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "issue_create_tracker is not idempotent"
        );
    }

    [Fact]
    public void IssuePostPlanTakesRepoIssueAndBody()
    {
        JsonElement schema = this.GetTool("issue_post_plan").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "issue", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "issue", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssuePostPlanIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("issue_post_plan");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "issue_post_plan posts a comment");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "issue_post_plan is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "issue_post_plan is not idempotent");
    }

    [Fact]
    public void IssueBlockTakesRepoIssueAndBody()
    {
        JsonElement schema = this.GetTool("issue_block").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "issue", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "issue", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrBlockTakesRepoPrAndBody()
    {
        JsonElement schema = this.GetTool("pr_block").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "pr", "repo"], actual: RequiredNames(schema));
    }

    [Theory]
    [InlineData("issue_block")]
    [InlineData("pr_block")]
    public void BlockToolsAreNonIdempotentNonDestructiveWrites(string name)
    {
        McpServerTool tool = this.GetTool(name);

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: name + " posts a comment");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: name + " is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: name + " is not idempotent");
    }

    [Fact]
    public void PrCreateTakesRepoHeadTitleBodyAndOptionalBase()
    {
        JsonElement schema = this.GetTool("pr_create").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["base", "body", "head", "repo", "title"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "head", "repo", "title"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrCreateIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_create");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_create writes a pull request");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "pr_create is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "pr_create is not idempotent");
    }

    [Fact]
    public void ForkPrCreateTakesRepoHeadRepoHeadTitleBodyAndOptionalBase()
    {
        JsonElement schema = this.GetTool("fork_pr_create").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["base", "body", "head", "headRepo", "repo", "title"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "head", "headRepo", "repo", "title"], actual: RequiredNames(schema));
    }

    [Fact]
    public void ForkPrCreateIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("fork_pr_create");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "fork_pr_create writes a pull request");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "fork_pr_create is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "fork_pr_create is not idempotent");
    }

    [Fact]
    public void PrEditTakesRepoPrAndOptionalTitleBodyPriorityAndAssignSelf()
    {
        JsonElement schema = this.GetTool("pr_edit").ProtocolTool.InputSchema;

        Assert.Equal(
            expected: ["assignSelf", "body", "pr", "priority", "repo", "title"],
            actual: PropertyNames(schema)
        );
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrEditIsAnIdempotentDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_edit");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_edit writes a pull request");
        Assert.True(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "pr_edit replaces the title and body");
        Assert.True(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "pr_edit repeated changes nothing more"
        );
    }

    [Fact]
    public void PrSyncLabelsTakesRepoPrAndOptionalAssignSelf()
    {
        JsonElement schema = this.GetTool("pr_sync_labels").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["assignSelf", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrSyncLabelsIsAnIdempotentWriteThatRemovesNothing()
    {
        McpServerTool tool = this.GetTool("pr_sync_labels");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_sync_labels adds labels");
        Assert.False(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "pr_sync_labels never removes a label"
        );
        Assert.True(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "pr_sync_labels repeated adds nothing more"
        );
    }

    [Fact]
    public void IssueEditTakesRepoIssueAndOptionalTitleBodyPriorityAndAssignSelf()
    {
        JsonElement schema = this.GetTool("issue_edit").ProtocolTool.InputSchema;

        Assert.Equal(
            expected: ["assignSelf", "body", "issue", "priority", "repo", "title"],
            actual: PropertyNames(schema)
        );
        Assert.Equal(expected: ["issue", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void IssueEditIsAnIdempotentDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("issue_edit");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "issue_edit writes an issue");
        Assert.True(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "issue_edit replaces the title and body"
        );
        Assert.True(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "issue_edit repeated changes nothing more"
        );
    }

    [Fact]
    public void PrHandOffTakesRepoPrTitleDescriptionAndOptionalRecord()
    {
        JsonElement schema = this.GetTool("pr_hand_off").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["description", "pr", "record", "repo", "title"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["description", "pr", "repo", "title"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrHandOffIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_hand_off");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_hand_off writes a pull request");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "pr_hand_off is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "pr_hand_off is not idempotent");
    }

    [Fact]
    public void PrFinaliseDependencyTakesRepoAndPr()
    {
        JsonElement schema = this.GetTool("pr_finalise_dependency").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrFinaliseDependencyIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_finalise_dependency");

        Assert.False(
            tool.ProtocolTool.Annotations?.ReadOnlyHint,
            userMessage: "pr_finalise_dependency writes a pull request"
        );
        Assert.False(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "pr_finalise_dependency is not destructive"
        );
        Assert.True(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "pr_finalise_dependency repeated changes nothing more"
        );
    }

    [Fact]
    public void PrAutoMergeTakesRepoPrAndHeadSha()
    {
        JsonElement schema = this.GetTool("pr_auto_merge").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["headSha", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["headSha", "pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrAutoMergeIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_auto_merge");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_auto_merge writes a pull request");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "pr_auto_merge is not destructive");
        Assert.True(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "pr_auto_merge repeated changes nothing more"
        );
    }

    [Fact]
    public void PrTakeBackTakesRepoPrAndBody()
    {
        JsonElement schema = this.GetTool("pr_take_back").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrTakeBackIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_take_back");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_take_back writes a pull request");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "pr_take_back is not destructive");
        Assert.False(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "pr_take_back posts a comment each time"
        );
    }

    [Fact]
    public void PrDiffTakesRepoAndPrAndOptionalMode()
    {
        JsonElement schema = this.GetTool("pr_diff").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["mode", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrReplyTakesRepoAndPrAndCommentIdAndBody()
    {
        JsonElement schema = this.GetTool("pr_reply").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "commentId", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "commentId", "pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrReplyIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_reply");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_reply writes a comment");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "pr_reply is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "pr_reply is not idempotent");
    }

    [Fact]
    public void PrReviewCommentTakesRepoAndPrAndPathAndLinesAndSideAndBody()
    {
        JsonElement schema = this.GetTool("pr_review_comment").ProtocolTool.InputSchema;

        Assert.Equal(
            expected: ["body", "line", "path", "pr", "repo", "side", "startLine"],
            actual: PropertyNames(schema)
        );
        Assert.Equal(expected: ["body", "line", "path", "pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrReviewCommentIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("pr_review_comment");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "pr_review_comment writes a comment");
        Assert.False(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "pr_review_comment is not destructive"
        );
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "pr_review_comment is not idempotent");
    }

    [Fact]
    public void CommentAddTakesRepoAndBodyAndOptionalTarget()
    {
        JsonElement schema = this.GetTool("comment_add").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "issue", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void CommentAddWithoutArgumentsNamesEveryMissingParameter()
    {
        ToolArgumentCatalog catalog = this.ServiceProvider.GetRequiredService<ToolArgumentCatalog>();

        Assert.Equal(
            expected: ["Missing required parameter body", "Missing required parameter repo"],
            actual: catalog.ProblemsWith(name: "comment_add", argumentNames: [])
        );
    }

    [Fact]
    public void IssueSearchWithAGuessedParameterNamesItAndTheAcceptedParameters()
    {
        ToolArgumentCatalog catalog = this.ServiceProvider.GetRequiredService<ToolArgumentCatalog>();

        Assert.Equal(
            expected:
            [
                "Missing required parameter text",
                "Unknown parameter query; this tool takes: limit, repo, state, text, titleOnly",
            ],
            actual: catalog.ProblemsWith(name: "issue_search", argumentNames: ["repo", "query"])
        );
    }

    [Fact]
    public void CommentAddIsANonIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("comment_add");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "comment_add writes a comment");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "comment_add is not destructive");
        Assert.False(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "comment_add is not idempotent");
    }

    [Fact]
    public void CommentViewTakesRepoAndCommentIdAndOptionalTarget()
    {
        JsonElement schema = this.GetTool("comment_view").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["commentId", "issue", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["commentId", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void CommentEditTakesRepoAndCommentIdAndBodyAndOptionalTarget()
    {
        JsonElement schema = this.GetTool("comment_edit").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["body", "commentId", "issue", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["body", "commentId", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void CommentEditWithoutArgumentsNamesEveryMissingParameter()
    {
        ToolArgumentCatalog catalog = this.ServiceProvider.GetRequiredService<ToolArgumentCatalog>();

        Assert.Equal(
            expected:
            [
                "Missing required parameter body",
                "Missing required parameter commentId",
                "Missing required parameter repo",
            ],
            actual: catalog.ProblemsWith(name: "comment_edit", argumentNames: [])
        );
    }

    [Fact]
    public void CommentEditIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("comment_edit");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "comment_edit writes a comment");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "comment_edit is not destructive");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "comment_edit is idempotent");
    }

    [Fact]
    public void BranchCompareTakesRepoBaseAndHead()
    {
        JsonElement schema = this.GetTool("branch_compare").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["base", "head", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["base", "head", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void BranchDeleteTakesRepoAndBranch()
    {
        JsonElement schema = this.GetTool("branch_delete").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["branch", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["branch", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void BranchDeleteIsADestructiveNonIdempotentWrite()
    {
        McpServerTool tool = this.GetTool("branch_delete");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "branch_delete deletes a branch");
        Assert.True(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "branch_delete is destructive");
        Assert.False(
            tool.ProtocolTool.Annotations?.IdempotentHint,
            userMessage: "branch_delete reports a branch already deleted as not found"
        );
    }

    [Fact]
    public void PrChecksTakesRepoAndOptionalTargets()
    {
        JsonElement schema = this.GetTool("pr_checks").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["all", "branch", "pr", "repo", "requiredOnly", "sha"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void PrChecksWaitTakesRepoOptionalTargetsAndTimeout()
    {
        JsonElement schema = this.GetTool("pr_checks_wait").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["all", "branch", "pr", "repo", "sha", "timeoutMinutes"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void ClosingIssueLabelsTakesRepoAndPr()
    {
        JsonElement schema = this.GetTool("closing_issue_labels").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["pr", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowStatusCheckTakesRepoAndOptionalWorkItems()
    {
        JsonElement schema = this.GetTool("workflow_status_check").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowBoardItemsTakesRepo()
    {
        JsonElement schema = this.GetTool("workflow_board_items").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowStatusSetTakesRepoAndStatusAndOptionalWorkItems()
    {
        JsonElement schema = this.GetTool("workflow_status_set").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "pr", "repo", "status"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["repo", "status"], actual: RequiredNames(schema));
    }

    [Fact]
    public void WorkflowStatusSetIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("workflow_status_set");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "workflow_status_set writes the board");
        Assert.False(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "workflow_status_set is not destructive"
        );
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "workflow_status_set is idempotent");
    }

    [Fact]
    public void WorkflowStatusSetDescriptionSaysTheHumanGateIsRefused()
    {
        McpServerTool tool = this.GetTool("workflow_status_set");

        Assert.Contains(
            expectedSubstring: "only a human can move an item to Approved, on the board",
            actualString: tool.ProtocolTool.Description,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("label_add")]
    [InlineData("label_remove")]
    public void LabelToolsTakeRepoAndLabelsAndOptionalTarget(string name)
    {
        JsonElement schema = this.GetTool(name).ProtocolTool.InputSchema;

        Assert.Equal(expected: ["issue", "labels", "pr", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["labels", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void LabelAddIsAnIdempotentNonDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("label_add");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "label_add writes labels");
        Assert.False(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "label_add is not destructive");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "label_add is idempotent");
    }

    [Fact]
    public void LabelRemoveIsAnIdempotentDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("label_remove");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "label_remove writes labels");
        Assert.True(tool.ProtocolTool.Annotations?.DestructiveHint, userMessage: "label_remove is destructive");
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "label_remove is idempotent");
    }

    [Fact]
    public void LabelCreateTakesRepoNameDescriptionAndColor()
    {
        JsonElement schema = this.GetTool("label_create").ProtocolTool.InputSchema;

        Assert.Equal(expected: ["color", "description", "name", "repo"], actual: PropertyNames(schema));
        Assert.Equal(expected: ["color", "description", "name", "repo"], actual: RequiredNames(schema));
    }

    [Fact]
    public void LabelCreateIsAnIdempotentDestructiveWrite()
    {
        McpServerTool tool = this.GetTool("label_create");

        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint, userMessage: "label_create writes labels");
        Assert.True(
            tool.ProtocolTool.Annotations?.DestructiveHint,
            userMessage: "label_create can overwrite an existing label"
        );
        Assert.True(tool.ProtocolTool.Annotations?.IdempotentHint, userMessage: "label_create is idempotent");
    }

    private static string[] PropertyNames(JsonElement schema)
    {
        return
        [
            .. schema
                .GetProperty("properties")
                .EnumerateObject()
                .Select(static p => p.Name)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string[] RequiredNames(JsonElement schema)
    {
        return
        [
            .. schema
                .GetProperty("required")
                .EnumerateArray()
                .Select(static r => r.GetString() ?? string.Empty)
                .Order(StringComparer.Ordinal),
        ];
    }

    private McpServerTool GetTool(string name)
    {
        return this
            .ServiceProvider.GetServices<McpServerTool>()
            .Single(tool => StringComparer.Ordinal.Equals(x: tool.ProtocolTool.Name, y: name));
    }

    private static IServiceCollection Configure(IServiceCollection services)
    {
        // Registered so each tool binds its reader as a service instead of a JSON argument
        return AddRepositoryMocks(services)
            .AddMockedService<IPullRequestCommentsReader>()
            .AddMockedService<IBranchCompareService>()
            .AddMockedService<IBranchDeleteService>()
            .AddMockedService<IPullRequestService>()
            .AddMockedService<IPullRequestListService>()
            .AddMockedService<ILabelService>()
            .AddMockedService<ILabelListService>()
            .AddMockedService<ILabelHistoryReader>()
            .AddMockedService<IWorkflowStatusHistoryReader>()
            .AddMockedService<IWorkflowBoardOperations>()
            .AddMockedService<IIssueService>()
            .AddMockedService<IIssueCreateService>()
            .AddMockedService<IIssuePostPlanService>()
            .AddMockedService<IBlockService>()
            .AddMockedService<IIssueEditService>()
            .AddMockedService<IIssueSearchService>()
            .AddMockedService<IPrSearchService>()
            .AddMockedService<ICodeSearchService>()
            .AddMockedService<IAuthStatusService>()
            .AddMockedService<IWorkflowListService>()
            .AddMockedService<IDependabotAlertsService>()
            .AddMockedService<IDependabotAlertDismissService>()
            .AddMockedService<ISecurityAdvisoriesService>()
            .AddMockedService<IAdvisoryViewService>()
            .AddMockedService<IImageDigestService>()
            .AddMockedService<IRunListService>()
            .AddMockedService<IRunViewService>()
            .AddMockedService<IRunLogService>()
            .AddMockedService<IRunRerunService>()
            .AddMockedService<IWorkflowRunService>()
            .AddMockedService<IIssuePlanStatusReader>()
            .AddMockedService<IIssuePlanApprovalReader>()
            .AddMockedService<IPrCreateService>()
            .AddMockedService<IPrEditService>()
            .AddMockedService<IPrSyncLabelsService>()
            .AddMockedService<IPrFinaliseDependencyService>()
            .AddMockedService<IPrAutoMergeService>()
            .AddMockedService<IPrHandOffService>()
            .AddMockedService<IPrTakeBackService>()
            .AddMockedService<IPrReplyService>()
            .AddMockedService<IPrReviewCommentService>()
            .AddMockedService<IPrDiffService>()
            .AddMockedService<ICommentAddService>()
            .AddMockedService<ICommentEditService>()
            .AddMockedService<ICommentViewService>()
            .AddMockedService<IBodyCheckService>()
            .AddMockedService<IPrChecksService>()
            .AddMockedService<IPrPostMergeRunsService>()
            .AddMockedService<IPrChecksWaitService>()
            .AddMockedService<IClosingIssueLabelsService>()
            .AddMockedService<IWorkflowStatusCheckService>()
            .AddMockedService<IWorkflowStatusSetService>()
            .AddMockedService<IReopenedBoardStatus>()
            .AddMockedService<IPrStatusService>()
            .AddMockedService<IPrReadyAtService>()
            .AddMockedService<IPrAutoMergeAtService>()
            .AddMcpTools();
    }

    private static IServiceCollection AddRepositoryMocks(IServiceCollection services)
    {
        return services
            .AddMockedService<IRepoFileService>()
            .AddMockedService<ITagViewService>()
            .AddMockedService<IReleaseService>()
            .AddMockedService<IIssueListService>()
            .AddMockedService<IRepositoryListService>()
            .AddMockedService<IRepoCollaboratorsService>()
            .AddMockedService<IRepoViewService>()
            .AddMockedService<IRepoForkService>()
            .AddMockedService<IRepoSyncService>()
            .AddMockedService<IRepoInvitationService>()
            .AddMockedService<IWorkflowBoardItemWriter>()
            .AddMockedService<IWorkflowProjectAdministration>()
            .AddMockedService<IForkPrCreateService>()
            .AddMockedService<IIssueExportService>()
            .AddMockedService<IPrExportService>()
            .AddMockedService<IItemFieldExportService>();
    }
}
