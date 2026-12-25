using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Dependabot;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Dependabot;

public sealed class DependabotAlertDismissServiceTests : GitHubClientTestBase
{
    private const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    private const string ALERTS_URL = GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/dependabot/alerts/";
    private const string REASON = "tolerable_risk";
    private const string COMMENT = "Only reachable from test code";
    private const string PACKAGE = "Newtonsoft.Json";

    private const string NOT_FOUND = "the alert was not found, or the caller cannot see it";

    private const string NO_PERMISSION =
        "the caller's token is not allowed to dismiss this alert; it needs write access to Dependabot alerts, or the security_events scope for a classic token";

    private const string ALREADY_DISMISSED = "the alert was already dismissed";
    private const string ALREADY_FIXED = "the alert is fixed, so it was not dismissed";

    private readonly ILeakChecker _leakChecker;

    public DependabotAlertDismissServiceTests()
    {
        this._leakChecker = GetSubstitute<ILeakChecker>();
        this._leakChecker.CheckValue(subject: Arg.Any<LeakSubject>(), value: Arg.Any<string>())
            .Returns((LeakRefusal?)null);
        this._leakChecker.CheckRepositoryReferencesAsync(
                repository: Arg.Any<string>(),
                subject: Arg.Any<LeakSubject>(),
                text: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns((LeakRefusal?)null);
    }

    private static string Alert(int number = 7, string state = "open", string package = "\"" + PACKAGE + "\"")
    {
        return "{\"number\":"
            + number.ToString(CultureInfo.InvariantCulture)
            + ",\"state\":\""
            + state
            + "\",\"dependency\":{\"package\":{\"ecosystem\":\"nuget\",\"name\":"
            + package
            + "},\"manifest_path\":\"src/App/App.csproj\"}"
            + ",\"security_advisory\":{\"ghsa_id\":\"GHSA-5crp-9r3c-p9vr\",\"severity\":\"high\"}}";
    }

    private static Uri AlertUri(int number)
    {
        return new(ALERTS_URL + number.ToString(CultureInfo.InvariantCulture));
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    // Answers every read with an open alert and every dismissal as GitHub does on success
    private static HttpResponseMessage OpenThenDismissed(int index)
    {
        return Responses.Json(Alert(state: index % 2 == 0 ? "open" : "dismissed"));
    }

    private DependabotAlertDismissService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(restClient: rest, leakChecker: this._leakChecker);
    }

    private async Task<DependabotAlertDismissResult> DismissAsync(
        RecordingHttpMessageHandler upstream,
        IReadOnlyList<int>? alerts = null,
        string repository = REPOSITORY,
        string reason = REASON,
        string comment = COMMENT,
        string? package = null
    )
    {
        return await this.CreateService(upstream)
            .DismissAsync(
                repository: repository,
                alerts: alerts ?? [7],
                reason: reason,
                comment: comment,
                package: package,
                cancellationToken: this.CancellationToken()
            );
    }

    private async Task<ParameterValidationException> RejectedWithoutRequestAsync(
        IReadOnlyList<int>? alerts = null,
        string repository = REPOSITORY,
        string reason = REASON,
        string comment = COMMENT
    )
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.DismissAsync(
                upstream: upstream,
                alerts: alerts,
                repository: repository,
                reason: reason,
                comment: comment
            )
        );

        Assert.Empty(upstream.Requests);

        return exception;
    }

    private async Task<DependabotAlertDismissEntry> SingleOutcomeAsync(
        Func<int, HttpResponseMessage> responses,
        string? package = null
    )
    {
        using RecordingHttpMessageHandler upstream = new(responses);

        DependabotAlertDismissResult result = await this.DismissAsync(upstream: upstream, package: package);

        return Assert.Single(result.Alerts);
    }

    [Fact]
    public async Task AnOpenAlertIsReadThenDismissedWithTheReasonAndCommentAsync()
    {
        using RecordingHttpMessageHandler upstream = new(OpenThenDismissed);

        DependabotAlertDismissResult result = await this.DismissAsync(upstream);

        Assert.Equal(expected: REPOSITORY, actual: result.Repository);
        Assert.Equal(
            expected:
            [
                new DependabotAlertDismissEntry(
                    Number: 7,
                    Outcome: DependabotAlertDismissOutcome.Dismissed,
                    Message: null
                ),
            ],
            actual: result.Alerts
        );
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        Assert.Equal(expected: HttpMethod.Get, actual: upstream.Requests[0].Method);
        Assert.Equal(expected: AlertUri(7), actual: upstream.Requests[0].RequestUri);
        Assert.Equal(expected: HttpMethod.Patch, actual: upstream.Requests[1].Method);
        Assert.Equal(expected: AlertUri(7), actual: upstream.Requests[1].RequestUri);
        Assert.Equal(
            expected: "{\"state\":\"dismissed\",\"dismissed_reason\":\"tolerable_risk\",\"dismissed_comment\":\"Only reachable from test code\"}",
            actual: upstream.Requests[1].Body
        );
    }

    [Theory]
    [InlineData("fix_started")]
    [InlineData("inaccurate")]
    [InlineData("no_bandwidth")]
    [InlineData("not_used")]
    [InlineData("tolerable_risk")]
    public async Task EveryReasonGitHubAcceptsIsSentAsync(string reason)
    {
        using RecordingHttpMessageHandler upstream = new(OpenThenDismissed);

        _ = await this.DismissAsync(upstream: upstream, reason: reason);

        Assert.Contains(
            expectedSubstring: "\"dismissed_reason\":\"" + reason + "\"",
            actualString: upstream.Requests[1].Body,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AlertsAreProcessedOneAtATimeInTheOrderGivenAsync()
    {
        using RecordingHttpMessageHandler upstream = new(OpenThenDismissed);

        DependabotAlertDismissResult result = await this.DismissAsync(upstream: upstream, alerts: [9, 3]);

        Assert.Equal(expected: [9, 3], actual: result.Alerts.Select(static alert => alert.Number));
        Assert.Equal(
            expected: [AlertUri(9), AlertUri(9), AlertUri(3), AlertUri(3)],
            actual: upstream.Requests.Select(static request => request.RequestUri)
        );
    }

    [Theory]
    [InlineData("dismissed")]
    [InlineData("auto_dismissed")]
    public async Task AnAlreadyDismissedAlertIsNotDismissedAgainAsync(string state)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Alert(state: state)));

        DependabotAlertDismissResult result = await this.DismissAsync(upstream);

        Assert.Equal(
            expected: new DependabotAlertDismissEntry(
                Number: 7,
                Outcome: DependabotAlertDismissOutcome.AlreadyDismissed,
                Message: ALREADY_DISMISSED
            ),
            actual: Assert.Single(result.Alerts)
        );
        Assert.Equal(expected: HttpMethod.Get, actual: Assert.Single(upstream.Requests).Method);
    }

    [Fact]
    public async Task AFixedAlertIsNotDismissedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Alert(state: "fixed")));

        DependabotAlertDismissResult result = await this.DismissAsync(upstream);

        Assert.Equal(
            expected: new DependabotAlertDismissEntry(
                Number: 7,
                Outcome: DependabotAlertDismissOutcome.AlreadyFixed,
                Message: ALREADY_FIXED
            ),
            actual: Assert.Single(result.Alerts)
        );
        Assert.Equal(expected: HttpMethod.Get, actual: Assert.Single(upstream.Requests).Method);
    }

    [Fact]
    public async Task AnAlertInAnUnknownStateIsFailedWithoutDismissingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Alert(state: "closed")));

        DependabotAlertDismissFailedException exception =
            await Assert.ThrowsAsync<DependabotAlertDismissFailedException>(() => this.DismissAsync(upstream));

        Assert.Equal(
            expected: "could not dismiss the Dependabot alert 7 of credfeto/credfeto-workflow-mcp; it and the alerts listed before it may already be dismissed",
            actual: exception.Message
        );
        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Single(upstream.Requests);
    }

    [Theory]
    [InlineData("Newtonsoft.Json")]
    [InlineData("newtonsoft.json")]
    public async Task AnAlertForThePackageGivenIsDismissedIgnoringCaseAsync(string package)
    {
        DependabotAlertDismissEntry entry = await this.SingleOutcomeAsync(
            responses: OpenThenDismissed,
            package: package
        );

        Assert.Equal(expected: DependabotAlertDismissOutcome.Dismissed, actual: entry.Outcome);
    }

    [Fact]
    public async Task AnEmptyPackageDismissesWhateverThePackageAsync()
    {
        DependabotAlertDismissEntry entry = await this.SingleOutcomeAsync(
            responses: index => Responses.Json(Alert(state: index == 0 ? "open" : "dismissed", package: "\"lodash\"")),
            package: string.Empty
        );

        Assert.Equal(expected: DependabotAlertDismissOutcome.Dismissed, actual: entry.Outcome);
    }

    [Fact]
    public async Task AnAlertForAnotherPackageIsLeftOpenAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Alert(package: "\"lodash\"")));

        DependabotAlertDismissResult result = await this.DismissAsync(upstream: upstream, package: PACKAGE);

        Assert.Equal(
            expected: new DependabotAlertDismissEntry(
                Number: 7,
                Outcome: DependabotAlertDismissOutcome.PackageMismatch,
                Message: "the alert is for the package lodash, so it was not dismissed"
            ),
            actual: Assert.Single(result.Alerts)
        );
        Assert.Equal(expected: HttpMethod.Get, actual: Assert.Single(upstream.Requests).Method);
    }

    [Fact]
    public async Task AnAlertWithoutAPackageNameIsLeftOpenWhenAPackageIsGivenAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Alert(package: "null")));

        DependabotAlertDismissResult result = await this.DismissAsync(upstream: upstream, package: PACKAGE);

        Assert.Equal(
            expected: new DependabotAlertDismissEntry(
                Number: 7,
                Outcome: DependabotAlertDismissOutcome.PackageMismatch,
                Message: "GitHub did not name the package of the alert, so it was not dismissed"
            ),
            actual: Assert.Single(result.Alerts)
        );
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AMissingAlertIsNotFoundAsync()
    {
        DependabotAlertDismissEntry entry = await this.SingleOutcomeAsync(static _ =>
            Responses.Status(HttpStatusCode.NotFound)
        );

        Assert.Equal(
            expected: new DependabotAlertDismissEntry(
                Number: 7,
                Outcome: DependabotAlertDismissOutcome.NotFound,
                Message: NOT_FOUND
            ),
            actual: entry
        );
    }

    [Fact]
    public async Task AForbiddenDismissalIsNoPermissionAsync()
    {
        DependabotAlertDismissEntry entry = await this.SingleOutcomeAsync(index =>
            index == 0
                ? Responses.Json(Alert())
                : Responses.StatusWithJson(
                    statusCode: HttpStatusCode.Forbidden,
                    json: "{\"message\":\"Resource not accessible by integration\"}"
                )
        );

        Assert.Equal(
            expected: new DependabotAlertDismissEntry(
                Number: 7,
                Outcome: DependabotAlertDismissOutcome.NoPermission,
                Message: NO_PERMISSION
            ),
            actual: entry
        );
    }

    [Fact]
    public async Task EachAlertIsReportedOnItsOwnAndTheRestAreStillProcessedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Status(HttpStatusCode.NotFound),
                1 => Responses.StatusWithJson(
                    statusCode: HttpStatusCode.Forbidden,
                    json: "{\"message\":\"Resource not accessible by integration\"}"
                ),
                2 => Responses.Json(Alert(number: 4, state: "fixed")),
                3 => Responses.Json(Alert(number: 5, state: "dismissed")),
                4 => Responses.Json(Alert(number: 6, package: "\"lodash\"")),
                5 => Responses.Json(Alert(number: 8)),
                _ => Responses.Json(Alert(number: 8, state: "dismissed")),
            }
        );

        DependabotAlertDismissResult result = await this.DismissAsync(
            upstream: upstream,
            alerts: [2, 3, 4, 5, 6, 8],
            package: PACKAGE
        );

        Assert.Equal(
            expected:
            [
                new DependabotAlertDismissEntry(
                    Number: 2,
                    Outcome: DependabotAlertDismissOutcome.NotFound,
                    Message: NOT_FOUND
                ),
                new DependabotAlertDismissEntry(
                    Number: 3,
                    Outcome: DependabotAlertDismissOutcome.NoPermission,
                    Message: NO_PERMISSION
                ),
                new DependabotAlertDismissEntry(
                    Number: 4,
                    Outcome: DependabotAlertDismissOutcome.AlreadyFixed,
                    Message: ALREADY_FIXED
                ),
                new DependabotAlertDismissEntry(
                    Number: 5,
                    Outcome: DependabotAlertDismissOutcome.AlreadyDismissed,
                    Message: ALREADY_DISMISSED
                ),
                new DependabotAlertDismissEntry(
                    Number: 6,
                    Outcome: DependabotAlertDismissOutcome.PackageMismatch,
                    Message: "the alert is for the package lodash, so it was not dismissed"
                ),
                new DependabotAlertDismissEntry(
                    Number: 8,
                    Outcome: DependabotAlertDismissOutcome.Dismissed,
                    Message: null
                ),
            ],
            actual: result.Alerts
        );
        Assert.Equal(expected: 7, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task AnyOtherHttpFailureStopsTheCallAtThatAlertAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static index =>
            index switch
            {
                0 => Responses.Json(Alert(number: 3)),
                1 => Responses.Json(Alert(number: 3, state: "dismissed")),
                2 => Responses.Status(HttpStatusCode.InternalServerError),
                _ => Unexpected(index),
            }
        );

        DependabotAlertDismissFailedException exception =
            await Assert.ThrowsAsync<DependabotAlertDismissFailedException>(() =>
                this.DismissAsync(upstream: upstream, alerts: [3, 9, 11])
            );

        Assert.Equal(
            expected: "could not dismiss the Dependabot alert 9 of credfeto/credfeto-workflow-mcp; it and the alerts listed before it may already be dismissed",
            actual: exception.Message
        );
        HttpRequestException inner = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(expected: HttpStatusCode.InternalServerError, actual: inner.StatusCode);
        Assert.Equal(expected: 3, actual: upstream.Requests.Count);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("fixed")]
    public async Task ADismissalGitHubDoesNotReportAsDismissedIsFailedAsync(string state)
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            Responses.Json(Alert(state: index == 0 ? "open" : state))
        );

        DependabotAlertDismissFailedException exception =
            await Assert.ThrowsAsync<DependabotAlertDismissFailedException>(() => this.DismissAsync(upstream));

        GitHubInvalidResponseException inner = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Equal(expected: "GitHub did not report the alert as dismissed", actual: inner.Message);
    }

    [Theory]
    [InlineData("<html></html>")]
    [InlineData("null")]
    public async Task AnUnreadableAlertIsFailedAsync(string body)
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            body[0] == '<' ? Responses.Html(body) : Responses.Json(body)
        );

        DependabotAlertDismissFailedException exception =
            await Assert.ThrowsAsync<DependabotAlertDismissFailedException>(() => this.DismissAsync(upstream));

        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ACommentRefusedByTheLeakCheckIsRefusedWithoutRequestAsync()
    {
        this._leakChecker.CheckValue(subject: LeakSubject.TEXT, value: COMMENT)
            .Returns(new LeakRefusal(Subject: LeakSubject.TEXT, Rule: LeakRule.TOKEN, LineNumber: 1));
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        DependabotAlertDismissRefusedException exception =
            await Assert.ThrowsAsync<DependabotAlertDismissRefusedException>(() => this.DismissAsync(upstream));

        Assert.Equal(expected: "comment refused: token", actual: exception.Message);
        Assert.Equal(expected: "comment", actual: exception.Subject);
        Assert.Equal(expected: "token", actual: exception.Rule);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task ACommentNamingAPrivateRepositoryIsRefusedWithoutRequestAsync()
    {
        this._leakChecker.CheckRepositoryReferencesAsync(
                repository: REPOSITORY,
                subject: LeakSubject.TEXT,
                text: COMMENT,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(new LeakRefusal(Subject: LeakSubject.TEXT, Rule: LeakRule.PRIVATE_REPOSITORY, LineNumber: 1));
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        DependabotAlertDismissRefusedException exception =
            await Assert.ThrowsAsync<DependabotAlertDismissRefusedException>(() => this.DismissAsync(upstream));

        Assert.Equal(expected: "comment refused: private repository", actual: exception.Message);
        Assert.Empty(upstream.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("credfeto")]
    [InlineData("credfeto/credfeto-workflow-mcp/extra")]
    [InlineData("credfeto/bad name")]
    public async Task InvalidRepositoryIsRejectedWithoutRequestAsync(string repository)
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(repository: repository);

        Assert.Equal(expected: "repository", actual: exception.ParameterName);
    }

    [Fact]
    public async Task NoAlertsIsRejectedWithoutRequestAsync()
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(alerts: []);

        Assert.Equal(expected: "alerts", actual: exception.ParameterName);
        Assert.Equal(expected: "it must name from 1 to 50 alerts", actual: exception.Rule);
    }

    [Fact]
    public async Task MissingAlertsAreRejectedWithoutRequestAsync()
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(async () =>
            await this.CreateService(upstream)
                .DismissAsync(
                    repository: REPOSITORY,
                    alerts: null!,
                    reason: REASON,
                    comment: COMMENT,
                    package: null,
                    cancellationToken: this.CancellationToken()
                )
        );

        Assert.Equal(expected: "it must name from 1 to 50 alerts", actual: exception.Rule);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task FiftyAlertsAreAcceptedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(OpenThenDismissed);

        DependabotAlertDismissResult result = await this.DismissAsync(
            upstream: upstream,
            alerts: [.. Enumerable.Range(start: 1, count: DependabotAlertDismissArguments.MAX_ALERTS)]
        );

        Assert.Equal(expected: 50, actual: result.Alerts.Count);
    }

    [Fact]
    public async Task MoreThanFiftyAlertsAreRejectedWithoutRequestAsync()
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(
            alerts: [.. Enumerable.Range(start: 1, count: 51)]
        );

        Assert.Equal(expected: "it must name from 1 to 50 alerts", actual: exception.Rule);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AnAlertNumberThatIsNotAboveZeroIsRejectedWithoutRequestAsync(int number)
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(alerts: [3, number]);

        Assert.Equal(expected: "alerts", actual: exception.ParameterName);
        Assert.Equal(expected: "every alert number must be above 0", actual: exception.Rule);
    }

    [Fact]
    public async Task ARepeatedAlertIsRejectedWithoutRequestAsync()
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(alerts: [3, 5, 3]);

        Assert.Equal(expected: "alerts", actual: exception.ParameterName);
        Assert.Equal(expected: "every alert must be named only once", actual: exception.Rule);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Tolerable_Risk")]
    [InlineData("false_positive")]
    [InlineData("tolerable_risk ")]
    public async Task InvalidReasonIsRejectedWithoutRequestAsync(string reason)
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(reason: reason);

        Assert.Equal(expected: "reason", actual: exception.ParameterName);
        Assert.Equal(
            expected: "it must be fix_started, inaccurate, no_bandwidth, not_used or tolerable_risk",
            actual: exception.Rule
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("line one\nline two")]
    [InlineData("tab\tseparated")]
    public async Task InvalidCommentIsRejectedWithoutRequestAsync(string comment)
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(comment: comment);

        Assert.Equal(expected: "comment", actual: exception.ParameterName);
        Assert.Equal(
            expected: "it must be visible text of at most 280 characters, with no control characters",
            actual: exception.Rule
        );
    }

    [Fact]
    public async Task ACommentOfMoreThan280CharactersIsRejectedWithoutRequestAsync()
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(
            comment: new string(c: 'a', count: 281)
        );

        Assert.Equal(expected: "comment", actual: exception.ParameterName);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("\U0001F600")]
    public async Task ACommentOf280CharactersIsAcceptedAsync(string character)
    {
        string comment = string.Concat(Enumerable.Repeat(element: character, count: 280));
        using RecordingHttpMessageHandler upstream = new(OpenThenDismissed);

        DependabotAlertDismissResult result = await this.DismissAsync(upstream: upstream, comment: comment);

        Assert.Equal(expected: DependabotAlertDismissOutcome.Dismissed, actual: Assert.Single(result.Alerts).Outcome);
    }

    [Fact]
    public async Task ACommentOf281CharactersCountedAsCodePointsIsRejectedWithoutRequestAsync()
    {
        ParameterValidationException exception = await this.RejectedWithoutRequestAsync(
            comment: string.Concat(Enumerable.Repeat(element: "\U0001F600", count: 281))
        );

        Assert.Equal(expected: "comment", actual: exception.ParameterName);
    }
}
