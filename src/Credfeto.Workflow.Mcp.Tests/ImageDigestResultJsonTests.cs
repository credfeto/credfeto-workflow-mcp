using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class ImageDigestResultJsonTests : TestBase
{
    private const string INDEX_DIGEST = "sha256:1111111111111111111111111111111111111111111111111111111111111111";

    private const string ARM64_DIGEST = "sha256:2222222222222222222222222222222222222222222222222222222222222222";

    // The serialiser writes '+' as the escape \u002B, which any JSON reader decodes back to '+'
    private const string JSON =
        "{\"reference\":\"registry-1.docker.io/library/postgres:16\",\"digest\":\""
        + INDEX_DIGEST
        + "\",\"mediaType\":\"application/vnd.oci.image.index.v1\\u002Bjson\",\"platforms\":[{\"platform\":\"linux/arm64/v8\",\"digest\":\""
        + ARM64_DIGEST
        + "\"}]}";

    private const string SINGLE_MANIFEST_JSON =
        "{\"reference\":\"ghcr.io/owner/image:1.0\",\"digest\":\""
        + INDEX_DIGEST
        + "\",\"mediaType\":\"application/vnd.oci.image.manifest.v1\\u002Bjson\",\"platforms\":[]}";

    [Fact]
    public static void ADigestSerialisesInCamelCase()
    {
        ImageDigestResult result = new(
            Reference: "registry-1.docker.io/library/postgres:16",
            Digest: INDEX_DIGEST,
            MediaType: "application/vnd.oci.image.index.v1+json",
            Platforms: [new(Platform: "linux/arm64/v8", Digest: ARM64_DIGEST)]
        );

        Assert.Equal(expected: JSON, actual: Serialise(result));
    }

    [Theory]
    [InlineData(JSON)]
    [InlineData(SINGLE_MANIFEST_JSON)]
    public static void ADigestRoundTrips(string json)
    {
        ImageDigestResult? result = JsonSerializer.Deserialize(
            json: json,
            jsonTypeInfo: AppJsonContext.Default.ImageDigestResult
        );

        Assert.NotNull(result);
        Assert.Equal(expected: json, actual: Serialise(result));
    }

    private static string Serialise(ImageDigestResult result)
    {
        return JsonSerializer.Serialize(value: result, jsonTypeInfo: AppJsonContext.Default.ImageDigestResult);
    }
}
