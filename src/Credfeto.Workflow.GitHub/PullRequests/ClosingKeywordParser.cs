using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Credfeto.Workflow.GitHub.PullRequests;

// Only the short #N form is read, as the approved plan scopes it: the # must follow the keyword's spacing directly, so
// owner/repo#N and issue URLs are not read, even when they name an issue in the same repository
public static partial class ClosingKeywordParser
{
    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;
    private const string NUMBER_GROUP = "number";

    public static IReadOnlyList<int> Parse(string body)
    {
        List<int> issues = [];

        foreach (Match match in ClosingReference().Matches(body))
        {
            if (
                int.TryParse(
                    s: match.Groups[NUMBER_GROUP].ValueSpan,
                    style: NumberStyles.None,
                    provider: CultureInfo.InvariantCulture,
                    out int issue
                )
                && issue > 0
                && !issues.Contains(issue)
            )
            {
                issues.Add(issue);
            }
        }

        return issues;
    }

    // The keyword forms GitHub accepts for closing an issue, any case, with an optional colon before the reference
    [GeneratedRegex(
        pattern: @"(?<![A-Za-z0-9_])(close[sd]?|fix(e[sd])?|resolve[sd]?):?[ \t]+#(?<number>[0-9]+)(?![A-Za-z0-9_])",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    public static partial Regex ClosingReference();
}
