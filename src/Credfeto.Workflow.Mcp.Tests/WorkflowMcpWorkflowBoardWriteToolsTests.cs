using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using FunFair.Test.Common;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class WorkflowMcpWorkflowBoardWriteToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string HUMAN_ONLY = "only a human can move an item to Approved, on the board";
    private const string FIELD = "Priority";

    private static readonly string[] StateParameterNames = ["status", "option"];

    private static readonly Uri ItemUrl = new("https://github.com/credfeto/credfeto-workflow-mcp/issues/3");

    private readonly IWorkflowProjectAdministration _administration;
    private readonly IWorkflowStatusSetService _statusSetService;
    private readonly IWorkflowBoardItemWriter _writer;

    public WorkflowMcpWorkflowBoardWriteToolsTests()
    {
        this._writer = GetSubstitute<IWorkflowBoardItemWriter>();
        this._administration = GetSubstitute<IWorkflowProjectAdministration>();
        this._statusSetService = GetSubstitute<IWorkflowStatusSetService>();
    }

    [Fact]
    public async Task WorkflowItemAddReturnsWhatTheWriterAddedAsync()
    {
        WorkflowItemAddResult expected = new(ItemUrl: ItemUrl, ProjectNumber: 7, ItemId: "PVTI_a");
        this._writer.AddItemAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: 3,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowItemAddResult actual = await this.WorkflowItemAddAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowItemAddFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in BoardItemFailures())
        {
            this._writer.AddItemAsync(
                    repository: REPOSITORY,
                    pullRequest: null,
                    issue: 3,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            await AssertReportedAsync(failure: failure, call: this.WorkflowItemAddAsync);
        }
    }

    [Fact]
    public Task WorkflowItemAddOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._writer.AddItemAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: 3,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        return AssertNotReportedAsync(failure: failure, call: this.WorkflowItemAddAsync);
    }

    [Fact]
    public async Task WorkflowFieldSetPassesTheValueToTheWriterAsync()
    {
        WorkflowFieldSetResult expected = new(
            ItemUrl: ItemUrl,
            ProjectNumber: 7,
            ItemId: "PVTI_a",
            Field: FIELD,
            Value: "High"
        );
        this._writer.SetFieldAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: 3,
                field: FIELD,
                value: new(Text: null, Number: null, Option: "High"),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowFieldSetResult actual = await this.WorkflowFieldSetAsync(option: "High");

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowFieldSetFailuresAreReportedToTheCallerAsync()
    {
        IReadOnlyList<Exception> failures =
        [
            .. BoardItemFailures(),
            new WorkflowFieldNotFoundException("project 7 linked to " + REPOSITORY + " has no field named Priority"),
            new WorkflowFieldRefusedException("the Status field holds the workflow status"),
            new WorkflowFieldOptionNotFoundException("the Priority field has no option named Urgent"),
            new LeakCheckFailedException("could not check the text"),
        ];

        foreach (Exception failure in failures)
        {
            this.WorkflowFieldSetFailsWith(failure);

            await AssertReportedAsync(failure: failure, call: () => this.WorkflowFieldSetAsync(option: "High"));
        }
    }

    [Fact]
    public Task WorkflowFieldSetOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.WorkflowFieldSetFailsWith(failure);

        return AssertNotReportedAsync(failure: failure, call: () => this.WorkflowFieldSetAsync(option: "High"));
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("approved")]
    [InlineData(" APPROVED ")]
    [InlineData("aPpRoVeD")]
    public async Task WorkflowFieldSetRefusesTheHumanGateWithoutCallingTheWriterAsync(string option)
    {
        McpException exception = await Assert.ThrowsAsync<McpException>(() =>
            this.WorkflowFieldSetAsync(option: option)
        );

        Assert.Equal(expected: HUMAN_ONLY, actual: exception.Message);
        await this.AssertNothingWrittenAsync();
    }

    // Every tool that takes a workflow status or an option by name is listed here, so a new one cannot skip the
    // guard tests
    [Fact]
    public void OnlyTheGuardedToolsTakeAStatusOrAnOption()
    {
        string[] tools =
        [
            .. typeof(WorkflowMcpTools)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(static method =>
                    method.GetCustomAttribute<McpServerToolAttribute>() is not null
                    && method.GetParameters().Any(static parameter => TakesAState(parameter))
                )
                .Select(static method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name ?? string.Empty)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(
            expected: ["workflow_field_set", "workflow_status_set"],
            actual: tools,
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("approved")]
    [InlineData("APPROVED")]
    public async Task NoToolCanMoveAnItemToTheHumanGateAsync(string state)
    {
        McpException statusSet = await Assert.ThrowsAsync<McpException>(() =>
            WorkflowMcpTools.WorkflowStatusSetAsync(
                repo: REPOSITORY,
                status: state,
                service: this._statusSetService,
                issue: 3,
                cancellationToken: this.CancellationToken()
            )
        );
        McpException fieldSet = await Assert.ThrowsAsync<McpException>(() => this.WorkflowFieldSetAsync(option: state));

        Assert.Equal(expected: HUMAN_ONLY, actual: statusSet.Message);
        Assert.Equal(expected: HUMAN_ONLY, actual: fieldSet.Message);
        _ = await this
            ._statusSetService.DidNotReceiveWithAnyArgs()
            .SetAsync(
                repository: default!,
                pullRequest: default,
                issue: default,
                status: default!,
                cancellationToken: this.CancellationToken()
            );
        await this.AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task WorkflowProjectCreateReturnsTheBoardAsync()
    {
        WorkflowProjectCreateResult expected = new(
            Repository: REPOSITORY,
            Owner: "credfeto",
            Number: 7,
            NodeId: "PVT_a",
            Created: true
        );
        this._administration.CreateAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        WorkflowProjectCreateResult actual = await this.WorkflowProjectCreateAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowProjectCreateFailuresAreReportedToTheCallerAsync()
    {
        IReadOnlyList<Exception> failures =
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            new WorkflowBoardAmbiguousException("more than one project titled Workflow is linked to " + REPOSITORY),
            new WorkflowBoardInvalidException("could not read the projects of " + REPOSITORY),
            new WorkflowBoardProvisionFailedException(
                "could not create the Workflow board for " + REPOSITORY + ": creating the project failed"
            ),
            new WorkflowProjectAdminFailedException("no Workflow board the caller can see is linked to " + REPOSITORY),
        ];

        foreach (Exception failure in failures)
        {
            this._administration.CreateAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
                .ThrowsAsync(failure);

            await AssertReportedAsync(failure: failure, call: this.WorkflowProjectCreateAsync);
        }
    }

    [Fact]
    public Task WorkflowProjectCreateOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubGraphQlException failure = new("upstream detail");
        this._administration.CreateAsync(repository: REPOSITORY, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        return AssertNotReportedAsync(failure: failure, call: this.WorkflowProjectCreateAsync);
    }

    [Fact]
    public async Task WorkflowProjectLinkReturnsTheLinkedProjectAsync()
    {
        WorkflowProjectLinkResult expected = new(Repository: REPOSITORY, Owner: "credfeto", Number: 7, NodeId: "PVT_a");
        this._administration.LinkAsync(
                repository: REPOSITORY,
                project: 7,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowProjectLinkResult actual = await this.WorkflowProjectLinkAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowProjectLinkFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in ProjectAdminFailures())
        {
            this._administration.LinkAsync(
                    repository: REPOSITORY,
                    project: 7,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            await AssertReportedAsync(failure: failure, call: this.WorkflowProjectLinkAsync);
        }
    }

    [Fact]
    public async Task WorkflowProjectInviteCollaboratorDefaultsToWriterAsync()
    {
        WorkflowProjectInviteResult expected = new(
            Repository: REPOSITORY,
            ProjectNumber: 7,
            Login: "octocat",
            Role: "Writer"
        );
        this._administration.InviteCollaboratorAsync(
                repository: REPOSITORY,
                login: "octocat",
                role: "Writer",
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        WorkflowProjectInviteResult actual = await this.WorkflowProjectInviteCollaboratorAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task WorkflowProjectInviteCollaboratorFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in ProjectAdminFailures())
        {
            this._administration.InviteCollaboratorAsync(
                    repository: REPOSITORY,
                    login: "octocat",
                    role: "Writer",
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            await AssertReportedAsync(failure: failure, call: this.WorkflowProjectInviteCollaboratorAsync);
        }
    }

    [Fact]
    public async Task RepoProjectsEnableReturnsWhetherItChangedAsync()
    {
        RepoProjectsEnableResult expected = new(Repository: REPOSITORY, Enabled: true, Changed: true);
        this._administration.EnableProjectsAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(expected);

        RepoProjectsEnableResult actual = await this.RepoProjectsEnableAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RepoProjectsEnableFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in ProjectAdminFailures())
        {
            this._administration.EnableProjectsAsync(
                    repository: REPOSITORY,
                    cancellationToken: Arg.Any<CancellationToken>()
                )
                .ThrowsAsync(failure);

            await AssertReportedAsync(failure: failure, call: this.RepoProjectsEnableAsync);
        }
    }

    [Fact]
    public Task RepoProjectsEnableOtherFailuresAreNotReportedToTheCallerAsync()
    {
        HttpRequestException failure = new("upstream detail");
        this._administration.EnableProjectsAsync(
                repository: REPOSITORY,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);

        return AssertNotReportedAsync(failure: failure, call: this.RepoProjectsEnableAsync);
    }

    private static bool TakesAState(ParameterInfo parameter)
    {
        return parameter.ParameterType == typeof(string)
            && StateParameterNames.Contains(value: parameter.Name, comparer: StringComparer.Ordinal);
    }

    private static async Task AssertReportedAsync<T>(Exception failure, Func<Task<T>> call)
    {
        McpException exception = await Assert.ThrowsAsync<McpException>(call);

        Assert.Equal(expected: failure.Message, actual: exception.Message);
        Assert.Same(expected: failure, actual: exception.InnerException);
    }

    private static async Task AssertNotReportedAsync<T>(Exception failure, Func<Task<T>> call)
    {
        Exception exception = await Assert.ThrowsAnyAsync<Exception>(call);

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> BoardItemFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "pr", rule: "exactly one of pr or issue must be given"),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
            new IssueNotFoundException(ItemUrl + " was not found, or the caller cannot see it"),
            new PullRequestNotFoundException(ItemUrl + " was not found, or the caller cannot see it"),
            new WorkflowBoardNotFoundException("no project titled Workflow is linked to " + REPOSITORY),
            new WorkflowBoardAmbiguousException("more than one project titled Workflow is linked to " + REPOSITORY),
            new WorkflowBoardInvalidException("could not read the projects of " + REPOSITORY),
            new WorkflowBoardPermissionException(
                "GitHub refused the caller's token permission to add " + ItemUrl + " to the Workflow board"
            ),
            new BoardWriteException("could not add " + ItemUrl + " to the Workflow board"),
        ];
    }

    private static IReadOnlyList<Exception> ProjectAdminFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "repository", rule: "it must be in the form owner/repo"),
            new RepositoryNotFoundException(
                "the repository " + REPOSITORY + " was not found, or the caller cannot see it"
            ),
            new WorkflowProjectNotFoundException("project 7 of the owner of " + REPOSITORY + " was not found"),
            new GitHubUserNotFoundException("no GitHub user has the login octocat, or the caller cannot see it"),
            new WorkflowBoardNotFoundException("no project titled Workflow is linked to " + REPOSITORY),
            new WorkflowBoardAmbiguousException("more than one project titled Workflow is linked to " + REPOSITORY),
            new WorkflowBoardInvalidException("could not read the projects of " + REPOSITORY),
            new WorkflowBoardPermissionException(
                "GitHub refused the caller's token permission to enable Projects on " + REPOSITORY
            ),
            new WorkflowProjectAdminFailedException("could not enable Projects on " + REPOSITORY),
        ];
    }

    private async Task AssertNothingWrittenAsync()
    {
        _ = await this
            ._writer.DidNotReceiveWithAnyArgs()
            .SetFieldAsync(
                repository: default!,
                pullRequest: default,
                issue: default,
                field: default!,
                value: default!,
                cancellationToken: this.CancellationToken()
            );
    }

    private void WorkflowFieldSetFailsWith(Exception failure)
    {
        this._writer.SetFieldAsync(
                repository: REPOSITORY,
                pullRequest: null,
                issue: 3,
                field: FIELD,
                value: new(Text: null, Number: null, Option: "High"),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(failure);
    }

    private Task<WorkflowItemAddResult> WorkflowItemAddAsync()
    {
        return WorkflowMcpTools.WorkflowItemAddAsync(
            repo: REPOSITORY,
            writer: this._writer,
            issue: 3,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<WorkflowFieldSetResult> WorkflowFieldSetAsync(string option)
    {
        return WorkflowMcpTools.WorkflowFieldSetAsync(
            repo: REPOSITORY,
            field: FIELD,
            writer: this._writer,
            issue: 3,
            option: option,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<WorkflowProjectCreateResult> WorkflowProjectCreateAsync()
    {
        return WorkflowMcpTools.WorkflowProjectCreateAsync(
            repo: REPOSITORY,
            administration: this._administration,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<WorkflowProjectLinkResult> WorkflowProjectLinkAsync()
    {
        return WorkflowMcpTools.WorkflowProjectLinkAsync(
            repo: REPOSITORY,
            project: 7,
            administration: this._administration,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<WorkflowProjectInviteResult> WorkflowProjectInviteCollaboratorAsync()
    {
        return WorkflowMcpTools.WorkflowProjectInviteCollaboratorAsync(
            repo: REPOSITORY,
            login: "octocat",
            administration: this._administration,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<RepoProjectsEnableResult> RepoProjectsEnableAsync()
    {
        return WorkflowMcpTools.RepoProjectsEnableAsync(
            repo: REPOSITORY,
            administration: this._administration,
            cancellationToken: this.CancellationToken()
        );
    }
}
