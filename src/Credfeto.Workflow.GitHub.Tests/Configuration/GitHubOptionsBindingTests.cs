using System;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Configuration;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Configuration;

public sealed class GitHubOptionsBindingTests : TestBase
{
    [Fact]
    public async Task ApiBaseUrlIsBoundFromGitHubSectionAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: new Uri(GitHubServices.ApiBaseUrl), actual: options.ApiBaseUrl);
    }

    [Fact]
    public async Task ApiVersionDefaultsWhenNotConfiguredAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: "2026-03-10", actual: options.ApiVersion);
    }

    [Theory]
    [InlineData("2022-11-28")]
    [InlineData("")]
    public static async Task ApiVersionIsBoundFromGitHubSectionAsync(string apiVersion)
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(apiVersion: apiVersion);

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: apiVersion, actual: options.ApiVersion);
    }

    [Fact]
    public async Task InvalidApiVersionFailsValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(apiVersion: "2026-03-10\r\nX-Injected: 1");

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public async Task InvalidApiBaseUrlFailsValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(apiBaseUrl: "https://github.example/api/v3");

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public async Task UpstreamBasePathIsUnsetWhenNotConfiguredAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Null(options.UpstreamBasePath);
    }

    [Fact]
    public async Task UpstreamBasePathIsBoundFromGitHubSectionAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(upstreamBasePath: "/api/v3/");

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: "/api/v3/", actual: options.UpstreamBasePath);
    }

    [Fact]
    public async Task BoardTokenIsUnsetWhenNotConfiguredAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Null(options.Board.Token);
        Assert.False(condition: options.Board.IsConfigured, userMessage: "No board token should be configured");
    }

    [Fact]
    public async Task BoardTokenIsBoundFromGitHubBoardSectionAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(boardToken: "github_pat_board");

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: "github_pat_board", actual: options.Board.Token);
        Assert.True(condition: options.Board.IsConfigured, userMessage: "The board token should be configured");
    }

    [Fact]
    public async Task InvalidBoardTokenFailsValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(boardToken: "s3cr3t value");

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        OptionsValidationException exception = Assert.Throws<OptionsValidationException>(() => options.Value);
        Assert.DoesNotContain(
            expectedSubstring: "s3cr3t",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task BoardWritersAreEmptyWhenNotConfiguredAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Empty(options.Board.Writers);
    }

    [Fact]
    public async Task BoardWritersAreBoundFromGitHubBoardSectionAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(
            boardWriters: ["credfeto", "steward-warden"]
        );

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: ["credfeto", "steward-warden"], actual: options.Board.Writers);
    }

    [Fact]
    public async Task InvalidBoardWritersFailValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(boardWriters: ["credfeto", "credfeto"]);

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public async Task ClaimAllowedIsEmptyWhenNotConfiguredAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Empty(options.Claim.Allowed);
    }

    [Fact]
    public async Task ClaimAllowedIsBoundFromGitHubClaimSectionAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(claimAllowed: ["steward-warden", "octocat"]);

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(
            expected: ["steward-warden", "octocat"],
            actual: options.Claim.Allowed,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task InvalidClaimAllowedFailsValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(claimAllowed: ["octocat", "OctoCat"]);

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public async Task ApprovalIgnoredLoginsAreEmptyWhenNotConfiguredAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Empty(options.Approval.IgnoredLogins);
    }

    [Fact]
    public async Task ApprovalIgnoredLoginsAreBoundFromGitHubApprovalSectionAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(
            approvalIgnoredLogins: ["ci-bot", "release-bot"]
        );

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(
            expected: ["ci-bot", "release-bot"],
            actual: options.Approval.IgnoredLogins,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task InvalidApprovalIgnoredLoginsFailValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(approvalIgnoredLogins: ["ci-bot", "CI-Bot"]);

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public async Task PrCreatorLoginDefaultsWhenNotConfiguredAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build();

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Null(options.Approval.PrCreatorLogin);
        Assert.Equal(expected: "prpixie", actual: options.Approval.EffectivePrCreatorLogin);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public static async Task BlankPrCreatorLoginFallsBackToDefaultAsync(string prCreatorLogin)
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(prCreatorLogin: prCreatorLogin);

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: "prpixie", actual: options.Approval.EffectivePrCreatorLogin);
    }

    [Fact]
    public async Task PrCreatorLoginIsBoundFromTopLevelKeyAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(prCreatorLogin: " pr-opener ");

        GitHubOptions options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;

        Assert.Equal(expected: " pr-opener ", actual: options.Approval.PrCreatorLogin);
        Assert.Equal(expected: "pr-opener", actual: options.Approval.EffectivePrCreatorLogin);
    }

    [Fact]
    public async Task InvalidPrCreatorLoginFailsValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(prCreatorLogin: "bad login");

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }

    [Fact]
    public async Task InvalidUpstreamBasePathFailsValidationAsync()
    {
        await using ServiceProvider serviceProvider = GitHubServices.Build(upstreamBasePath: "api/v3");

        IOptions<GitHubOptions> options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>();

        Assert.Throws<OptionsValidationException>(() => options.Value);
    }
}
