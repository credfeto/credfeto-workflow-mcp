using Credfeto.Workflow.GitHub.Images;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Images;

public sealed class ImagePlatformTests : TestBase
{
    private const string PARAMETER = "platform";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public static void NoPlatformAsksForEveryPlatform(string? value)
    {
        Assert.Null(ImagePlatform.Parse(value: value, parameterName: PARAMETER));
    }

    [Theory]
    [InlineData("linux/amd64", "linux", "amd64", null)]
    [InlineData("linux/arm64/v8", "linux", "arm64", "v8")]
    [InlineData("Linux/ARM/V7", "linux", "arm", "v7")]
    [InlineData("windows/x86_64", "windows", "x86_64", null)]
    public static void ReadsAPlatform(string value, string os, string architecture, string? variant)
    {
        Assert.Equal(
            expected: new(Os: os, Architecture: architecture, Variant: variant),
            actual: ImagePlatform.Parse(value: value, parameterName: PARAMETER)
        );
    }

    [Theory]
    [InlineData("linux")]
    [InlineData("linux/")]
    [InlineData("/amd64")]
    [InlineData("linux/arm64/v8/extra")]
    [InlineData("linux/amd 64")]
    [InlineData("linux\\amd64")]
    public static void RefusesAMalformedPlatform(string value)
    {
        ParameterValidationException exception = Assert.Throws<ParameterValidationException>(() =>
            ImagePlatform.Parse(value: value, parameterName: PARAMETER)
        );

        Assert.Equal(expected: PARAMETER, actual: exception.ParameterName);
        Assert.Equal(
            expected: "it must be os/architecture or os/architecture/variant, such as linux/amd64 or linux/arm64/v8",
            actual: exception.Rule
        );
    }

    [Theory]
    [InlineData(null, "linux/amd64")]
    [InlineData("v8", "linux/arm64/v8")]
    public static void WritesThePlatformAsDockerDoes(string? variant, string expected)
    {
        ImagePlatform platform = new(Os: "linux", Architecture: variant is null ? "amd64" : "arm64", Variant: variant);

        Assert.Equal(expected: expected, actual: platform.ToString());
    }

    [Theory]
    [InlineData("linux", "arm64", null, true)]
    [InlineData("linux", "arm64", "v8", true)]
    [InlineData("linux", "arm64", "v7", false)]
    [InlineData("linux", "amd64", null, false)]
    [InlineData("windows", "arm64", null, false)]
    public static void MatchesEveryVariantWhenNoneIsAskedFor(
        string os,
        string architecture,
        string? variant,
        bool matches
    )
    {
        ImagePlatform candidate = new(Os: "linux", Architecture: "arm64", Variant: "v8");
        ImagePlatform wanted = new(Os: os, Architecture: architecture, Variant: variant);

        Assert.Equal(expected: matches, actual: wanted.Matches(candidate));
    }
}
