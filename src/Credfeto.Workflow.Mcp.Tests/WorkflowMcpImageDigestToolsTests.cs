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

public sealed class WorkflowMcpImageDigestToolsTests : TestBase
{
    private const string REFERENCE = "ghcr.io/owner/image:1.0";

    private const string PLATFORM = "linux/arm64";

    private const string DIGEST = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly IImageDigestService _service;

    public WorkflowMcpImageDigestToolsTests()
    {
        this._service = GetSubstitute<IImageDigestService>();
    }

    [Fact]
    public async Task ImageDigestReturnsWhatTheServiceReadAsync()
    {
        ImageDigestResult expected = new(
            Reference: REFERENCE,
            Digest: DIGEST,
            MediaType: "application/vnd.oci.image.index.v1+json",
            Platforms: [new(Platform: "linux/arm64/v8", Digest: DIGEST)]
        );
        this.DigestReturnsAsync().Returns(expected);

        ImageDigestResult actual = await this.ImageDigestAsync();

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task ImageDigestWithNoPlatformAsksForEveryPlatformAsync()
    {
        ImageDigestResult expected = new(
            Reference: REFERENCE,
            Digest: DIGEST,
            MediaType: "application/vnd.oci.image.manifest.v1+json",
            Platforms: []
        );
        this._service.DigestAsync(reference: REFERENCE, platform: null, cancellationToken: Arg.Any<CancellationToken>())
            .Returns(expected);

        ImageDigestResult actual = await WorkflowMcpTools.ImageDigestAsync(
            reference: REFERENCE,
            service: this._service,
            cancellationToken: this.CancellationToken()
        );

        Assert.Same(expected: expected, actual: actual);
    }

    [Fact]
    public async Task ImageDigestFailuresAreReportedToTheCallerAsync()
    {
        foreach (Exception failure in ImageDigestFailures())
        {
            this.DigestReturnsAsync().ThrowsAsync(failure);

            McpException exception = await Assert.ThrowsAsync<McpException>(this.ImageDigestAsync);

            Assert.Equal(expected: failure.Message, actual: exception.Message);
            Assert.Same(expected: failure, actual: exception.InnerException);
        }
    }

    [Fact]
    public async Task ImageDigestOtherFailuresAreNotReportedToTheCallerAsync()
    {
        GitHubInvalidResponseException failure = new("upstream detail");
        this.DigestReturnsAsync().ThrowsAsync(failure);

        GitHubInvalidResponseException exception = await Assert.ThrowsAsync<GitHubInvalidResponseException>(
            this.ImageDigestAsync
        );

        Assert.Same(expected: failure, actual: exception);
    }

    private static IReadOnlyList<Exception> ImageDigestFailures()
    {
        return
        [
            ParameterValidationException.For(
                parameterName: "reference",
                rule: "it is already pinned to a digest; only a tag reference can be looked up"
            ),
            new ImageNotFoundException("the image " + REFERENCE + " was not found"),
            new ImageDigestFailedException("could not read the digest of " + REFERENCE),
        ];
    }

    private ValueTask<ImageDigestResult> DigestReturnsAsync()
    {
        return this._service.DigestAsync(
            reference: REFERENCE,
            platform: PLATFORM,
            cancellationToken: Arg.Any<CancellationToken>()
        );
    }

    private Task<ImageDigestResult> ImageDigestAsync()
    {
        return WorkflowMcpTools.ImageDigestAsync(
            reference: REFERENCE,
            service: this._service,
            platform: PLATFORM,
            cancellationToken: this.CancellationToken()
        );
    }
}
