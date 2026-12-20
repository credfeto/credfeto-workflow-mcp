using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Images;

// A platform an image is built for, written os/architecture[/variant] as docker does
[DebuggerDisplay("{Os}/{Architecture}/{Variant}")]
public sealed partial record ImagePlatform(string Os, string Architecture, string? Variant)
{
    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;

    private const string PLATFORM_PATTERN = "^(?<os>[a-z0-9]+)/(?<architecture>[a-z0-9_]+)(/(?<variant>[a-z0-9]+))?\\z";

    public override string ToString()
    {
        return this.Variant is null
            ? $"{this.Os}/{this.Architecture}"
            : $"{this.Os}/{this.Architecture}/{this.Variant}";
    }

    // No platform asks for every platform, so null is returned for it rather than a refusal
    public static ImagePlatform? Parse(string? value, string parameterName)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        Match match = PlatformFormat().Match(value.ToLowerInvariant());

        if (!match.Success)
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "it must be os/architecture or os/architecture/variant, such as linux/amd64 or linux/arm64/v8"
            );
        }

        Group variant = match.Groups["variant"];

        return new(
            Os: match.Groups["os"].Value,
            Architecture: match.Groups["architecture"].Value,
            Variant: variant.Success ? variant.Value : null
        );
    }

    // A platform asked for without a variant matches every variant of its architecture, as docker pull does
    public bool Matches(ImagePlatform candidate)
    {
        return StringComparer.Ordinal.Equals(x: this.Os, y: candidate.Os)
            && StringComparer.Ordinal.Equals(x: this.Architecture, y: candidate.Architecture)
            && (this.Variant is null || StringComparer.Ordinal.Equals(x: this.Variant, y: candidate.Variant));
    }

    [GeneratedRegex(
        pattern: PLATFORM_PATTERN,
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex PlatformFormat();
}
