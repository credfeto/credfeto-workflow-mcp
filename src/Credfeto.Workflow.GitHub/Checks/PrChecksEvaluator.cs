using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Checks;

internal static class PrChecksEvaluator
{
    private const string CONCLUSION_SUCCESS = "success";
    private const string CONCLUSION_SKIPPED = "skipped";
    private const string CONCLUSION_NEUTRAL = "neutral";
    private const string CONCLUSION_CANCELLED = "cancelled";

    private const string STATE_SUCCESS = "success";
    private const string STATE_PENDING = "pending";

    // The check run statuses GitHub uses for a run that has not finished
    private static readonly string[] RunningStatuses = ["queued", "in_progress", "waiting", "pending", "requested"];

    public static PrChecksResponse Evaluate(
        string repository,
        string sha,
        IReadOnlyList<RequiredCheck> required,
        IReadOnlyList<CheckRunResponse?> runs,
        IReadOnlyList<CommitStatusResponse?> statuses,
        bool all
    )
    {
        IReadOnlyList<PrCheckEntry> entries = [.. runs.Select(ToEntry).Concat(statuses.Select(ToEntry))];
        IReadOnlyList<PrCheckEntry> latest = Latest(entries);

        IReadOnlyList<PrCheckResult> checks =
        [
            .. Requirements(required: required, latest: latest, all: all)
                .Select(requirement => Judge(requirement: requirement, latest: latest, repository: repository))
                .OrderBy(keySelector: check => check.Name, comparer: StringComparer.Ordinal),
        ];

        return new(
            Repo: repository,
            Sha: sha,
            Verdict: Overall(hasEntries: entries.Count != 0, checks: checks),
            Passed: Count(checks: checks, verdict: PrChecksVerdict.Passed),
            Failed: Count(checks: checks, verdict: PrChecksVerdict.Failed),
            Pending: Count(checks: checks, verdict: PrChecksVerdict.Pending),
            NotReported: checks.Count(check => !check.Reported),
            RunningCheckRuns: runs.Count(IsRunning),
            Checks: checks
        );
    }

    // The first required check, by name, that nothing reported in any state, finished or not
    public static RequiredCheck? FirstNeverRan(
        IReadOnlyList<RequiredCheck> required,
        IReadOnlyList<CheckRunResponse?> runs,
        IReadOnlyList<CommitStatusResponse?> statuses
    )
    {
        IReadOnlyList<PrCheckEntry> entries = [.. runs.Select(ToEntry).Concat(statuses.Select(ToEntry))];

        return required
            .Where(requirement => !entries.Any(entry => Reports(entry: entry, requirement: requirement)))
            .OrderBy(keySelector: requirement => requirement.Name, comparer: StringComparer.Ordinal)
            .ThenBy(requirement => requirement.AppId)
            .FirstOrDefault();
    }

    public static PrChecksVerdict RunVerdict(string? conclusion)
    {
        return conclusion switch
        {
            null or "" => PrChecksVerdict.Pending,
            CONCLUSION_SUCCESS or CONCLUSION_SKIPPED or CONCLUSION_NEUTRAL => PrChecksVerdict.Passed,
            _ => PrChecksVerdict.Failed,
        };
    }

    // A skipped run must not hide the failure or cancellation it follows, as a job skipped in a cancelled run is no pass
    public static bool KeepsOlder(string? older, string? newer)
    {
        return StringComparer.Ordinal.Equals(x: newer, y: CONCLUSION_SKIPPED)
            && !StringComparer.Ordinal.Equals(x: older, y: CONCLUSION_SKIPPED);
    }

    // A check pinned to an app is only reported by that app's runs, but a status of the same name reports it in any state
    private static bool Reports(PrCheckEntry entry, RequiredCheck requirement)
    {
        return StringComparer.Ordinal.Equals(x: entry.Name, y: requirement.Name)
            && (entry.IsStatus || requirement.AppId is null || entry.AppId == requirement.AppId);
    }

    // Every run is counted, not only the newest of each name, as a push-triggered run can be running beside another
    private static bool IsRunning(CheckRunResponse? run)
    {
        return run is { Status: { } status }
            && string.IsNullOrEmpty(run.Conclusion)
            && RunningStatuses.Contains(value: status, comparer: StringComparer.Ordinal);
    }

    private static PrCheckEntry ToEntry(CheckRunResponse? run)
    {
        if (run is null)
        {
            throw new GitHubInvalidResponseException("GitHub returned an empty check run");
        }

        return new(
            Name: ValidName(name: run.Name, kind: "check run"),
            AppId: run.App?.Id,
            IsStatus: false,
            Id: ValidId(id: run.Id, kind: "check run"),
            Status: run.Status,
            Conclusion: run.Conclusion,
            Verdict: RunVerdict(run.Conclusion),
            CompletedAt: run.CompletedAt,
            IsRunning: IsRunning(run),
            DetailsUrl: run.DetailsUrl
        );
    }

    private static PrCheckEntry ToEntry(CommitStatusResponse? status)
    {
        if (status is null)
        {
            throw new GitHubInvalidResponseException("GitHub returned an empty commit status");
        }

        return new(
            Name: ValidName(name: status.Context, kind: "commit status"),
            AppId: null,
            IsStatus: true,
            Id: ValidId(id: status.Id, kind: "commit status"),
            Status: null,
            Conclusion: null,
            Verdict: StatusVerdict(status.State),
            CompletedAt: status.UpdatedAt,
            IsRunning: false,
            DetailsUrl: null
        );
    }

    private static string ValidName(string? name, string kind)
    {
        return string.IsNullOrEmpty(name)
            ? throw new GitHubInvalidResponseException($"GitHub returned a {kind} without a name")
            : name;
    }

    private static long ValidId(long? id, string kind)
    {
        return id ?? throw new GitHubInvalidResponseException($"GitHub returned a {kind} without an id");
    }

    private static PrChecksVerdict StatusVerdict(string? state)
    {
        return state switch
        {
            STATE_SUCCESS => PrChecksVerdict.Passed,
            STATE_PENDING => PrChecksVerdict.Pending,
            _ => PrChecksVerdict.Failed,
        };
    }

    // Only the newest report from each source counts, so a re-run replaces the run it repeats
    private static IReadOnlyList<PrCheckEntry> Latest(IReadOnlyList<PrCheckEntry> entries)
    {
        return
        [
            .. entries
                .GroupBy(entry => (entry.Name, entry.AppId, entry.IsStatus))
                .Select(group => Replaced(newest: group.OrderBy(entry => entry.Id).Aggregate(Newer), group: group)),
        ];
    }

    private static PrCheckEntry Newer(PrCheckEntry current, PrCheckEntry next)
    {
        return KeepsOlder(older: current.Conclusion, newer: next.Conclusion) ? current : next;
    }

    // A run cancelled by a concurrency group has not failed while the run that replaced it is still going
    private static PrCheckEntry Replaced(PrCheckEntry newest, IEnumerable<PrCheckEntry> group)
    {
        return IsConclusion(entry: newest, conclusion: CONCLUSION_CANCELLED) && group.Any(entry => entry.IsRunning)
            ? newest with
            {
                Verdict = PrChecksVerdict.Pending,
            }
            : newest;
    }

    private static bool IsConclusion(PrCheckEntry entry, string conclusion)
    {
        return StringComparer.Ordinal.Equals(x: entry.Conclusion, y: conclusion);
    }

    private static IEnumerable<Requirement> Requirements(
        IReadOnlyList<RequiredCheck> required,
        IReadOnlyList<PrCheckEntry> latest,
        bool all
    )
    {
        IEnumerable<string> seen = latest.Select(entry => entry.Name).Distinct(StringComparer.Ordinal);

        if (all)
        {
            HashSet<string> requiredNames = new(
                collection: required.Select(check => check.Name),
                comparer: StringComparer.Ordinal
            );

            return required.Select(IsRequired).Concat(seen.Where(name => !requiredNames.Contains(name)).Select(ByName));
        }

        // With nothing required every check that reported is judged, so an unprotected branch still gets a verdict
        return required.Count != 0 ? required.Select(IsRequired) : seen.Select(ByName);
    }

    private static Requirement IsRequired(RequiredCheck check)
    {
        return new(Check: check, Required: true);
    }

    private static Requirement ByName(string name)
    {
        return new(Check: new(Name: name, AppId: null), Required: false);
    }

    private static PrCheckResult Judge(Requirement requirement, IReadOnlyList<PrCheckEntry> latest, string repository)
    {
        RequiredCheck check = requirement.Check;
        string baseName = UpstreamText.ReplaceLineBreaking(check.Name);
        string name = check.AppId is { } appId ? $"{baseName} (app {appId})" : baseName;

        PrCheckEntry? worst = latest
            .Where(entry => Satisfies(entry: entry, requirement: check))
            .OrderByDescending(entry => Severity(entry.Verdict))
            .ThenByDescending(entry => entry.Id)
            .FirstOrDefault();

        if (worst is null)
        {
            return new(
                Name: name,
                Verdict: PrChecksVerdict.Pending,
                CompletedAt: null,
                RunId: null,
                Required: requirement.Required,
                Reported: false,
                Kind: null
            );
        }

        // A check still running has no outcome yet, so it keeps no completion time, run id or workflow job
        bool finished = worst.Verdict != PrChecksVerdict.Pending;
        ActionsJob? job = finished ? ActionsJobUrl.Parse(detailsUrl: worst.DetailsUrl, repository: repository) : null;

        return new(
            Name: name,
            Verdict: worst.Verdict,
            CompletedAt: finished ? worst.CompletedAt : null,
            RunId: finished ? worst.Id : null,
            Required: requirement.Required,
            Reported: true,
            Kind: worst.IsStatus ? PrCheckKind.Status : PrCheckKind.CheckRun,
            WorkflowRunId: job?.WorkflowRunId,
            JobId: job?.JobId,
            AppId: worst.AppId,
            Status: worst.Status is null ? null : UpstreamText.ReplaceLineBreaking(worst.Status)
        );
    }

    // A check pinned to an app is only met by that app's runs, but a failing status of the same name still blocks it
    private static bool Satisfies(PrCheckEntry entry, RequiredCheck requirement)
    {
        if (!StringComparer.Ordinal.Equals(x: entry.Name, y: requirement.Name))
        {
            return false;
        }

        if (requirement.AppId is null)
        {
            return true;
        }

        return entry.IsStatus ? entry.Verdict == PrChecksVerdict.Failed : entry.AppId == requirement.AppId;
    }

    private static int Severity(PrChecksVerdict verdict)
    {
        return verdict switch
        {
            PrChecksVerdict.Failed => 2,
            PrChecksVerdict.Pending => 1,
            _ => 0,
        };
    }

    private static PrChecksVerdict Overall(bool hasEntries, IReadOnlyList<PrCheckResult> checks)
    {
        if (!hasEntries)
        {
            return PrChecksVerdict.NoChecks;
        }

        if (checks.Any(check => check.Verdict == PrChecksVerdict.Failed))
        {
            return PrChecksVerdict.Failed;
        }

        return checks.Any(check => check.Verdict == PrChecksVerdict.Pending)
            ? PrChecksVerdict.Pending
            : PrChecksVerdict.Passed;
    }

    private static int Count(IReadOnlyList<PrCheckResult> checks, PrChecksVerdict verdict)
    {
        return checks.Count(check => check.Verdict == verdict);
    }
}
