using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Text;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;

namespace Credfeto.Workflow.GitHub.Images;

// The Bearer challenge a registry answers an anonymous read with, naming the token service to ask for a pull token.
// The realm is upstream content, so it is only accepted on a public HTTPS host and never carries credentials
[DebuggerDisplay("{Realm}: {Service}")]
public sealed record RegistryChallenge(Uri Realm, string? Service)
{
    public const string BEARER_SCHEME = "Bearer";

    private const string REALM_PARAMETER = "realm";

    private const string SERVICE_PARAMETER = "service";

    private const string LOCALHOST = "localhost";

    // The token is asked for the repository alone and for pull only, the narrowest scope a read needs
    public Uri TokenUri(string repository)
    {
        string separator = string.IsNullOrEmpty(this.Realm.Query) ? "?" : "&";
        string service = this.Service is null ? string.Empty : $"service={Uri.EscapeDataString(this.Service)}&";
        string scope = Uri.EscapeDataString($"repository:{repository}:pull");

        return new($"{this.Realm.AbsoluteUri}{separator}{service}scope={scope}");
    }

    // The parameters follow RFC 9110's auth-param: a token or a quoted string, so a quoted value may hold commas
    public static RegistryChallenge Parse(string? parameters)
    {
        Dictionary<string, string> values = ReadParameters(parameters ?? string.Empty);

        if (!values.TryGetValue(key: REALM_PARAMETER, value: out string? realm))
        {
            throw new GitHubInvalidResponseException("the registry's challenge names no token service");
        }

        return new(
            Realm: ValidRealm(realm),
            Service: values.TryGetValue(key: SERVICE_PARAMETER, value: out string? service) ? service : null
        );
    }

    private static Uri ValidRealm(string realm)
    {
        if (
            !Uri.TryCreate(uriString: realm, uriKind: UriKind.Absolute, result: out Uri? uri)
            || !StringComparer.Ordinal.Equals(x: uri.Scheme, y: Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !uri.IsDefaultPort
            || uri.HostNameType != UriHostNameType.Dns
            || IsLocal(uri.IdnHost)
        )
        {
            throw new GitHubInvalidResponseException("the registry's token service is not a public HTTPS address");
        }

        return uri;
    }

    private static bool IsLocal(string host)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: host, y: LOCALHOST)
            || host.EndsWith(value: "." + LOCALHOST, comparisonType: StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(ipString: host, address: out _);
    }

    private static Dictionary<string, string> ReadParameters(string parameters)
    {
        Dictionary<string, string> values = [with(StringComparer.OrdinalIgnoreCase)];
        int start = SkipSeparators(text: parameters, position: 0);

        while (start < parameters.Length)
        {
            int offset = parameters.AsSpan(start).IndexOf('=');

            if (offset < 0)
            {
                throw InvalidChallenge();
            }

            int equals = start + offset;

            string name = parameters[start..equals].Trim();
            (string value, int next) = ReadValue(text: parameters, position: equals + 1);

            if (name.Length == 0 || !values.TryAdd(key: name, value: value))
            {
                throw InvalidChallenge();
            }

            start = SkipSeparators(text: parameters, position: next);
        }

        return values;
    }

    private static int SkipSeparators(string text, int position)
    {
        int index = position;

        while (index < text.Length && (text[index] == ',' || char.IsWhiteSpace(text[index])))
        {
            ++index;
        }

        return index;
    }

    private static (string Value, int Next) ReadValue(string text, int position)
    {
        int start = SkipWhiteSpace(text: text, position: position);

        if (start < text.Length && text[start] == '"')
        {
            return ReadQuoted(text: text, position: start + 1);
        }

        int comma = text.AsSpan(start).IndexOf(',');
        int end = comma < 0 ? text.Length : start + comma;

        return (text[start..end].Trim(), end);
    }

    private static int SkipWhiteSpace(string text, int position)
    {
        int index = position;

        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            ++index;
        }

        return index;
    }

    // A backslash escapes the character after it. A value with no closing quote, or with anything but a separator
    // after it, is not a challenge
    private static (string Value, int Next) ReadQuoted(string text, int position)
    {
        StringBuilder value = new();
        int index = position;

        while (index < text.Length && text[index] != '"')
        {
            int character = text[index] == '\\' ? index + 1 : index;

            if (character == text.Length)
            {
                throw InvalidChallenge();
            }

            _ = value.Append(text[character]);
            index = character + 1;
        }

        int next = SkipWhiteSpace(text: text, position: index + 1);

        if (index == text.Length || next < text.Length && text[next] != ',')
        {
            throw InvalidChallenge();
        }

        return (value.ToString(), next);
    }

    private static GitHubInvalidResponseException InvalidChallenge()
    {
        return new("the registry's challenge could not be read");
    }
}
