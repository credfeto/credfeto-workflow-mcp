using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Images;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Images;

public sealed class ImageDigestServiceTests : GitHubClientTestBase
{
    private const string FAILED = "could not read the digest of " + RegistryResponses.REFERENCE;

    // In the order the service sends them, most preferred first
    private const string ACCEPT =
        ImageDigestService.OCI_INDEX_MEDIA_TYPE
        + ", "
        + ImageDigestService.DOCKER_MANIFEST_LIST_MEDIA_TYPE
        + ", "
        + ImageDigestService.OCI_MANIFEST_MEDIA_TYPE
        + ", "
        + ImageDigestService.DOCKER_MANIFEST_MEDIA_TYPE;

    private static RecordingHttpMessageHandler Answering(Func<HttpResponseMessage> respond)
    {
        return new(index => index == 0 ? respond() : RegistryResponses.Unexpected(index));
    }

    private static ImageDigestService CreateService(RecordingHttpMessageHandler upstream)
    {
        return new(
            MockHttpClientFactoryCreateClient(
                upstream: upstream,
                baseAddress: null,
                httpClientName: GitHubSetup.RegistryHttpClientName
            )
        );
    }

    private async Task<ImageDigestResult> DigestAsync(
        RecordingHttpMessageHandler upstream,
        string reference = RegistryResponses.REFERENCE,
        string? platform = null
    )
    {
        return await CreateService(upstream)
            .DigestAsync(reference: reference, platform: platform, cancellationToken: this.CancellationToken());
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

    private async Task AssertRequestFailedAsync(RecordingHttpMessageHandler upstream, string reason)
    {
        Exception inner = await this.DigestFailsAsync(upstream);

        Assert.Equal(expected: reason, actual: Assert.IsType<HttpRequestException>(inner).Message);
    }

    [Fact]
    public async Task ReadsTheDigestOfASingleManifestAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(RegistryResponses.SINGLE_MANIFEST)
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: RegistryResponses.REFERENCE, actual: result.Reference);
        Assert.Equal(expected: RegistryResponses.DigestOf(RegistryResponses.SINGLE_MANIFEST), actual: result.Digest);
        Assert.Equal(expected: ImageDigestService.OCI_MANIFEST_MEDIA_TYPE, actual: result.MediaType);
        Assert.Empty(result.Platforms);

        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Get, actual: request.Method);
        Assert.Equal(expected: new Uri(RegistryResponses.MANIFEST_URI), actual: request.RequestUri);
        Assert.Equal(expected: ACCEPT, actual: request.Accept);
        Assert.Null(request.Authorization);
    }

    [Fact]
    public async Task ReadsADockerManifestAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(
                body: "{\"schemaVersion\":2,\"config\":{}}",
                contentType: ImageDigestService.DOCKER_MANIFEST_MEDIA_TYPE
            )
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: ImageDigestService.DOCKER_MANIFEST_MEDIA_TYPE, actual: result.MediaType);
    }

    [Fact]
    public async Task ASingleManifestIsNotCheckedAgainstThePlatformAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(RegistryResponses.SINGLE_MANIFEST)
        );

        ImageDigestResult result = await this.DigestAsync(upstream: upstream, platform: "linux/s390x");

        Assert.Equal(expected: RegistryResponses.DigestOf(RegistryResponses.SINGLE_MANIFEST), actual: result.Digest);
        Assert.Empty(result.Platforms);
    }

    [Fact]
    public async Task ReadsDockerHubShorthandFromTheHubRegistryAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(RegistryResponses.SINGLE_MANIFEST)
        );

        ImageDigestResult result = await this.DigestAsync(upstream: upstream, reference: "postgres:16");

        Assert.Equal(expected: "registry-1.docker.io/library/postgres:16", actual: result.Reference);
        Assert.Equal(
            expected: new Uri("https://registry-1.docker.io/v2/library/postgres/manifests/16"),
            actual: Assert.Single(upstream.Requests).RequestUri
        );
    }

    [Fact]
    public async Task ListsEveryRunnablePlatformOfAnIndexAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(
                body: RegistryResponses.INDEX,
                contentType: ImageDigestService.OCI_INDEX_MEDIA_TYPE
            )
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: RegistryResponses.DigestOf(RegistryResponses.INDEX), actual: result.Digest);
        Assert.Equal(expected: ImageDigestService.OCI_INDEX_MEDIA_TYPE, actual: result.MediaType);
        ImagePlatformDigest[] expected =
        [
            new(Platform: "linux/amd64", Digest: RegistryResponses.AMD64_DIGEST),
            new(Platform: "linux/arm64/v8", Digest: RegistryResponses.ARM64_DIGEST),
        ];
        Assert.Equal(expected: expected, actual: result.Platforms);
    }

    [Fact]
    public async Task ReadsADockerManifestListAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(
                body: "{\"schemaVersion\":2,\"manifests\":[{\"digest\":\""
                    + RegistryResponses.AMD64_DIGEST
                    + "\",\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}}]}",
                contentType: ImageDigestService.DOCKER_MANIFEST_LIST_MEDIA_TYPE
            )
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: ImageDigestService.DOCKER_MANIFEST_LIST_MEDIA_TYPE, actual: result.MediaType);
        Assert.Equal(
            expected: new(Platform: "linux/amd64", Digest: RegistryResponses.AMD64_DIGEST),
            actual: Assert.Single(result.Platforms)
        );
    }

    [Theory]
    [InlineData("linux/amd64", "linux/amd64", RegistryResponses.AMD64_DIGEST)]
    [InlineData("linux/arm64", "linux/arm64/v8", RegistryResponses.ARM64_DIGEST)]
    [InlineData("LINUX/ARM64/V8", "linux/arm64/v8", RegistryResponses.ARM64_DIGEST)]
    public async Task ListsOnlyTheRequestedPlatformAsync(string platform, string listed, string digest)
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(
                body: RegistryResponses.INDEX,
                contentType: ImageDigestService.OCI_INDEX_MEDIA_TYPE
            )
        );

        ImageDigestResult result = await this.DigestAsync(upstream: upstream, platform: platform);

        Assert.Equal(expected: RegistryResponses.DigestOf(RegistryResponses.INDEX), actual: result.Digest);
        Assert.Equal(expected: new(Platform: listed, Digest: digest), actual: Assert.Single(result.Platforms));
    }

    [Theory]
    [InlineData("linux/s390x")]
    [InlineData("linux/arm64/v7")]
    [InlineData("unknown/unknown")]
    public async Task APlatformTheIndexDoesNotListIsNotFoundAsync(string platform)
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(
                body: RegistryResponses.INDEX,
                contentType: ImageDigestService.OCI_INDEX_MEDIA_TYPE
            )
        );

        ImageNotFoundException exception = await Assert.ThrowsAsync<ImageNotFoundException>(() =>
            this.DigestAsync(upstream: upstream, platform: platform)
        );

        Assert.Equal(
            expected: "the image "
                + RegistryResponses.REFERENCE
                + " has no manifest for the platform "
                + platform.ToLowerInvariant(),
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AnIndexEntryWithNoPlatformIsSkippedAsync()
    {
        string index = RegistryResponses.IndexWith(
            "{\"digest\":\""
                + RegistryResponses.ATTESTATION_DIGEST
                + "\"},{\"digest\":\""
                + RegistryResponses.AMD64_DIGEST
                + "\",\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}}"
        );

        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(body: index, contentType: ImageDigestService.OCI_INDEX_MEDIA_TYPE)
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(
            expected: new(Platform: "linux/amd64", Digest: RegistryResponses.AMD64_DIGEST),
            actual: Assert.Single(result.Platforms)
        );
    }

    [Fact]
    public async Task TheMediaTypeIsReadFromTheBodyWhenTheContentTypeIsGenericAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(body: RegistryResponses.INDEX, contentType: "application/json")
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: ImageDigestService.OCI_INDEX_MEDIA_TYPE, actual: result.MediaType);
        Assert.Equal(expected: 2, actual: result.Platforms.Count);
    }

    [Fact]
    public async Task AMatchingDigestHeaderIsAcceptedAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(
                body: RegistryResponses.SINGLE_MANIFEST,
                digestHeader: RegistryResponses.DigestOf(RegistryResponses.SINGLE_MANIFEST)
            )
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: RegistryResponses.DigestOf(RegistryResponses.SINGLE_MANIFEST), actual: result.Digest);
    }

    [Fact]
    public async Task ADigestHeaderThatDoesNotMatchTheBodyIsRefusedAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(
                body: RegistryResponses.SINGLE_MANIFEST,
                digestHeader: RegistryResponses.AMD64_DIGEST
            )
        );

        await this.AssertUnreadableAsync(
            upstream: upstream,
            reason: "the registry's digest does not match the manifest it sent"
        );
    }

    [Fact]
    public async Task AMissingTagIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() => Responses.Status(HttpStatusCode.NotFound));

        ImageNotFoundException exception = await Assert.ThrowsAsync<ImageNotFoundException>(() =>
            this.DigestAsync(upstream)
        );

        Assert.Equal(
            expected: "the image " + RegistryResponses.REFERENCE + " was not found",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AnyOtherAnswerFailsAsync(HttpStatusCode statusCode)
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            statusCode == HttpStatusCode.Found
                ? Responses.Redirect(statusCode: statusCode, location: "https://evil.example.com/manifest")
                : Responses.Status(statusCode)
        );

        Exception inner = await this.DigestFailsAsync(upstream);

        HttpRequestException failure = Assert.IsType<HttpRequestException>(inner);
        Assert.Equal(expected: "the registry did not send the manifest", actual: failure.Message);
        Assert.Equal(expected: statusCode, actual: failure.StatusCode);
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData(
        "{\"schemaVersion\":1,\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\"}",
        "the registry sent a manifest of an unsupported schema"
    )]
    [InlineData(
        "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\"}",
        "the registry sent a manifest of an unsupported schema"
    )]
    [InlineData("null", "the registry sent an empty manifest")]
    public async Task AnUnsupportedManifestIsRefusedAsync(string body, string reason)
    {
        using RecordingHttpMessageHandler upstream = Answering(() => RegistryResponses.Manifest(body));

        await this.AssertUnreadableAsync(upstream: upstream, reason: reason);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/vnd.docker.distribution.manifest.v1+prettyjws")]
    public async Task AManifestOfAnUnknownTypeIsRefusedAsync(string contentType)
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(body: "{\"schemaVersion\":2}", contentType: contentType)
        );

        await this.AssertUnreadableAsync(
            upstream: upstream,
            reason: "the registry sent a manifest of an unsupported type"
        );
    }

    [Fact]
    public async Task AManifestThatIsNotJsonFailsAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() => RegistryResponses.Manifest("<html>"));

        Exception inner = await this.DigestFailsAsync(upstream);

        Assert.IsAssignableFrom<System.Text.Json.JsonException>(inner);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":2}", "the registry sent an index with no manifests")]
    [InlineData("{\"schemaVersion\":2,\"manifests\":[null]}", "the registry sent an index with an empty entry")]
    [InlineData(
        "{\"schemaVersion\":2,\"manifests\":[{\"digest\":\"sha256:abc\",\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}}]}",
        "the registry sent an index entry with an unreadable digest"
    )]
    [InlineData(
        "{\"schemaVersion\":2,\"manifests\":[{\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}}]}",
        "the registry sent an index entry with an unreadable digest"
    )]
    [InlineData(
        "{\"schemaVersion\":2,\"manifests\":[{\"digest\":\"sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\",\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}}]}",
        "the registry sent an index entry with an unreadable digest"
    )]
    [InlineData(
        "{\"schemaVersion\":2,\"manifests\":[{\"digest\":\"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"platform\":{\"os\":\"Linux\",\"architecture\":\"amd64\"}}]}",
        "the registry sent an index entry with an unreadable platform"
    )]
    [InlineData(
        "{\"schemaVersion\":2,\"manifests\":[{\"digest\":\"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"platform\":{\"os\":\"linux\"}}]}",
        "the registry sent an index entry with an unreadable platform"
    )]
    [InlineData(
        "{\"schemaVersion\":2,\"manifests\":[{\"digest\":\"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"platform\":{\"architecture\":\"amd64\"}}]}",
        "the registry sent an index entry with an unreadable platform"
    )]
    [InlineData(
        "{\"schemaVersion\":2,\"manifests\":[{\"digest\":\"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"platform\":{\"os\":\"linux\",\"architecture\":\"arm64\",\"variant\":\"v 8\"}}]}",
        "the registry sent an index entry with an unreadable platform"
    )]
    public async Task AnUnreadableIndexIsRefusedAsync(string body, string reason)
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(body: body, contentType: ImageDigestService.OCI_INDEX_MEDIA_TYPE)
        );

        await this.AssertUnreadableAsync(upstream: upstream, reason: reason);
    }

    [Fact]
    public async Task AManifestLargerThanTheLimitIsRefusedByItsLengthAsync()
    {
        string body =
            RegistryResponses.SINGLE_MANIFEST + new string(c: ' ', count: GitHubSetup.MAX_REGISTRY_RESPONSE_SIZE);

        using RecordingHttpMessageHandler upstream = Answering(() => RegistryResponses.Manifest(body));

        await this.AssertRequestFailedAsync(
            upstream: upstream,
            reason: "the registry's answer is larger than a manifest can be"
        );
    }

    [Fact]
    public async Task AnUnsizedManifestLargerThanTheLimitIsRefusedAsync()
    {
        byte[] body = Padded(GitHubSetup.MAX_REGISTRY_RESPONSE_SIZE + 1);

        using RecordingHttpMessageHandler upstream = Answering(() => RegistryResponses.UnsizedManifest(body));

        await this.AssertRequestFailedAsync(
            upstream: upstream,
            reason: "the registry's answer is larger than a manifest can be"
        );
    }

    [Fact]
    public async Task AManifestLargerThanItsLengthClaimsIsRefusedAsync()
    {
        byte[] body = Padded(RegistryResponses.SINGLE_MANIFEST.Length + 1);

        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.UnsizedManifest(body: body, claimedLength: RegistryResponses.SINGLE_MANIFEST.Length)
        );

        await this.AssertRequestFailedAsync(
            upstream: upstream,
            reason: "the registry's answer is larger than a manifest can be"
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AManifestOfExactlyTheLimitIsReadAsync(bool sized)
    {
        byte[] body = Padded(GitHubSetup.MAX_REGISTRY_RESPONSE_SIZE);

        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.UnsizedManifest(body: body, claimedLength: sized ? body.Length : null)
        );

        ImageDigestResult result = await this.DigestAsync(upstream);

        Assert.Equal(expected: RegistryResponses.DigestOf(Encoding.UTF8.GetString(body)), actual: result.Digest);
    }

    [Fact]
    public async Task ATimeoutFailsTheReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(
            respond: static _ => RegistryResponses.Manifest(RegistryResponses.SINGLE_MANIFEST),
            responseDelay: TimeSpan.FromSeconds(30)
        );

        IHttpClientFactory factory = GetSubstitute<IHttpClientFactory>();
        factory
            .CreateClient(GitHubSetup.RegistryHttpClientName)
            .Returns(_ => new HttpClient(handler: upstream, disposeHandler: false)
            {
                Timeout = TimeSpan.FromMilliseconds(100),
            });

        ImageDigestFailedException exception = await Assert.ThrowsAsync<ImageDigestFailedException>(() =>
            new ImageDigestService(factory)
                .DigestAsync(
                    reference: RegistryResponses.REFERENCE,
                    platform: null,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: FAILED, actual: exception.Message);
        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task ACancelledReadIsNotReportedAsAFailureAsync()
    {
        using RecordingHttpMessageHandler upstream = Answering(() =>
            RegistryResponses.Manifest(RegistryResponses.SINGLE_MANIFEST)
        );
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateService(upstream)
                .DigestAsync(
                    reference: RegistryResponses.REFERENCE,
                    platform: null,
                    cancellationToken: cancellation.Token
                )
                .AsTask()
        );
    }

    [Fact]
    public async Task ATransportFailureFailsTheReadAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ =>
            throw new HttpRequestException("connection refused")
        );

        Exception inner = await this.DigestFailsAsync(upstream);

        Assert.Equal(expected: "connection refused", actual: Assert.IsType<HttpRequestException>(inner).Message);
    }

    [Theory]
    [InlineData("http://registry.example.com/owner/image:1.0")]
    [InlineData(
        "registry.example.com/owner/image@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
    )]
    [InlineData("registry.example.com/owner/image")]
    public async Task ARefusedReferenceIsNeverSentAsync(string reference)
    {
        using RecordingHttpMessageHandler upstream = new(RegistryResponses.Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.DigestAsync(upstream: upstream, reference: reference)
        );

        Assert.Equal(expected: "reference", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ARefusedPlatformIsNeverSentAsync()
    {
        using RecordingHttpMessageHandler upstream = new(RegistryResponses.Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.DigestAsync(upstream: upstream, platform: "linux")
        );

        Assert.Equal(expected: "platform", actual: exception.ParameterName);
        Assert.Empty(upstream.Requests);
    }

    // A valid manifest padded with trailing white space to the given size, which JSON ignores
    private static byte[] Padded(int size)
    {
        byte[] body = new byte[size];
        Array.Fill(array: body, value: (byte)' ');
        Encoding.UTF8.GetBytes(RegistryResponses.SINGLE_MANIFEST).CopyTo(array: body, index: 0);

        return body;
    }
}
