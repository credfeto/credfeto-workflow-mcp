using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Images;

namespace Credfeto.Workflow.GitHub.Tests.Images;

internal static class RegistryResponses
{
    public const string REFERENCE = "registry.example.com/owner/image:1.0";

    public const string MANIFEST_URI = "https://registry.example.com/v2/owner/image/manifests/1.0";

    public const string AMD64_DIGEST = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public const string ARM64_DIGEST = "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    public const string ATTESTATION_DIGEST = "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

    public const string SINGLE_MANIFEST =
        "{\"schemaVersion\":2,\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"config\":{},\"layers\":[]}";

    // linux/amd64, then linux/arm64/v8, then an attestation, as buildx lists them
    public const string INDEX =
        "{\"schemaVersion\":2,\"mediaType\":\"application/vnd.oci.image.index.v1+json\",\"manifests\":["
        + "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"digest\":\""
        + AMD64_DIGEST
        + "\",\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}},"
        + "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"digest\":\""
        + ARM64_DIGEST
        + "\",\"platform\":{\"os\":\"linux\",\"architecture\":\"arm64\",\"variant\":\"v8\"}},"
        + "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"digest\":\""
        + ATTESTATION_DIGEST
        + "\",\"platform\":{\"os\":\"unknown\",\"architecture\":\"unknown\"}}"
        + "]}";

    public static string IndexWith(string entries)
    {
        return "{\"schemaVersion\":2,\"mediaType\":\"application/vnd.oci.image.index.v1+json\",\"manifests\":["
            + entries
            + "]}";
    }

    public static string DigestOf(string body)
    {
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
    }

    public static HttpResponseMessage Manifest(
        string body,
        string contentType = ImageDigestService.OCI_MANIFEST_MEDIA_TYPE,
        string? digestHeader = null
    )
    {
        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new StringContent(content: body, encoding: Encoding.UTF8)
            {
                Headers = { ContentType = MediaTypeHeaderValue.Parse(contentType) },
            },
        };

        if (digestHeader is not null)
        {
            response.Headers.TryAddWithoutValidation(name: "Docker-Content-Digest", value: digestHeader);
        }

        return response;
    }

    // Sent with no Content-Length, or with one that understates the body, as a registry could
    public static HttpResponseMessage UnsizedManifest(byte[] body, long? claimedLength = null)
    {
        UnsizedContent content = new(body);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(ImageDigestService.OCI_MANIFEST_MEDIA_TYPE);
        content.Headers.ContentLength = claimedLength;

        return new(HttpStatusCode.OK) { Content = content };
    }

    // Set as text so the header is parsed as it would be off the wire
    public static HttpResponseMessage Unauthorized(string challenge)
    {
        HttpResponseMessage response = new(HttpStatusCode.Unauthorized);
        response.Headers.TryAddWithoutValidation(name: "WWW-Authenticate", value: challenge);

        return response;
    }

    public static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class UnsizedContent : HttpContent
    {
        private readonly byte[] _body;

        public UnsizedContent(byte[] body)
        {
            this._body = body;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return stream.WriteAsync(buffer: this._body, cancellationToken: CancellationToken.None).AsTask();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;

            return false;
        }
    }
}
