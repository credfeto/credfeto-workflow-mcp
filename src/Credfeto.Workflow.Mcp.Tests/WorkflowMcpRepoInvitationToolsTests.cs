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

public sealed class WorkflowMcpRepoInvitationToolsTests : TestBase
{
    private const string OWNER = "credfeto";
    private const string ID = "7";

    private readonly IRepoInvitationService _service;

    public WorkflowMcpRepoInvitationToolsTests()
    {
        this._service = GetSubstitute<IRepoInvitationService>();
    }

    [Fact]
    public async Task ListReturnsWhatTheServiceListedAsync()
    {
        RepoInvitationListResponse expected = new(Owner: OWNER, Invitations: []);
        this._service.ListAsync(owner: OWNER, cancellationToken: Arg.Any<CancellationToken>()).Returns(expected);

        RepoInvitationListResponse actual = await this.ListAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task AcceptReturnsWhatTheServiceDidAsync()
    {
        RepoInvitationAcceptResult expected = new(
            Outcome: RepoInvitationAcceptOutcome.Accepted,
            Message: "Accepted invitation 7 to credfeto/a",
            Repository: "credfeto/a",
            Rule: null
        );
        this._service.AcceptAsync(owner: OWNER, id: ID, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        RepoInvitationAcceptResult actual = await this.AcceptAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task ListFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in Failures())
        {
            this._service.ListAsync(owner: OWNER, cancellationToken: Arg.Any<CancellationToken>()).ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.ListAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task AcceptFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in Failures())
        {
            this._service.AcceptAsync(owner: OWNER, id: ID, cancellationToken: Arg.Any<CancellationToken>())
                .ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.AcceptAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task OtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this._service.ListAsync(owner: OWNER, cancellationToken: Arg.Any<CancellationToken>()).ThrowsAsync(failure);
        this._service.AcceptAsync(owner: OWNER, id: ID, cancellationToken: Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        Assert.Same(
            expected: failure,
            actual: await Assert.ThrowsAsync<GitHubInvalidResponseException>(this.ListAsync)
        );
        Assert.Same(
            expected: failure,
            actual: await Assert.ThrowsAsync<GitHubInvalidResponseException>(this.AcceptAsync)
        );
    }

    private static IReadOnlyList<Exception> Failures()
    {
        return
        [
            ParameterValidationException.For(
                parameterName: "owner",
                rule: "it may only contain letters, digits and '-'"
            ),
            new RepoInvitationFailedException("could not list the caller's repository invitations"),
        ];
    }

    private Task<RepoInvitationListResponse> ListAsync()
    {
        return WorkflowMcpTools.RepoInvitationListAsync(
            owner: OWNER,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<RepoInvitationAcceptResult> AcceptAsync()
    {
        return WorkflowMcpTools.RepoInvitationAcceptAsync(
            owner: OWNER,
            id: ID,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );
    }
}
