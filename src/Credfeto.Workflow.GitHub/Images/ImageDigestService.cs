using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Images;

// Reads an image's digest anonymously, as docker pull does for a public image: the manifest is asked for without
// credentials, and a Bearer challenge is answered with a pull token for that repository alone, which is only ever
// sent back to the registry. Only GET is used and every answer is size-checked before it is read
public sealed partial class ImageDigestService : IImageDigestService
{
    public const string OCI_INDEX_MEDIA_TYPE = "application/vnd.oci.image.index.v1+json";

    public const string OCI_MANIFEST_MEDIA_TYPE = "application/vnd.oci.image.manifest.v1+json";

    public const string DOCKER_MANIFEST_LIST_MEDIA_TYPE = "application/vnd.docker.distribution.manifest.list.v2+json";

    public const string DOCKER_MANIFEST_MEDIA_TYPE = "application/vnd.docker.distribution.manifest.v2+json";

    private const string DIGEST_HEADER_NAME = "Docker-Content-Digest";

    private const string SHA256_PREFIX = "sha256:";

    // An attestation is listed in an index under this platform; it is not an image that can be run
    private const string UNKNOWN_OS = "unknown";

    private const int SCHEMA_VERSION = 2;

    private const int MAX_TOKEN_LENGTH = 16 * 1024;

    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;

    private const string DIGEST_PATTERN = "^sha256:[0-9a-f]{64}\\z";

    private const string PLATFORM_PART_PATTERN = "^[a-z0-9_.-]{1,64}\\z";

    private const string TOKEN_PATTERN = "^[A-Za-z0-9._~+/-]+=*\\z";

    // In order of preference: an index first, so a multi-platform image is answered with the digest that covers
    // every platform, then a single manifest; OCI before docker's equivalent
    private static readonly string[] AcceptedMediaTypes =
    [
        OCI_INDEX_MEDIA_TYPE,
        DOCKER_MANIFEST_LIST_MEDIA_TYPE,
        OCI_MANIFEST_MEDIA_TYPE,
        DOCKER_MANIFEST_MEDIA_TYPE,
    ];

    private readonly IHttpClientFactory _httpClientFactory;

    public ImageDigestService(IHttpClientFactory httpClientFactory)
    {
        this._httpClientFactory = httpClientFactory;
    }

    // The reference and platform are validated before anything is read, so a malformed one is reported as such and
    // never sent to a registry
    public ValueTask<ImageDigestResult> DigestAsync(
        string reference,
        string? platform,
        CancellationToken cancellationToken
    )
    {
        ImageReference image = ImageReference.Parse(value: reference, parameterName: nameof(reference));
        ImagePlatform? wanted = ImagePlatform.Parse(value: platform, parameterName: nameof(platform));

        return this.ReadAsync(image: image, wanted: wanted, cancellationToken: cancellationToken);
    }

    private async ValueTask<ImageDigestResult> ReadAsync(
        ImageReference image,
        ImagePlatform? wanted,
        CancellationToken cancellationToken
    )
    {
        try
        {
            HttpClient httpClient = this._httpClientFactory.CreateClient(GitHubSetup.RegistryHttpClientName);

            RegistryManifest manifest = await ReadManifestAsync(
                httpClient: httpClient,
                image: image,
                cancellationToken: cancellationToken
            );

            return Project(image: image, wanted: wanted, manifest: manifest);
        }
        catch (Exception exception)
            when (exception is HttpRequestException or GitHubInvalidResponseException or JsonException)
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new ImageDigestFailedException(
                message: $"could not read the digest of {image}",
                innerException: exception
            );
        }
    }

    private static async ValueTask<RegistryManifest> ReadManifestAsync(
        HttpClient httpClient,
        ImageReference image,
        CancellationToken cancellationToken
    )
    {
        using HttpResponseMessage anonymous = await SendManifestRequestAsync(
            httpClient: httpClient,
            image: image,
            token: null,
            cancellationToken: cancellationToken
        );

        if (anonymous.StatusCode != HttpStatusCode.Unauthorized)
        {
            return await ManifestAsync(image: image, response: anonymous, cancellationToken: cancellationToken);
        }

        string token = await ReadTokenAsync(
            httpClient: httpClient,
            image: image,
            challenge: Challenge(anonymous),
            cancellationToken: cancellationToken
        );

        using HttpResponseMessage authorised = await SendManifestRequestAsync(
            httpClient: httpClient,
            image: image,
            token: token,
            cancellationToken: cancellationToken
        );

        // A registry refuses a pull token for a repository that does not exist just as it does for a private one
        if (authorised.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new ImageNotFoundException($"the image {image} was not found or is not public");
        }

        return await ManifestAsync(image: image, response: authorised, cancellationToken: cancellationToken);
    }

    private static async ValueTask<HttpResponseMessage> SendManifestRequestAsync(
        HttpClient httpClient,
        ImageReference image,
        string? token,
        CancellationToken cancellationToken
    )
    {
        using HttpRequestMessage request = new(method: HttpMethod.Get, requestUri: image.ManifestUri);

        foreach (string mediaType in AcceptedMediaTypes)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(mediaType));
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                scheme: RegistryChallenge.BEARER_SCHEME,
                parameter: token
            );
        }

        return await GitHubHttpSender.SendAsync(
            httpClient: httpClient,
            request: request,
            cancellationToken: cancellationToken
        );
    }

    private static RegistryChallenge Challenge(HttpResponseMessage response)
    {
        AuthenticationHeaderValue? bearer = response.Headers.WwwAuthenticate.FirstOrDefault(static challenge =>
            StringComparer.OrdinalIgnoreCase.Equals(x: challenge.Scheme, y: RegistryChallenge.BEARER_SCHEME)
        );

        return bearer is null
            ? throw new GitHubInvalidResponseException("the registry offers no anonymous pull token")
            : RegistryChallenge.Parse(bearer.Parameter);
    }

    // The token service is asked without any credentials, so only a public repository's pull token is ever given
    private static async ValueTask<string> ReadTokenAsync(
        HttpClient httpClient,
        ImageReference image,
        RegistryChallenge challenge,
        CancellationToken cancellationToken
    )
    {
        using HttpRequestMessage request = new(
            method: HttpMethod.Get,
            requestUri: challenge.TokenUri(image.Repository)
        );

        using HttpResponseMessage response = await GitHubHttpSender.SendAsync(
            httpClient: httpClient,
            request: request,
            cancellationToken: cancellationToken
        );

        if (!response.IsSuccessStatusCode)
        {
            throw Failure(response: response, reason: "the registry's token service refused a pull token");
        }

        byte[] body = await ReadBoundedAsync(content: response.Content, cancellationToken: cancellationToken);

        RegistryTokenResponse? answer = JsonSerializer.Deserialize(
            utf8Json: body,
            jsonTypeInfo: GitHubJsonContext.Default.RegistryTokenResponse
        );

        string? token = PullToken(answer);

        return token is not null && token.Length <= MAX_TOKEN_LENGTH && TokenFormat().IsMatch(token)
            ? token
            : throw new GitHubInvalidResponseException("the registry's token service sent no usable pull token");
    }

    // token is preferred and access_token only read when it is missing, as the distribution spec says
    private static string? PullToken(RegistryTokenResponse? answer)
    {
        if (answer is null)
        {
            return null;
        }

        return string.IsNullOrEmpty(answer.Token) ? answer.AccessToken : answer.Token;
    }

    private static async ValueTask<RegistryManifest> ManifestAsync(
        ImageReference image,
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new ImageNotFoundException($"the image {image} was not found");
        }

        // Redirects are never followed, so a 3xx is refused with every other answer that is not the manifest
        if (!response.IsSuccessStatusCode)
        {
            throw Failure(response: response, reason: "the registry did not send the manifest");
        }

        byte[] body = await ReadBoundedAsync(content: response.Content, cancellationToken: cancellationToken);
        string digest = SHA256_PREFIX + Convert.ToHexStringLower(SHA256.HashData(body));

        CheckDigestHeader(response: response, digest: digest);

        RegistryManifestResponse manifest = JsonSerializer.Deserialize(
            utf8Json: body,
            jsonTypeInfo: GitHubJsonContext.Default.RegistryManifestResponse
        ) ?? throw new GitHubInvalidResponseException("the registry sent an empty manifest");

        if (manifest.SchemaVersion != SCHEMA_VERSION)
        {
            throw new GitHubInvalidResponseException("the registry sent a manifest of an unsupported schema");
        }

        return new(Digest: digest, MediaType: MediaType(response: response, manifest: manifest), Body: manifest);
    }

    // The digest is taken over the bytes received, so it is what a pull pinned to it would check; a registry that
    // names a different one sent something else
    private static void CheckDigestHeader(HttpResponseMessage response, string digest)
    {
        if (
            response.Headers.TryGetValues(name: DIGEST_HEADER_NAME, values: out IEnumerable<string>? values)
            && values.Any(value => !StringComparer.Ordinal.Equals(x: value.Trim(), y: digest))
        )
        {
            throw new GitHubInvalidResponseException("the registry's digest does not match the manifest it sent");
        }
    }

    // A registry names the type in Content-Type, and an OCI manifest may also carry it in its body
    private static string MediaType(HttpResponseMessage response, RegistryManifestResponse manifest)
    {
        string? mediaType = AcceptedMediaTypes.FirstOrDefault(accepted =>
            StringComparer.Ordinal.Equals(x: accepted, y: response.Content.Headers.ContentType?.MediaType)
        )
            ?? AcceptedMediaTypes.FirstOrDefault(accepted =>
                StringComparer.Ordinal.Equals(x: accepted, y: manifest.MediaType)
            );

        return mediaType
            ?? throw new GitHubInvalidResponseException("the registry sent a manifest of an unsupported type");
    }

    private static bool IsIndex(string mediaType)
    {
        return StringComparer.Ordinal.Equals(x: mediaType, y: OCI_INDEX_MEDIA_TYPE)
            || StringComparer.Ordinal.Equals(x: mediaType, y: DOCKER_MANIFEST_LIST_MEDIA_TYPE);
    }

    // A single manifest names no platform without reading its config, so a platform asked for is not checked
    // against it and no per-platform digests are listed
    private static ImageDigestResult Project(ImageReference image, ImagePlatform? wanted, RegistryManifest manifest)
    {
        if (!IsIndex(manifest.MediaType))
        {
            return new(
                Reference: image.ToString(),
                Digest: manifest.Digest,
                MediaType: manifest.MediaType,
                Platforms: []
            );
        }

        IReadOnlyList<ImagePlatformDigest> platforms = Platforms(index: manifest.Body, wanted: wanted);

        if (wanted is not null && platforms.Count == 0)
        {
            throw new ImageNotFoundException($"the image {image} has no manifest for the platform {wanted}");
        }

        return new(
            Reference: image.ToString(),
            Digest: manifest.Digest,
            MediaType: manifest.MediaType,
            Platforms: platforms
        );
    }

    // In the order the index lists them, which is the order docker pull tries them in
    private static IReadOnlyList<ImagePlatformDigest> Platforms(RegistryManifestResponse index, ImagePlatform? wanted)
    {
        IReadOnlyList<RegistryManifestEntryResponse?> entries = index.Manifests
            ?? throw new GitHubInvalidResponseException("the registry sent an index with no manifests");

        List<ImagePlatformDigest> platforms = [];

        foreach (RegistryManifestEntryResponse? entry in entries)
        {
            if (entry is null)
            {
                throw new GitHubInvalidResponseException("the registry sent an index with an empty entry");
            }

            if (
                entry.Platform is not { } entryPlatform
                || StringComparer.Ordinal.Equals(x: entryPlatform.Os, y: UNKNOWN_OS)
            )
            {
                continue;
            }

            ImagePlatform platform = EntryPlatform(entryPlatform);

            if (wanted is null || wanted.Matches(platform))
            {
                platforms.Add(new(Platform: platform.ToString(), Digest: EntryDigest(entry)));
            }
        }

        return platforms;
    }

    private static ImagePlatform EntryPlatform(RegistryPlatformResponse platform)
    {
        if (
            !IsPlatformPart(platform.Os)
            || !IsPlatformPart(platform.Architecture)
            || platform.Variant is not null && !IsPlatformPart(platform.Variant)
        )
        {
            throw new GitHubInvalidResponseException("the registry sent an index entry with an unreadable platform");
        }

        return new(Os: platform.Os, Architecture: platform.Architecture, Variant: platform.Variant);
    }

    private static bool IsPlatformPart([NotNullWhen(true)] string? value)
    {
        return value is not null && PlatformPartFormat().IsMatch(value);
    }

    private static string EntryDigest(RegistryManifestEntryResponse entry)
    {
        return entry.Digest is { } digest && DigestFormat().IsMatch(digest)
            ? digest
            : throw new GitHubInvalidResponseException("the registry sent an index entry with an unreadable digest");
    }

    private static HttpRequestException Failure(HttpResponseMessage response, string reason)
    {
        return new(message: reason, inner: null, statusCode: response.StatusCode);
    }

    // Content-Length is not trusted, so one byte past the limit is read to detect a body larger than it claims
    private static async ValueTask<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        long limit = Math.Min(
            val1: content.Headers.ContentLength ?? GitHubSetup.MAX_REGISTRY_RESPONSE_SIZE,
            val2: GitHubSetup.MAX_REGISTRY_RESPONSE_SIZE
        );

        if (content.Headers.ContentLength > GitHubSetup.MAX_REGISTRY_RESPONSE_SIZE)
        {
            throw TooLarge();
        }

        byte[] buffer = new byte[limit + 1];

        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken);

        int length = await stream.ReadAtLeastAsync(
            buffer: buffer,
            minimumBytes: buffer.Length,
            throwOnEndOfStream: false,
            cancellationToken: cancellationToken
        );

        return length > limit ? throw TooLarge() : buffer[..length];
    }

    private static HttpRequestException TooLarge()
    {
        return new(message: "the registry's answer is larger than a manifest can be");
    }

    [GeneratedRegex(
        pattern: DIGEST_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex DigestFormat();

    [GeneratedRegex(
        pattern: PLATFORM_PART_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex PlatformPartFormat();

    [GeneratedRegex(
        pattern: TOKEN_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex TokenFormat();
}
