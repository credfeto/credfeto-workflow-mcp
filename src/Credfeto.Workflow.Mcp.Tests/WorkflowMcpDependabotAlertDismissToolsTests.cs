using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using FunFair.Test.Common;
using ModelContextProtocol;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class WorkflowMcpDependabotAlertDismissToolsTests : TestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string REASON = "tolerable_risk";
    private const string COMMENT = "Only reachable from test code";
    private const string PACKAGE = "Newtonsoft.Json";

    private static readonly int[] Alerts = [3, 7];

    private readonly IDependabotAlertDismissService _service;

    public WorkflowMcpDependabotAlertDismissToolsTests()
    {
        this._service = GetSubstitute<IDependabotAlertDismissService>();
    }

    [Fact]
    public async Task RepoDependabotAlertDismissReturnsWhatTheServiceAnsweredAsync()
    {
        DependabotAlertDismissResult expected = new(
            Repository: REPOSITORY,
            Alerts:
            [
                new DependabotAlertDismissEntry(
                    Number: 3,
                    Outcome: DependabotAlertDismissOutcome.Dismissed,
                    Message: null
                ),
                new DependabotAlertDismissEntry(
                    Number: 7,
                    Outcome: DependabotAlertDismissOutcome.AlreadyFixed,
                    Message: "the alert is fixed, so it was not dismissed"
                ),
            ]
        );
        this.DismissReturnsAsync(PACKAGE).Returns(expected);

        DependabotAlertDismissResult actual = await this.RepoDependabotAlertDismissAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RepoDependabotAlertDismissPackageDefaultsToEveryPackageAsync()
    {
        DependabotAlertDismissResult expected = new(Repository: REPOSITORY, Alerts: []);
        this.DismissReturnsAsync(null).Returns(expected);

        DependabotAlertDismissResult actual = await WorkflowMcpTools.RepoDependabotAlertDismissAsync(
            repo: REPOSITORY,
            alerts: Alerts,
            reason: REASON,
            comment: COMMENT,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task RepoDependabotAlertDismissFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in RepoDependabotAlertDismissFailures())
        {
            this.DismissReturnsAsync(PACKAGE).ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.RepoDependabotAlertDismissAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task RepoDependabotAlertDismissOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.DismissReturnsAsync(PACKAGE).ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.RepoDependabotAlertDismissAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> RepoDependabotAlertDismissFailures()
    {
        return
        [
            ParameterValidationException.For(parameterName: "alerts", rule: "it must name from 1 to 50 alerts"),
            new DependabotAlertDismissRefusedException("comment refused: token"),
            new DependabotAlertDismissFailedException("could not dismiss the Dependabot alert 3 of " + REPOSITORY),
            new RepositoryNotFoundException("the repository " + REPOSITORY + " was not found"),
            new RepositoryVisibilityLookupFailedException("could not check the visibility of " + REPOSITORY),
            new LeakCheckFailedException("the leak check could not be completed"),
        ];
    }

    private ValueTask<DependabotAlertDismissResult> DismissReturnsAsync(string? package)
    {
        return this._service.DismissAsync(
            repository: REPOSITORY,
            alerts: Alerts,
            reason: REASON,
            comment: COMMENT,
            package: package,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<DependabotAlertDismissResult> RepoDependabotAlertDismissAsync()
    {
        return WorkflowMcpTools.RepoDependabotAlertDismissAsync(
            repo: REPOSITORY,
            alerts: Alerts,
            reason: REASON,
            comment: COMMENT,
            service: this._service,
            package: PACKAGE,
            cancellationToken: this.CancellationToken()
        );
    }
}
