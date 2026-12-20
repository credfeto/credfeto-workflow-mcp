using System;
using Credfeto.Workflow.GitHub.Images;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Images;

public sealed class ImageReferenceTests : TestBase
{
    private const string PARAMETER = "reference";

    private const string DIGEST = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static ParameterValidationException Refused(string value)
    {
        ParameterValidationException exception = Assert.Throws<ParameterValidationException>(() =>
            ImageReference.Parse(value: value, parameterName: PARAMETER)
        );

        Assert.Equal(expected: PARAMETER, actual: exception.ParameterName);
        Assert.DoesNotContain(
            expectedSubstring: value,
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );

        return exception;
    }

    [Theory]
    [InlineData("ghcr.io/owner/image:1.0", "ghcr.io", "owner/image", "1.0")]
    [InlineData("GHCR.IO/owner/image:v1.2.3-rc_1", "ghcr.io", "owner/image", "v1.2.3-rc_1")]
    [InlineData("quay.io/org/team/image:latest", "quay.io", "org/team/image", "latest")]
    [InlineData("mcr.microsoft.com/dotnet/sdk:10.0", "mcr.microsoft.com", "dotnet/sdk", "10.0")]
    [InlineData("ghcr.io/owner/my_image__x.y-z:1", "ghcr.io", "owner/my_image__x.y-z", "1")]
    public static void ReadsARegistryReference(string value, string registry, string repository, string tag)
    {
        ImageReference reference = ImageReference.Parse(value: value, parameterName: PARAMETER);

        Assert.Equal(expected: new(Registry: registry, Repository: repository, Tag: tag), actual: reference);
    }

    [Theory]
    [InlineData("postgres:16", "library/postgres", "16")]
    [InlineData("credfeto/image:1.0", "credfeto/image", "1.0")]
    [InlineData("docker.io/postgres:16", "library/postgres", "16")]
    [InlineData("docker.io/credfeto/image:1.0", "credfeto/image", "1.0")]
    [InlineData("index.docker.io/postgres:16", "library/postgres", "16")]
    [InlineData("registry-1.docker.io/postgres:16", "library/postgres", "16")]
    [InlineData("docker.io/library/postgres:16", "library/postgres", "16")]
    public static void NormalisesADockerHubReference(string value, string repository, string tag)
    {
        ImageReference reference = ImageReference.Parse(value: value, parameterName: PARAMETER);

        Assert.Equal(
            expected: new(Registry: ImageReference.DOCKER_HUB_REGISTRY, Repository: repository, Tag: tag),
            actual: reference
        );
    }

    [Fact]
    public void WritesTheNormalisedReference()
    {
        ImageReference reference = ImageReference.Parse(value: "postgres:16", parameterName: PARAMETER);

        Assert.Equal(expected: "registry-1.docker.io/library/postgres:16", actual: reference.ToString());
    }

    [Fact]
    public void ReadsTheManifestOverHttps()
    {
        ImageReference reference = ImageReference.Parse(value: "ghcr.io/owner/image:1.0", parameterName: PARAMETER);

        Assert.Equal(expected: new Uri("https://ghcr.io/v2/owner/image/manifests/1.0"), actual: reference.ManifestUri);
    }

    [Theory]
    [InlineData("ghcr.io/owner/image@" + DIGEST)]
    [InlineData("ghcr.io/owner/image:1.0@" + DIGEST)]
    [InlineData("postgres@" + DIGEST)]
    public static void RefusesAReferenceAlreadyPinnedToADigest(string value)
    {
        ParameterValidationException exception = Refused(value);

        Assert.Equal(
            expected: "it is already pinned to a digest; only a tag reference can be looked up",
            actual: exception.Rule
        );
    }

    [Theory]
    [InlineData("http://ghcr.io/owner/image:1.0")]
    [InlineData("https://ghcr.io/owner/image:1.0")]
    [InlineData("oci://ghcr.io/owner/image:1.0")]
    public static void RefusesAReferenceWithAScheme(string value)
    {
        ParameterValidationException exception = Refused(value);

        Assert.Equal(
            expected: "give the reference without a scheme; only HTTPS registries are read",
            actual: exception.Rule
        );
    }

    [Theory]
    [InlineData("ghcr.io:443/owner/image:1.0")]
    [InlineData("registry.example.com:5000/image:1.0")]
    [InlineData("localhost:5000/image:1.0")]
    public static void RefusesARegistryPort(string value)
    {
        ParameterValidationException exception = Refused(value);

        Assert.Equal(
            expected: "the registry must be served over HTTPS on its default port, so no port can be given",
            actual: exception.Rule
        );
    }

    [Theory]
    [InlineData("localhost/image:1.0")]
    [InlineData("LOCALHOST/image:1.0")]
    [InlineData("registry.localhost/image:1.0")]
    [InlineData("127.0.0.1/image:1.0")]
    [InlineData("10.0.0.5/image:1.0")]
    [InlineData("-bad.example.com/image:1.0")]
    [InlineData("bad_host.example.com/image:1.0")]
    public static void RefusesARegistryThatIsNotAPublicHostName(string value)
    {
        ParameterValidationException exception = Refused(value);

        Assert.Equal(expected: "the registry must be a public host name, such as ghcr.io", actual: exception.Rule);
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("ghcr.io/owner/image")]
    [InlineData("ghcr.io/owner/image:")]
    public static void RefusesAReferenceWithNoTag(string value)
    {
        ParameterValidationException exception = Assert.Throws<ParameterValidationException>(() =>
            ImageReference.Parse(value: value, parameterName: PARAMETER)
        );

        Assert.Equal(expected: PARAMETER, actual: exception.ParameterName);
        Assert.Contains(
            expectedSubstring: "tag",
            actualString: exception.Rule,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void ReadsTheTagOnlyFromTheLastSegment()
    {
        ParameterValidationException exception = Refused("ghcr.io/owner:1/image");

        Assert.Equal(expected: "it must name a tag, such as image:1.0", actual: exception.Rule);
    }

    [Theory]
    [InlineData("ghcr.io/owner/image:.hidden")]
    [InlineData("ghcr.io/owner/image:-dash")]
    [InlineData("ghcr.io/owner/image:has space")]
    [InlineData("ghcr.io/owner/image:a:b")]
    public static void RefusesAMalformedTag(string value)
    {
        ParameterValidationException exception = Refused(value);

        Assert.Equal(
            expected: "the tag must be 1 to 128 letters, digits, '_', '.' or '-', and not start with '.' or '-'",
            actual: exception.Rule
        );
    }

    [Fact]
    public void RefusesATagLongerThan128Characters()
    {
        Refused("ghcr.io/owner/image:" + new string(c: 'a', count: 129));
    }

    [Fact]
    public void ReadsATagOf128Characters()
    {
        string tag = new(c: 'a', count: 128);

        ImageReference reference = ImageReference.Parse(value: "ghcr.io/owner/image:" + tag, parameterName: PARAMETER);

        Assert.Equal(expected: tag, actual: reference.Tag);
    }

    [Theory]
    [InlineData("ghcr.io/Owner/image:1.0")]
    [InlineData("ghcr.io/owner//image:1.0")]
    [InlineData("ghcr.io/owner/image-:1.0")]
    [InlineData("ghcr.io/owner/.image:1.0")]
    [InlineData("ghcr.io/:1.0")]
    [InlineData("Postgres:16")]
    public static void RefusesAMalformedImageName(string value)
    {
        ParameterValidationException exception = Refused(value);

        Assert.Equal(
            expected: "the image name must be lower case segments of letters and digits joined by '/', '.', '_' or '-'",
            actual: exception.Rule
        );
    }

    [Fact]
    public void RefusesAnImageNameLongerThan255Characters()
    {
        Refused("ghcr.io/" + new string(c: 'a', count: 256) + ":1");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("user@ghcr.io/owner/image:1.0")]
    public static void RefusesSomethingThatIsNotAReference(string value)
    {
        ParameterValidationException exception = Assert.Throws<ParameterValidationException>(() =>
            ImageReference.Parse(value: value, parameterName: PARAMETER)
        );

        Assert.Equal(
            expected: "it must be <registry>/<image>:<tag>, such as ghcr.io/owner/image:1.0",
            actual: exception.Rule
        );
    }

    [Fact]
    public void RefusesAReferenceLongerThan512Characters()
    {
        ParameterValidationException exception = Refused("ghcr.io/" + new string(c: 'a', count: 510) + ":1");

        Assert.Equal(
            expected: "it must be <registry>/<image>:<tag>, such as ghcr.io/owner/image:1.0",
            actual: exception.Rule
        );
    }
}
