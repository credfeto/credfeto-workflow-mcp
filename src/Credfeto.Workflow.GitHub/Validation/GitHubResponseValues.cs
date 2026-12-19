using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Validation;

// Checks values read from a GitHub response; a value that fails is a response the caller cannot trust, so each check
// throws GitHubInvalidResponseException with the caller's own message
internal static class GitHubResponseValues
{
    private const int COMMIT_SHA_LENGTH = 40;

    // GitHub always names an object by its lower-case SHA, so anything else is not a SHA GitHub would return
    private static readonly SearchValues<char> LowerHexDigits = SearchValues.Create("0123456789abcdef");

    public static bool IsCommitSha([NotNullWhen(true)] string? sha)
    {
        return sha is { Length: COMMIT_SHA_LENGTH } && !sha.AsSpan().ContainsAnyExcept(LowerHexDigits);
    }

    public static string CommitSha(string? sha, string invalidMessage)
    {
        return IsCommitSha(sha) ? sha : throw new GitHubInvalidResponseException(invalidMessage);
    }

    public static string Branch(string? branch, string missingMessage, string invalidMessage)
    {
        if (string.IsNullOrEmpty(branch))
        {
            throw new GitHubInvalidResponseException(missingMessage);
        }

        try
        {
            return GitHubNames.Branch(value: branch, parameterName: nameof(branch));
        }
        catch (ParameterValidationException exception)
        {
            throw new GitHubInvalidResponseException(message: invalidMessage, innerException: exception);
        }
    }
}
