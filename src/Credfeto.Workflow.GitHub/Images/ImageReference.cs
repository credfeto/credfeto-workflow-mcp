using System;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Images;

// A tag reference to an image on an HTTPS registry, normalised the way docker does: a reference with no registry host
// is on Docker Hub, docker.io is read from the host Docker Hub serves its registry API on, and a Docker Hub image
// named by a single segment is one of its official images under library/
[DebuggerDisplay("{Registry}/{Repository}:{Tag}")]
public sealed partial record ImageReference(string Registry, string Repository, string Tag)
{
    public const string DOCKER_HUB_REGISTRY = "registry-1.docker.io";

    private const string DOCKER_HUB_LIBRARY = "library/";

    private const int MAX_REFERENCE_LENGTH = 512;

    private const int MAX_REPOSITORY_LENGTH = 255;

    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;

    private const string LOCALHOST = "localhost";

    private const string REFERENCE_FORM = "it must be <registry>/<image>:<tag>, such as ghcr.io/owner/image:1.0";

    private const string HOST_PATTERN = @"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+\z";

    private const string REPOSITORY_PATTERN =
        @"^[a-z0-9]+((\.|_|__|-+)[a-z0-9]+)*(/[a-z0-9]+((\.|_|__|-+)[a-z0-9]+)*)*\z";

    private const string TAG_PATTERN = @"^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}\z";

    private const string PINNED_DIGEST_PATTERN = @"@[a-z0-9]+([+._-][a-z0-9]+)*:[0-9a-fA-F]{32,}\z";

    public Uri ManifestUri => new($"https://{this.Registry}/v2/{this.Repository}/manifests/{this.Tag}");

    public override string ToString()
    {
        return $"{this.Registry}/{this.Repository}:{this.Tag}";
    }

    // The rejected value is never echoed back: each refusal names the rule that was broken instead
    public static ImageReference Parse(string value, string parameterName)
    {
        RefuseUnsupportedForms(value: value, parameterName: parameterName);

        int hostEnd = HostEnd(value);
        string registry =
            hostEnd < 0 ? DOCKER_HUB_REGISTRY : NormaliseRegistry(value[..hostEnd], parameterName: parameterName);
        string path = hostEnd < 0 ? value : value[(hostEnd + 1)..];

        int tagStart = TagStart(path);

        if (tagStart < 0)
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "it must name a tag, such as image:1.0"
            );
        }

        string tag = path[(tagStart + 1)..];

        if (!TagFormat().IsMatch(tag))
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "the tag must be 1 to 128 letters, digits, '_', '.' or '-', and not start with '.' or '-'"
            );
        }

        string repository = NormaliseRepository(
            registry: registry,
            name: path[..tagStart],
            parameterName: parameterName
        );

        return new(Registry: registry, Repository: repository, Tag: tag);
    }

    private static void RefuseUnsupportedForms(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MAX_REFERENCE_LENGTH)
        {
            throw ParameterValidationException.For(parameterName: parameterName, rule: REFERENCE_FORM);
        }

        if (value.Contains(value: "://", comparisonType: StringComparison.Ordinal))
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "give the reference without a scheme; only HTTPS registries are read"
            );
        }

        if (PinnedDigest().IsMatch(value))
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "it is already pinned to a digest; only a tag reference can be looked up"
            );
        }

        if (value.Contains('@', comparisonType: StringComparison.Ordinal))
        {
            throw ParameterValidationException.For(parameterName: parameterName, rule: REFERENCE_FORM);
        }
    }

    // As docker reads a reference, the first segment names a registry host only when more segments follow and it
    // looks like a host: it has a dot or a port, or it is localhost
    private static int HostEnd(string value)
    {
        int slash = value.IndexOf('/', comparisonType: StringComparison.Ordinal);

        if (slash < 0)
        {
            return -1;
        }

        string first = value[..slash];

        return
            first.Contains('.', comparisonType: StringComparison.Ordinal)
            || first.Contains(':', comparisonType: StringComparison.Ordinal)
            || StringComparer.OrdinalIgnoreCase.Equals(x: first, y: LOCALHOST)
            ? slash
            : -1;
    }

    // Only the last segment can carry the tag, so a ':' in a registry host is never read as one
    private static int TagStart(string path)
    {
        int segmentStart = path.AsSpan().LastIndexOf('/') + 1;
        int colon = path.AsSpan(segmentStart).IndexOf(':');

        return colon < 0 ? -1 : segmentStart + colon;
    }

    private static string NormaliseRegistry(string host, string parameterName)
    {
        string registry = host.ToLowerInvariant();

        if (registry.Contains(':', comparisonType: StringComparison.Ordinal))
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "the registry must be served over HTTPS on its default port, so no port can be given"
            );
        }

        if (IsLocal(registry) || !HostFormat().IsMatch(registry))
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "the registry must be a public host name, such as ghcr.io"
            );
        }

        return
            StringComparer.Ordinal.Equals(x: registry, y: "docker.io")
            || StringComparer.Ordinal.Equals(x: registry, y: "index.docker.io")
            ? DOCKER_HUB_REGISTRY
            : registry;
    }

    private static bool IsLocal(string registry)
    {
        return StringComparer.Ordinal.Equals(x: registry, y: LOCALHOST)
            || registry.EndsWith(value: "." + LOCALHOST, comparisonType: StringComparison.Ordinal)
            || IPAddress.TryParse(ipString: registry, address: out _);
    }

    private static string NormaliseRepository(string registry, string name, string parameterName)
    {
        string repository =
            StringComparer.Ordinal.Equals(x: registry, y: DOCKER_HUB_REGISTRY)
            && !name.Contains('/', comparisonType: StringComparison.Ordinal)
                ? DOCKER_HUB_LIBRARY + name
                : name;

        if (repository.Length > MAX_REPOSITORY_LENGTH || !RepositoryFormat().IsMatch(repository))
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "the image name must be lower case segments of letters and digits joined by '/', '.', '_' or '-'"
            );
        }

        return repository;
    }

    [GeneratedRegex(
        pattern: HOST_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex HostFormat();

    [GeneratedRegex(
        pattern: REPOSITORY_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex RepositoryFormat();

    [GeneratedRegex(
        pattern: TAG_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex TagFormat();

    [GeneratedRegex(
        pattern: PINNED_DIGEST_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex PinnedDigest();
}
