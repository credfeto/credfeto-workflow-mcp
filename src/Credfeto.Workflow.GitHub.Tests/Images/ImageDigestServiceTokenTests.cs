using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Images;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Images;

public sealed class ImageDigestServiceTokenTests : GitHubClientTestBase
{
    private const string FAILED = "could not read the digest of " + RegistryResponses.REFERENCE;

    private const string TOKEN = "eyJhbGciOiJSUzI1NiJ9.payload.signature";

    private const string CHALLENGE =
        "Bearer realm=\"https://auth.example.com/token\",service=\"registry.example.com\",scope=\"repository:owner/image:pull\"";

    private const string TOKEN_URI =
        "https://auth.example.com/token?service=registry.example.com&scope=repository%3Aowner%2Fimage%3Apull";

    // The anonymous read is challenged, the token service answers, then the read is retried with the token
    private static RecordingHttpMessageHandler Challenged(
        Func<HttpResponseMessage> token,
        Func<HttpResponseMessage>? manifest = null,
        string challenge = CHALLENGE
    )
    {
        return new(index =>
            index switch
            {
                0 => RegistryResponses.Unauthorized(challenge),
                1 => token(),
                2 => manifest is null ? RegistryResponses.Manifest(RegistryResponses.SINGLE_MANIFEST) : manifest(),
                _ => RegistryResponses.Unexpected(index),
            }
        );
    }

    private static HttpResponseMessage TokenJson(string json)
    {
        return Responses.Json(json);
    }

    private async Task<ImageDigestResult> DigestAsync(RecordingHttpMessageHandler upstream)
    {
        ImageDigestService service = new(
            MockHttpClientFactoryCreateClient(
                upstream: upstream,
                baseAddress: null,
                httpClientName: GitHubSetup.RegistryHttpClientName
            )
        );

        return await service.DigestAsync(
            reference: RegistryResponses.REFERENCE,
            platform: null,
            cancellationToken: this.CancellationToken()
        );
    }

    private async Task<Exception> DigestFailsAsync(RecordingHttpMessageHandler upstream)
    {
        ImageDigestFailedException exception = await Assert.ThrowsAsync<ImageDigestFailedException>(() =>
            this.DigestAsync(upstream)
        );

        Assert.Equal(expected: FAILED, actual: exception.Message);

        return Assert.IsAssignableFrom<Exception>(exception.InnerException);
    }

    private async Task AssertUnreadableAsync(RecordingHttpMessageHandler upstream, string reason)
    {
        Exception inner = await this.DigestFailsAsync(upstream);

        Assert.Equal(expected: reason, actual: Assert.IsType<GitHubInvalidResponseException>(inner).Message);
    }

    [Fact]
    public async Task AChallengeIsAnsweredWithAnAnonymousPullTokenAsync()
    {
        using RecordingHttpMessageHandler upstream = Challenged(() => TokenJson("{\"token\":\"" + TOKEN + "\"}"));

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: RegistryResponses.DigestOf(RegistryResponses.SINGLE_MANIFEST), actual: result.Digest);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);

        RecordedRequest anonymous = upstream.Requests[0];
        Assert.Equal(expected: new Uri(RegistryResponses.MANIFEST_URI), actual: anonymous.RequestUri);
        Assert.Null(anonymous.Authorization);

        RecordedRequest token = upstream.Requests[1];
        Assert.Equal(expected: HttpMethod.Get, actual: token.Method);
        Assert.Equal(expected: TOKEN_URI, actual: token.RequestUri?.AbsoluteUri);
        Assert.Null(token.Authorization);

        RecordedRequest authorised = upstream.Requests[2];
        Assert.Equal(expected: HttpMethod.Get, actual: authorised.Method);
        Assert.Equal(expected: new Uri(RegistryResponses.MANIFEST_URI), actual: authorised.RequestUri);
        Assert.Equal(expected: "Bearer " + TOKEN, actual: authorised.Authorization);
    }

    [Theory]
    [InlineData("{\"access_token\":\"" + TOKEN + "\"}")]
    [InlineData("{\"token\":\"\",\"access_token\":\"" + TOKEN + "\"}")]
    [InlineData("{\"token\":\"" + TOKEN + "\",\"access_token\":\"other\"}")]
    public async Task TheTokenIsPreferredToTheAccessTokenAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = Challenged(() => TokenJson(json));

        _ = await this.DigestAsync(upstream);

        Assert.Equal(expected: "Bearer " + TOKEN, actual: upstream.Requests[2].Authorization);
    }

    [Fact]
    public async Task AChallengeWithNoServiceAsksForTheScopeAloneAsync()
    {
        using RecordingHttpMessageHandler upstream = Challenged(
            token: () => TokenJson("{\"token\":\"" + TOKEN + "\"}"),
            challenge: "Bearer realm=\"https://auth.example.com/token\""
        );

        _ = await this.DigestAsync(upstream);

        Assert.Equal(
            expected: "https://auth.example.com/token?scope=repository%3Aowner%2Fimage%3Apull",
            actual: upstream.Requests[1].RequestUri?.AbsoluteUri
        );
    }

    [Fact]
    public async Task ATokenOfTheLongestLengthIsAcceptedAsync()
    {
        string token = new(c: 'a', count: 16 * 1024);

        using RecordingHttpMessageHandler upstream = Challenged(() => TokenJson("{\"token\":\"" + token + "\"}"));

        _ = await this.DigestAsync(upstream);

        Assert.Equal(expected: "Bearer " + token, actual: upstream.Requests[2].Authorization);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"token\":\"\"}")]
    [InlineData("{\"token\":\"has space\"}")]
    [InlineData("{\"token\":\"line\\r\\nInjected: header\"}")]
    [InlineData("{\"token\":\"=leading\"}")]
    public async Task AnUnusableTokenIsRefusedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = Challenged(() => TokenJson(json));

        await this.AssertUnreadableAsync(
            upstream: upstream,
            reason: "the registry's token service sent no usable pull token"
        );
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ATokenLongerThanTheLimitIsRefusedAsync()
    {
        string token = new(c: 'a', count: 16 * 1024 + 1);

        using RecordingHttpMessageHandler upstream = Challenged(() => TokenJson("{\"token\":\"" + token + "\"}"));

        await this.AssertUnreadableAsync(
            upstream: upstream,
            reason: "the registry's token service sent no usable pull token"
        );
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ARefusedTokenFailsTheReadAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Challenged(() => Responses.Status(statusCode));

        Exception inner = await this.DigestFailsAsync(upstream);

        HttpRequestException failure = Assert.IsType<HttpRequestException>(inner);
        Assert.Equal(expected: "the registry's token service refused a pull token", actual: failure.Message);
        Assert.Equal(expected: statusCode, actual: failure.StatusCode);
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task ATokenAnswerLargerThanTheLimitIsRefusedAsync()
    {
        string json =
            "{\"token\":\"" + TOKEN + "\"}" + new string(c: ' ', count: GitHubSetup.MAX_REGISTRY_RESPONSE_SIZE);

        using RecordingHttpMessageHandler upstream = Challenged(() => TokenJson(json));

        Exception inner = await this.DigestFailsAsync(upstream);

        Assert.Equal(
            expected: "the registry's answer is larger than a manifest can be",
            actual: Assert.IsType<HttpRequestException>(inner).Message
        );
    }

    [Fact]
    public async Task AnImageThatIsStillRefusedWithATokenIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Challenged(
            token: () => TokenJson("{\"token\":\"" + TOKEN + "\"}"),
            manifest: () => RegistryResponses.Unauthorized(CHALLENGE)
        );

        ImageNotFoundException exception = await Assert.ThrowsAsync<ImageNotFoundException>(() =>
            this.DigestAsync(upstream)
        );

        Assert.Equal(
            expected: "the image " + RegistryResponses.REFERENCE + " was not found or is not public",
            actual: exception.Message
        );
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AMissingTagReadWithATokenIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Challenged(
            token: () => TokenJson("{\"token\":\"" + TOKEN + "\"}"),
            manifest: () => Responses.Status(HttpStatusCode.NotFound)
        );

        ImageNotFoundException exception = await Assert.ThrowsAsync<ImageNotFoundException>(() =>
            this.DigestAsync(upstream)
        );

        Assert.Equal(
            expected: "the image " + RegistryResponses.REFERENCE + " was not found",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("Basic realm=\"registry\"")]
    [InlineData("")]
    public async Task AChallengeOfferingNoBearerTokenFailsAsync(string challenge)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? RegistryResponses.Unauthorized(challenge) : RegistryResponses.Unexpected(index)
        );

        await this.AssertUnreadableAsync(upstream: upstream, reason: "the registry offers no anonymous pull token");
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("Bearer realm=\"http://auth.example.com/token\"")]
    [InlineData("Bearer realm=\"https://169.254.169.254/latest/meta-data\"")]
    [InlineData("Bearer realm=\"https://localhost/token\"")]
    public async Task ATokenServiceThatIsNotAPublicHttpsAddressIsNeverAskedAsync(string challenge)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? RegistryResponses.Unauthorized(challenge) : RegistryResponses.Unexpected(index)
        );

        await this.AssertUnreadableAsync(
            upstream: upstream,
            reason: "the registry's token service is not a public HTTPS address"
        );
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task TheBearerSchemeIsMatchedWhateverItsCaseAsync()
    {
        using RecordingHttpMessageHandler upstream = Challenged(
            token: () => TokenJson("{\"token\":\"" + TOKEN + "\"}"),
            challenge: "bearer realm=\"https://auth.example.com/token\""
        );

        _ = await this.DigestAsync(upstream);

        Assert.Equal(
            expected: "https://auth.example.com/token?scope=repository%3Aowner%2Fimage%3Apull",
            actual: upstream.Requests[1].RequestUri?.AbsoluteUri
        );
    }
}
