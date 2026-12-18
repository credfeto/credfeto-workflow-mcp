using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Credfeto.Workflow.GitHub.Checks;

// The details link of a GitHub Actions check run names the workflow run and job behind it. Anything else, including a
// job of another repository, gives no ids, so a check that is not an Actions job of this repository is never handed
// to the run tools as a workflow run
internal static partial class ActionsJobUrl
{
    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;

    public static ActionsJob? Parse(string? detailsUrl, string? repository)
    {
        if (detailsUrl is null)
        {
            return null;
        }

        Match match = UrlPattern().Match(detailsUrl);

        if (
            match.Success
            && StringComparer.OrdinalIgnoreCase.Equals(x: match.Groups["repo"].Value, y: repository)
            && TryParseId(value: match.Groups["run"].Value, out long workflowRunId)
            && TryParseId(value: match.Groups["job"].Value, out long jobId)
        )
        {
            return new(WorkflowRunId: workflowRunId, JobId: jobId);
        }

        return null;
    }

    private static bool TryParseId(string value, out long id)
    {
        return long.TryParse(s: value, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, result: out id)
            && id > 0;
    }

    [GeneratedRegex(
        pattern: @"^https://github\.com/(?<repo>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)/actions/runs/(?<run>[0-9]+)/job/(?<job>[0-9]+)\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex UrlPattern();
}
