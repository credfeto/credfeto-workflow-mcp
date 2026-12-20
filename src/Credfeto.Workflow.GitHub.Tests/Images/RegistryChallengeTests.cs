using System;
using Credfeto.Workflow.GitHub.Images;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Images;

public sealed class RegistryChallengeTests : TestBase
{
    [Fact]
    public void ReadsTheRealmAndService()
    {
        RegistryChallenge challenge = RegistryChallenge.Parse(
            "realm=\"https://auth.docker.io/token\",service=\"registry.docker.io\",scope=\"repository:library/postgres:pull\""
        );

        Assert.Equal(
            expected: new(Realm: new Uri("https://auth.docker.io/token"), Service: "registry.docker.io"),
            actual: challenge
        );
    }

    [Fact]
    public void ReadsAQuotedValueHoldingCommasAndEscapes()
    {
        RegistryChallenge challenge = RegistryChallenge.Parse(
            "scope=\"repository:a:pull,push\" , REALM = \"https://ghcr.io/token\", service=\"gh\\\"cr\""
        );

        Assert.Equal(expected: new Uri("https://ghcr.io/token"), actual: challenge.Realm);
        Assert.Equal(expected: "gh\"cr", actual: challenge.Service);
    }

    [Fact]
    public void ReadsAnUnquotedValue()
    {
        RegistryChallenge challenge = RegistryChallenge.Parse("realm=https://ghcr.io/token");

        Assert.Equal(expected: new Uri("https://ghcr.io/token"), actual: challenge.Realm);
        Assert.Null(challenge.Service);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("service=\"ghcr.io\"")]
    public static void RefusesAChallengeWithNoRealm(string? parameters)
    {
        GitHubInvalidResponseException exception = Assert.Throws<GitHubInvalidResponseException>(() =>
            RegistryChallenge.Parse(parameters)
        );

        Assert.Equal(expected: "the registry's challenge names no token service", actual: exception.Message);
    }

    [Theory]
    [InlineData("realm=\"https://ghcr.io/token")]
    [InlineData("realm=\"https://ghcr.io/token\\")]
    [InlineData("realm=\"https://ghcr.io/token\"junk")]
    [InlineData("realm")]
    [InlineData("=\"https://ghcr.io/token\"")]
    [InlineData("realm=\"https://ghcr.io/token\",realm=\"https://evil.example.com/token\"")]
    public static void RefusesAMalformedChallenge(string parameters)
    {
        GitHubInvalidResponseException exception = Assert.Throws<GitHubInvalidResponseException>(() =>
            RegistryChallenge.Parse(parameters)
        );

        Assert.Equal(expected: "the registry's challenge could not be read", actual: exception.Message);
    }

    [Theory]
    [InlineData("http://ghcr.io/token")]
    [InlineData("https://user:secret@ghcr.io/token")]
    [InlineData("https://ghcr.io:8443/token")]
    [InlineData("https://127.0.0.1/token")]
    [InlineData("https://[::1]/token")]
    [InlineData("https://localhost/token")]
    [InlineData("https://auth.localhost/token")]
    [InlineData("https://ghcr.io/token#fragment")]
    [InlineData("/token")]
    [InlineData("file:///etc/passwd")]
    public static void RefusesARealmThatIsNotAPublicHttpsAddress(string realm)
    {
        GitHubInvalidResponseException exception = Assert.Throws<GitHubInvalidResponseException>(() =>
            RegistryChallenge.Parse("realm=\"" + realm + "\"")
        );

        Assert.Equal(expected: "the registry's token service is not a public HTTPS address", actual: exception.Message);
    }

    [Fact]
    public void AsksForAPullTokenForTheRepositoryAlone()
    {
        RegistryChallenge challenge = new(
            Realm: new Uri("https://auth.docker.io/token"),
            Service: "registry.docker.io"
        );

        Assert.Equal(
            expected: "https://auth.docker.io/token?service=registry.docker.io&scope=repository%3Alibrary%2Fpostgres%3Apull",
            actual: challenge.TokenUri("library/postgres").AbsoluteUri
        );
    }

    [Fact]
    public void AppendsToARealmThatAlreadyHasAQuery()
    {
        RegistryChallenge challenge = new(Realm: new Uri("https://registry.example.com/auth?v=2"), Service: null);

        Assert.Equal(
            expected: "https://registry.example.com/auth?v=2&scope=repository%3Aowner%2Fimage%3Apull",
            actual: challenge.TokenUri("owner/image").AbsoluteUri
        );
    }
}
