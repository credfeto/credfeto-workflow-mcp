using System;
using Credfeto.Workflow.GitHub.Configuration;
using FunFair.Test.Common;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Configuration;

public sealed class GitHubOptionsValidatorTests : TestBase
{
    private readonly GitHubOptionsValidator _validator = new();

    [Theory]
    [InlineData("https://api.github.com/")]
    [InlineData("http://localhost:8080/")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://[::1]/")]
    [InlineData("https://github.example/api/v3/")]
    [InlineData("https://api.github.com")]
    [InlineData("https://proxy.example/a%2Fb/")]
    [InlineData("https://proxy.example/a%5Cb/")]
    [InlineData("https://proxy.example/a/.../b/")]
    [InlineData("https://proxy.example/a/.github/b/")]
    public void ValidApiBaseUrlSucceeds(string apiBaseUrl)
    {
        ValidateOptionsResult result = this.Validate(new Uri(apiBaseUrl));

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData("api/")]
    [InlineData("ftp://api.github.com/")]
    [InlineData("https://github.example/api/v3")]
    [InlineData("https://api.github.com/?page=/")]
    [InlineData("https://api.github.com/#fragment/")]
    [InlineData(null)]
    public void InvalidApiBaseUrlFails(string? apiBaseUrl)
    {
        ValidateOptionsResult result = this.Validate(
            apiBaseUrl is null ? null : new Uri(uriString: apiBaseUrl, uriKind: UriKind.RelativeOrAbsolute)
        );

        Assert.True(
            condition: result.Failed,
            userMessage: "Validation should fail for " + (apiBaseUrl ?? "a missing ApiBaseUrl")
        );
    }

    [Theory]
    [InlineData("https://proxy.example/a%2f..%2fb/")]
    [InlineData("https://proxy.example/a%5C..%5Cb/")]
    [InlineData("https://proxy.example/%252e%252e/b/")]
    [InlineData("https://proxy.example/a/..;/b/")]
    [InlineData("https://proxy.example/a/..%3F/b/")]
    [InlineData("https://proxy.example/a/..%00/b/")]
    [InlineData("https://proxy.example/a/..%20/b/")]
    [InlineData("https://proxy.example/a/..%09/b/")]
    [InlineData("https://proxy.example/a/%20..%20/b/")]
    [InlineData("https://proxy.example/a/%c0%ae%c0%ae/b/")]
    public void TraversingApiBaseUrlFails(string apiBaseUrl)
    {
        ValidateOptionsResult result = this.Validate(new Uri(apiBaseUrl));

        Assert.Equal(
            expected: "GitHub:ApiBaseUrl path must not contain segments that decode or normalise to '.' or '..', or escapes that cannot be decoded.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData("http://github-proxy.internal/")]
    [InlineData("http://github-proxy.example/api/v3/")]
    [InlineData("http://10.0.0.1/")]
    public void PlainHttpNonLoopbackApiBaseUrlFails(string apiBaseUrl)
    {
        ValidateOptionsResult result = this.Validate(new Uri(apiBaseUrl));

        Assert.Equal(
            expected: "GitHub:ApiBaseUrl must use https unless the host is loopback (localhost, 127.0.0.0/8 or ::1), because every request carries the caller's token.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData("2026-03-10")]
    [InlineData("2022-11-28")]
    [InlineData("ghes-3.14 preview")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ValidApiVersionSucceeds(string? apiVersion)
    {
        ValidateOptionsResult result = this.ValidateApiVersion(apiVersion);

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData("2026-03-10\r\nX-Injected: 1")]
    [InlineData("2026-03-10\n")]
    [InlineData("2026-03-10\r")]
    [InlineData("2026\t03-10")]
    [InlineData("2026-03-10\0")]
    [InlineData("2026-03-10\u007f")]
    [InlineData("2026-03-10\u0085")]
    [InlineData("2026-03-10\x2028")]
    [InlineData("2026-03-10\xe9")]
    public void HeaderUnsafeApiVersionFails(string apiVersion)
    {
        ValidateOptionsResult result = this.ValidateApiVersion(apiVersion);

        Assert.Equal(
            expected: "GitHub:ApiVersion must only contain printable ASCII characters, with no control characters or line breaks.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/")]
    [InlineData("/api/v3/")]
    [InlineData("/a%20b/")]
    [InlineData("/a%2Fb/")]
    [InlineData("/.github/")]
    public void ValidUpstreamBasePathSucceeds(string? upstreamBasePath)
    {
        ValidateOptionsResult result = this.ValidateUpstreamBasePath(upstreamBasePath);

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("api/v3/")]
    [InlineData("/api/v3")]
    [InlineData("/a b/")]
    [InlineData("/a?x/")]
    [InlineData("/a#x/")]
    [InlineData("/a/../b/")]
    [InlineData("/a/./b/")]
    [InlineData("/a\\b/")]
    [InlineData("https://ghe.example/api/v3/")]
    public void MalformedUpstreamBasePathFails(string upstreamBasePath)
    {
        ValidateOptionsResult result = this.ValidateUpstreamBasePath(upstreamBasePath);

        Assert.Equal(
            expected: "GitHub:UpstreamBasePath must be a URL path that starts and ends in '/', is already percent-encoded, and has no query or fragment.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData("/a%2f..%2fb/")]
    [InlineData("/%252e%252e/")]
    [InlineData("/a/..;/b/")]
    [InlineData("/a/..%00/b/")]
    [InlineData("/a/%c0%ae%c0%ae/b/")]
    public void TraversingUpstreamBasePathFails(string upstreamBasePath)
    {
        ValidateOptionsResult result = this.ValidateUpstreamBasePath(upstreamBasePath);

        Assert.Equal(
            expected: "GitHub:UpstreamBasePath must not contain segments that decode or normalise to '.' or '..', or escapes that cannot be decoded.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("github_pat_abc123")]
    [InlineData("ghp_ABCdef0123456789")]
    public void ValidBoardTokenSucceeds(string? token)
    {
        ValidateOptionsResult result = this.ValidateBoardToken(token);

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("secret token")]
    [InlineData(" secret")]
    [InlineData("secret\r\nX-Injected: 1")]
    [InlineData("secret\n")]
    [InlineData("secret\t")]
    [InlineData("secret\0")]
    [InlineData("secret\u007f")]
    [InlineData("secret\xe9")]
    public void InvalidBoardTokenFailsWithoutRevealingIt(string token)
    {
        ValidateOptionsResult result = this.ValidateBoardToken(token);

        Assert.Equal(
            expected: "GitHub:Board:Token must not be blank, and must only contain printable ASCII characters, with no spaces, control characters or line breaks.",
            actual: result.FailureMessage
        );
        Assert.DoesNotContain(
            expectedSubstring: "secret",
            actualString: result.FailureMessage,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("credfeto")]
    [InlineData("credfeto,steward-warden")]
    [InlineData("a,b1,c-d")]
    public void ValidBoardWritersSucceed(string writers)
    {
        ValidateOptionsResult result = this.ValidateBoardWriters(writers);

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData(",")]
    [InlineData("credfeto, ")]
    [InlineData("credfeto,credfeto")]
    [InlineData("credfeto,CredFeto")]
    [InlineData("cred feto")]
    [InlineData("cred.feto")]
    [InlineData("credfeto/x")]
    [InlineData("credfeto\n")]
    public void InvalidBoardWritersFail(string writers)
    {
        ValidateOptionsResult result = this.ValidateBoardWriters(writers);

        Assert.Equal(
            expected: "GitHub:Board:Writers must only list GitHub logins, each listed once, with no blank entries.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("steward-warden")]
    [InlineData("steward-warden,octocat")]
    public void ValidClaimAllowedSucceed(string allowed)
    {
        ValidateOptionsResult result = this.ValidateClaimAllowed(allowed);

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData(",")]
    [InlineData("steward-warden, ")]
    [InlineData("steward-warden,Steward-Warden")]
    [InlineData("steward warden")]
    [InlineData("credfeto/x")]
    public void InvalidClaimAllowedFail(string allowed)
    {
        ValidateOptionsResult result = this.ValidateClaimAllowed(allowed);

        Assert.Equal(
            expected: "GitHub:Claim:Allowed must only list GitHub logins, each listed once, with no blank entries.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("prpixie")]
    [InlineData("prpixie,ci-bot")]
    public void ValidApprovalIgnoredLoginsSucceed(string ignored)
    {
        ValidateOptionsResult result = this.ValidateApproval(ignored: ignored, prCreatorLogin: null);

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData(",")]
    [InlineData("ci-bot, ")]
    [InlineData("ci-bot,CI-Bot")]
    [InlineData("ci bot")]
    [InlineData("credfeto/x")]
    public void InvalidApprovalIgnoredLoginsFail(string ignored)
    {
        ValidateOptionsResult result = this.ValidateApproval(ignored: ignored, prCreatorLogin: null);

        Assert.Equal(
            expected: "GitHub:Approval:IgnoredLogins must only list GitHub logins, each listed once, with no blank entries.",
            actual: result.FailureMessage
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("prpixie")]
    [InlineData(" other-creator ")]
    public void ValidPrCreatorLoginSucceeds(string? prCreatorLogin)
    {
        ValidateOptionsResult result = this.ValidateApproval(ignored: "", prCreatorLogin: prCreatorLogin);

        Assert.True(condition: result.Succeeded, userMessage: result.FailureMessage);
    }

    [Theory]
    [InlineData("bad login")]
    [InlineData("credfeto/x")]
    [InlineData("dotted.login")]
    public void InvalidPrCreatorLoginFails(string prCreatorLogin)
    {
        ValidateOptionsResult result = this.ValidateApproval(ignored: "", prCreatorLogin: prCreatorLogin);

        Assert.Equal(
            expected: "PR_CREATOR_LOGIN must be a GitHub login when it is set.",
            actual: result.FailureMessage
        );
    }

    [Fact]
    public void InvalidApiBaseUrlIsReportedBeforeUpstreamBasePath()
    {
        ValidateOptionsResult result = this._validator.Validate(
            name: null,
            options: new GitHubOptions { ApiBaseUrl = null, UpstreamBasePath = "api/v3" }
        );

        Assert.Equal(expected: "GitHub:ApiBaseUrl must be configured.", actual: result.FailureMessage);
    }

    private ValidateOptionsResult ValidateUpstreamBasePath(string? upstreamBasePath)
    {
        return this._validator.Validate(
            name: null,
            options: new GitHubOptions
            {
                ApiBaseUrl = new Uri("https://proxy.example/ghe/"),
                UpstreamBasePath = upstreamBasePath,
            }
        );
    }

    private ValidateOptionsResult ValidateBoardToken(string? token)
    {
        return this._validator.Validate(
            name: null,
            options: new GitHubOptions
            {
                ApiBaseUrl = new Uri("https://api.github.com/"),
                Board = new GitHubBoardOptions { Token = token },
            }
        );
    }

    // An empty string is no writers; otherwise the logins are separated by commas, so blank entries can be listed
    private ValidateOptionsResult ValidateBoardWriters(string writers)
    {
        return this._validator.Validate(
            name: null,
            options: new GitHubOptions
            {
                ApiBaseUrl = new Uri("https://api.github.com/"),
                Board = new GitHubBoardOptions { Writers = writers.Length == 0 ? [] : writers.Split(',') },
            }
        );
    }

    // An empty string is nobody; otherwise the logins are separated by commas, so blank entries can be listed
    private ValidateOptionsResult ValidateClaimAllowed(string allowed)
    {
        return this._validator.Validate(
            name: null,
            options: new GitHubOptions
            {
                ApiBaseUrl = new Uri("https://api.github.com/"),
                Claim = new GitHubClaimOptions { Allowed = allowed.Length == 0 ? [] : allowed.Split(',') },
            }
        );
    }

    // An empty string is nobody; otherwise the logins are separated by commas, so blank entries can be listed
    private ValidateOptionsResult ValidateApproval(string ignored, string? prCreatorLogin)
    {
        return this._validator.Validate(
            name: null,
            options: new GitHubOptions
            {
                ApiBaseUrl = new Uri("https://api.github.com/"),
                Approval = new GitHubApprovalOptions
                {
                    IgnoredLogins = ignored.Length == 0 ? [] : ignored.Split(','),
                    PrCreatorLogin = prCreatorLogin,
                },
            }
        );
    }

    private ValidateOptionsResult ValidateApiVersion(string? apiVersion)
    {
        return this._validator.Validate(
            name: null,
            options: new GitHubOptions { ApiBaseUrl = new Uri("https://api.github.com/"), ApiVersion = apiVersion }
        );
    }

    private ValidateOptionsResult Validate(Uri? apiBaseUrl)
    {
        return this._validator.Validate(name: null, options: new GitHubOptions { ApiBaseUrl = apiBaseUrl });
    }
}
