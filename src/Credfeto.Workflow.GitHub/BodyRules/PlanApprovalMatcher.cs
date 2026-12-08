using System;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Credfeto.Workflow.GitHub.BodyRules;

// Stricter than ApprovalKeywordMatcher: a keyword only approves a plan when it is written as plain prose
public static partial class PlanApprovalMatcher
{
    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;

    public static bool IsApproval(string body)
    {
        Fence? openFence = null;

        foreach (string rawLine in body.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');

            Match fenceMatch = FenceLine().Match(line);

            if (openFence is { } fence)
            {
                if (fenceMatch.Success && fence.IsClosedBy(fenceMatch))
                {
                    openFence = null;
                }

                continue;
            }

            if (fenceMatch.Success)
            {
                openFence = new Fence(fenceMatch.Groups["fence"].Value);

                continue;
            }

            if (IsApprovalLine(line))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsApprovalLine(string line)
    {
        // Quoting a human's own words never approves on the quoter's behalf, and an indented line is Markdown code
        if (QuoteLine().IsMatch(line) || IndentedCodeLine().IsMatch(line))
        {
            return false;
        }

        // Text inside an inline code span is code, not prose, so it is removed before looking for the keyword
        string prose = InlineCode().Replace(input: line, replacement: " ");

        if (!Keyword().IsMatch(prose))
        {
            return false;
        }

        // A question or a negation anywhere on the line makes the keyword conditional rather than an approval
        return !line.Contains(value: '?', comparisonType: StringComparison.Ordinal) && !Negation().IsMatch(line);
    }

    // A deeper indent or a tab before > is Markdown code rather than a quote, so only up to three spaces qualify
    [GeneratedRegex(
        pattern: "^ {0,3}>",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex QuoteLine();

    [GeneratedRegex(
        pattern: "^( {4}|\\t)",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex IndentedCodeLine();

    [GeneratedRegex(
        pattern: "^ {0,3}(?<fence>`{3,}|~{3,})(?<rest>.*)$",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex FenceLine();

    [GeneratedRegex(
        pattern: "(?<ticks>`+).*?\\k<ticks>",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex InlineCode();

    // Underscores with only a word boundary beyond them are Markdown emphasis, which renders as the bare keyword
    [GeneratedRegex(
        pattern: "(^|[^A-Za-z0-9_])_*(approved|lgtm)_*([^A-Za-z0-9_]|$)",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex Keyword();

    [GeneratedRegex(
        pattern: "\\b(not|no|never|cannot|pending|awaiting|until|unless|once|if|yet|almost|nearly|partially)\\b|n['\\u2019]t\\b",
        options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex Negation();

    [DebuggerDisplay("{Marker}")]
    private readonly record struct Fence(string Marker)
    {
        // A fence closes on a line of the same character at least as long, with nothing but whitespace after it
        public bool IsClosedBy(Match closing)
        {
            string marker = closing.Groups["fence"].Value;

            return marker[0] == this.Marker[0]
                && marker.Length >= this.Marker.Length
                && string.IsNullOrWhiteSpace(closing.Groups["rest"].Value);
        }
    }
}
