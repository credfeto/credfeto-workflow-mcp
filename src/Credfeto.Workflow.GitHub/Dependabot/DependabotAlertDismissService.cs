using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Leaks;

namespace Credfeto.Workflow.GitHub.Dependabot;

public sealed class DependabotAlertDismissService : IDependabotAlertDismissService
{
    private const string OPEN = "open";
    private const string DISMISSED = "dismissed";
    private const string SUBJECT = "comment";

    private const string NO_PERMISSION_MESSAGE =
        "the caller's token is not allowed to dismiss this alert; it needs write access to Dependabot alerts, or the security_events scope for a classic token";

    private readonly ILeakChecker _leakChecker;
    private readonly IGitHubRestClient _restClient;

    public DependabotAlertDismissService(IGitHubRestClient restClient, ILeakChecker leakChecker)
    {
        this._restClient = restClient;
        this._leakChecker = leakChecker;
    }

    public ValueTask<DependabotAlertDismissResult> DismissAsync(
        string repository,
        IReadOnlyList<int> alerts,
        string reason,
        string comment,
        string? package,
        CancellationToken cancellationToken
    )
    {
        // Every argument is validated before the first GitHub call, so invalid input never costs one and is reported
        // as such rather than as a GitHub failure
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        IReadOnlyList<int> validAlerts = DependabotAlertDismissArguments.Alerts(
            value: alerts,
            parameterName: nameof(alerts)
        );
        string validReason = DependabotAlertDismissArguments.Reason(value: reason, parameterName: nameof(reason));
        string validComment = DependabotAlertDismissArguments.Comment(value: comment, parameterName: nameof(comment));

        return this.CheckAndDismissAsync(
            validRepository: validRepository,
            validAlerts: validAlerts,
            request: new(State: DISMISSED, DismissedReason: validReason, DismissedComment: validComment),
            validPackage: DependabotAlertDismissArguments.Package(package),
            cancellationToken: cancellationToken
        );
    }

    // The comment is checked before any alert is read, so a comment that would be refused never costs a GitHub call
    private async ValueTask<DependabotAlertDismissResult> CheckAndDismissAsync(
        string validRepository,
        IReadOnlyList<int> validAlerts,
        DependabotAlertDismissRequest request,
        string? validPackage,
        CancellationToken cancellationToken
    )
    {
        LeakRefusal? refusal = this._leakChecker.CheckValue(subject: LeakSubject.TEXT, value: request.DismissedComment)
            ?? await this._leakChecker.CheckRepositoryReferencesAsync(
                repository: validRepository,
                subject: LeakSubject.TEXT,
                text: request.DismissedComment,
                cancellationToken: cancellationToken
            );

        if (refusal is not null)
        {
            // The refused text is never echoed back: only the subject and the rule are reported
            string rule = LeakRuleNames.Name(refusal.Rule);

            throw new DependabotAlertDismissRefusedException($"{SUBJECT} refused: {rule}")
            {
                Subject = SUBJECT,
                Rule = rule,
            };
        }

        List<DependabotAlertDismissEntry> entries = [];

        // One at a time and in the caller's order, so a failure part way through leaves the alerts before it
        // processed and the alerts after it untouched
        foreach (int number in validAlerts)
        {
            DependabotAlertDismissEntry entry = await this.DismissAlertAsync(
                validRepository: validRepository,
                number: number,
                request: request,
                validPackage: validPackage,
                cancellationToken: cancellationToken
            );

            entries.Add(entry);
        }

        return new(Repository: validRepository, Alerts: entries);
    }

    private async ValueTask<DependabotAlertDismissEntry> DismissAlertAsync(
        string validRepository,
        int number,
        DependabotAlertDismissRequest request,
        string? validPackage,
        CancellationToken cancellationToken
    )
    {
        string alertUri = string.Create(
            provider: CultureInfo.InvariantCulture,
            $"repos/{validRepository}/dependabot/alerts/{number}"
        );

        try
        {
            DependabotAlertResponse alert = await this._restClient.GetAsync(
                relativeUri: alertUri,
                responseTypeInfo: GitHubJsonContext.Default.DependabotAlertResponse,
                cancellationToken: cancellationToken
            );

            if (NotOpen(number: number, alert: alert) is { } notOpen)
            {
                return notOpen;
            }

            if (PackageMismatch(number: number, alert: alert, validPackage: validPackage) is { } mismatch)
            {
                return mismatch;
            }

            DependabotAlertResponse dismissed = await this._restClient.PatchAsync(
                relativeUri: alertUri,
                body: request,
                requestTypeInfo: GitHubJsonContext.Default.DependabotAlertDismissRequest,
                responseTypeInfo: GitHubJsonContext.Default.DependabotAlertResponse,
                cancellationToken: cancellationToken
            );

            return StringComparer.Ordinal.Equals(x: dismissed.State, y: DISMISSED)
                ? new(Number: number, Outcome: DependabotAlertDismissOutcome.Dismissed, Message: null)
                : throw new GitHubInvalidResponseException("GitHub did not report the alert as dismissed");
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return new(
                Number: number,
                Outcome: DependabotAlertDismissOutcome.NotFound,
                Message: "the alert was not found, or the caller cannot see it"
            );
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Forbidden)
        {
            return new(
                Number: number,
                Outcome: DependabotAlertDismissOutcome.NoPermission,
                Message: NO_PERMISSION_MESSAGE
            );
        }
        catch (Exception exception) when (exception is GitHubInvalidResponseException or HttpRequestException)
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new DependabotAlertDismissFailedException(
                message: $"could not dismiss the Dependabot alert {number.ToString(CultureInfo.InvariantCulture)} of {validRepository}; it and the alerts listed before it may already be dismissed",
                innerException: exception
            );
        }
    }

    private static DependabotAlertDismissEntry? NotOpen(int number, DependabotAlertResponse alert)
    {
        return alert.State switch
        {
            OPEN => null,
            DISMISSED or "auto_dismissed" => new(
                Number: number,
                Outcome: DependabotAlertDismissOutcome.AlreadyDismissed,
                Message: "the alert was already dismissed"
            ),
            "fixed" => new(
                Number: number,
                Outcome: DependabotAlertDismissOutcome.AlreadyFixed,
                Message: "the alert is fixed, so it was not dismissed"
            ),
            _ => throw new GitHubInvalidResponseException("GitHub returned an alert in an unknown state"),
        };
    }

    // Package names are compared ignoring case because ecosystems such as NuGet treat them that way
    private static DependabotAlertDismissEntry? PackageMismatch(
        int number,
        DependabotAlertResponse alert,
        string? validPackage
    )
    {
        return (validPackage, alert.Dependency?.Package?.Name) switch
        {
            (null, _) => null,
            (_, null) => Mismatch(
                number: number,
                message: "GitHub did not name the package of the alert, so it was not dismissed"
            ),
            ({ } wanted, { } name) when StringComparer.OrdinalIgnoreCase.Equals(x: name, y: wanted) => null,
            (_, { } name) => Mismatch(
                number: number,
                message: $"the alert is for the package {name}, so it was not dismissed"
            ),
        };
    }

    private static DependabotAlertDismissEntry Mismatch(int number, string message)
    {
        return new(Number: number, Outcome: DependabotAlertDismissOutcome.PackageMismatch, Message: message);
    }
}
