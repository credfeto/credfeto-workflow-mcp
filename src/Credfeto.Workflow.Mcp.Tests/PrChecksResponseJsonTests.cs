using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class PrChecksResponseJsonTests : TestBase
{
    private const string SHA = "0123456789abcdef0123456789abcdef01234567";
    private const string COMPLETED_AT = "2026-01-01T00:00:00Z";

    private const string JSON =
        "{\"repo\":\"credfeto/credfeto-workflow-mcp\",\"sha\":\""
        + SHA
        + "\",\"verdict\":\"Pending\",\"passed\":0,\"failed\":0,\"pending\":2,\"notReported\":1,\"runningCheckRuns\":1,\"checks\":["
        + "{\"name\":\"build\",\"verdict\":\"Pending\",\"required\":true,\"reported\":true,\"kind\":\"CheckRun\"},"
        + "{\"name\":\"ci/legacy\",\"verdict\":\"Pending\",\"required\":false,\"reported\":true,\"kind\":\"Status\"},"
        + "{\"name\":\"deploy\",\"verdict\":\"Pending\",\"required\":true,\"reported\":false}]}";

    [Fact]
    public static void AResponseSerialisesWithEachCheckReportedAndKind()
    {
        PrChecksResponse response = new(
            Repo: "credfeto/credfeto-workflow-mcp",
            Sha: SHA,
            Verdict: PrChecksVerdict.Pending,
            Passed: 0,
            Failed: 0,
            Pending: 2,
            NotReported: 1,
            RunningCheckRuns: 1,
            Checks:
            [
                Check(name: "build", required: true, reported: true, kind: PrCheckKind.CheckRun),
                Check(name: "ci/legacy", required: false, reported: true, kind: PrCheckKind.Status),
                Check(name: "deploy", required: true, reported: false, kind: null),
            ]
        );

        Assert.Equal(
            expected: JSON,
            actual: JsonSerializer.Serialize(value: response, jsonTypeInfo: AppJsonContext.Default.PrChecksResponse)
        );
    }

    [Fact]
    public static void AFinishedActionsCheckRunSerialisesItsWorkflowRunJobAppAndStatusWhileAStatusHasNone()
    {
        PrChecksResponse response = new(
            Repo: "credfeto/credfeto-workflow-mcp",
            Sha: SHA,
            Verdict: PrChecksVerdict.Failed,
            Passed: 1,
            Failed: 1,
            Pending: 0,
            NotReported: 0,
            RunningCheckRuns: 0,
            Checks:
            [
                new(
                    Name: "build",
                    Verdict: PrChecksVerdict.Passed,
                    CompletedAt: COMPLETED_AT,
                    RunId: 41,
                    Required: true,
                    Reported: true,
                    Kind: PrCheckKind.CheckRun,
                    WorkflowRunId: 9876543210,
                    JobId: 1234567890,
                    AppId: 15368,
                    Status: "completed"
                ),
                new(
                    Name: "ci/legacy",
                    Verdict: PrChecksVerdict.Failed,
                    CompletedAt: COMPLETED_AT,
                    RunId: 42,
                    Required: false,
                    Reported: true,
                    Kind: PrCheckKind.Status
                ),
            ]
        );

        Assert.Equal(
            expected: "{\"repo\":\"credfeto/credfeto-workflow-mcp\",\"sha\":\""
                + SHA
                + "\",\"verdict\":\"Failed\",\"passed\":1,\"failed\":1,\"pending\":0,\"notReported\":0,\"runningCheckRuns\":0,\"checks\":["
                + "{\"name\":\"build\",\"verdict\":\"Passed\",\"completedAt\":\""
                + COMPLETED_AT
                + "\",\"runId\":41,\"required\":true,\"reported\":true,\"kind\":\"CheckRun\",\"workflowRunId\":9876543210,\"jobId\":1234567890,\"appId\":15368,\"status\":\"completed\"},"
                + "{\"name\":\"ci/legacy\",\"verdict\":\"Failed\",\"completedAt\":\""
                + COMPLETED_AT
                + "\",\"runId\":42,\"required\":false,\"reported\":true,\"kind\":\"Status\"}]}",
            actual: JsonSerializer.Serialize(value: response, jsonTypeInfo: AppJsonContext.Default.PrChecksResponse)
        );
    }

    [Fact]
    public static void AJudgedResultSerialisesAsPrChecksOutputWithoutATypeDiscriminator()
    {
        IPrChecksOutput response = new PrChecksResponse(
            Repo: "credfeto/credfeto-workflow-mcp",
            Sha: SHA,
            Verdict: PrChecksVerdict.Pending,
            Passed: 0,
            Failed: 0,
            Pending: 2,
            NotReported: 1,
            RunningCheckRuns: 1,
            Checks:
            [
                Check(name: "build", required: true, reported: true, kind: PrCheckKind.CheckRun),
                Check(name: "ci/legacy", required: false, reported: true, kind: PrCheckKind.Status),
                Check(name: "deploy", required: true, reported: false, kind: null),
            ]
        );

        Assert.Equal(
            expected: JSON,
            actual: JsonSerializer.Serialize(value: response, jsonTypeInfo: AppJsonContext.Default.IPrChecksOutput)
        );
    }

    [Fact]
    public static void ARequiredOnlyResultSerialisesAsPrChecksOutputWithOnlyTheRepoBranchAndChecks()
    {
        IPrChecksOutput response = new BranchRequiredChecksResponse(
            Repo: "credfeto/credfeto-workflow-mcp",
            Branch: "main",
            Checks: ["build", "lint"]
        );

        Assert.Equal(
            expected: "{\"repo\":\"credfeto/credfeto-workflow-mcp\",\"branch\":\"main\",\"checks\":[\"build\",\"lint\"]}",
            actual: JsonSerializer.Serialize(value: response, jsonTypeInfo: AppJsonContext.Default.IPrChecksOutput)
        );
    }

    [Fact]
    public static void ARequiredOnlyResultForABranchThatRequiresNothingSerialisesAnEmptyChecksList()
    {
        IPrChecksOutput response = new BranchRequiredChecksResponse(
            Repo: "credfeto/credfeto-workflow-mcp",
            Branch: "main",
            Checks: []
        );

        Assert.Equal(
            expected: "{\"repo\":\"credfeto/credfeto-workflow-mcp\",\"branch\":\"main\",\"checks\":[]}",
            actual: JsonSerializer.Serialize(value: response, jsonTypeInfo: AppJsonContext.Default.IPrChecksOutput)
        );
    }

    private static PrCheckResult Check(string name, bool required, bool reported, PrCheckKind? kind)
    {
        return new(
            Name: name,
            Verdict: PrChecksVerdict.Pending,
            CompletedAt: null,
            RunId: null,
            Required: required,
            Reported: reported,
            Kind: kind
        );
    }
}
