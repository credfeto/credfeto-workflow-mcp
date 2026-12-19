using System.Text.RegularExpressions;

namespace Credfeto.Workflow.GitHub.Comments;

internal static partial class CommentUrls
{
    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;

    // GitHub answers for a comment on a pull request with the pull request URL, so either form is accepted
    [GeneratedRegex(
        pattern: @"^https://[A-Za-z0-9.-]+(:[0-9]+)?/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+/(pull|issues)/(?<number>[0-9]+)#issuecomment-[0-9]+\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    public static partial Regex Html();

    // The API link of the issue or pull request a comment is on; a pull request's comments name it as an issue, and
    // GitHub Enterprise serves the API under a path rather than a host of its own
    [GeneratedRegex(
        pattern: @"^https://[A-Za-z0-9.-]+(:[0-9]+)?(/[A-Za-z0-9_.-]+)*/repos/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+/issues/(?<number>[0-9]+)\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    public static partial Regex Issue();
}
