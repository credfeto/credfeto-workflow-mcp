using System;
using System.Text.Json;
using Credfeto.Workflow.Data.Models.Json;
using Credfeto.Workflow.Data.Models.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.Mcp.Tests;

public sealed class RepoInvitationJsonTests : TestBase
{
    [Fact]
    public static void AListHoldsEveryInvitationField()
    {
        RepoInvitationListResponse response = new(
            Owner: "credfeto",
            Invitations:
            [
                new(
                    Id: "7",
                    Repository: "credfeto/a",
                    Inviter: "credfeto",
                    Permission: "write",
                    CreatedAt: new(
                        year: 2026,
                        month: 12,
                        day: 1,
                        hour: 17,
                        minute: 40,
                        second: 22,
                        offset: TimeSpan.Zero
                    ),
                    Expired: true
                ),
            ]
        );

        string json = JsonSerializer.Serialize(
            value: response,
            jsonTypeInfo: AppJsonContext.Default.RepoInvitationListResponse
        );

        Assert.Equal(
            expected: "{\"owner\":\"credfeto\",\"invitations\":[{\"id\":\"7\",\"repository\":\"credfeto/a\",\"inviter\":\"credfeto\",\"permission\":\"write\",\"createdAt\":\"2026-12-01T17:40:22+00:00\",\"expired\":true}]}",
            actual: json
        );
        RepoInvitationListResponse? roundTripped = JsonSerializer.Deserialize(
            json: json,
            jsonTypeInfo: AppJsonContext.Default.RepoInvitationListResponse
        );
        Assert.NotNull(roundTripped);
        Assert.Equal(expected: response.Invitations, actual: roundTripped.Invitations);
    }

    [Fact]
    public static void AnAcceptHoldsTheRepository()
    {
        AssertRoundTrips(
            result: new(
                Outcome: RepoInvitationAcceptOutcome.Accepted,
                Message: "accepted",
                Repository: "credfeto/a",
                Rule: null
            ),
            json: "{\"outcome\":\"Accepted\",\"message\":\"accepted\",\"repository\":\"credfeto/a\"}"
        );
    }

    [Fact]
    public static void ARefusalHoldsTheRule()
    {
        AssertRoundTrips(
            result: new(
                Outcome: RepoInvitationAcceptOutcome.Refused,
                Message: "refused",
                Repository: "credfeto/a",
                Rule: "expired"
            ),
            json: "{\"outcome\":\"Refused\",\"message\":\"refused\",\"repository\":\"credfeto/a\",\"rule\":\"expired\"}"
        );
    }

    [Fact]
    public static void NotFoundHoldsOnlyTheOutcomeAndMessage()
    {
        AssertRoundTrips(
            result: new(
                Outcome: RepoInvitationAcceptOutcome.NotFound,
                Message: "not found",
                Repository: null,
                Rule: null
            ),
            json: "{\"outcome\":\"NotFound\",\"message\":\"not found\"}"
        );
    }

    private static void AssertRoundTrips(RepoInvitationAcceptResult result, string json)
    {
        string actual = JsonSerializer.Serialize(
            value: result,
            jsonTypeInfo: AppJsonContext.Default.RepoInvitationAcceptResult
        );

        Assert.Equal(expected: json, actual: actual);
        Assert.Equal(
            expected: result,
            actual: JsonSerializer.Deserialize(
                json: actual,
                jsonTypeInfo: AppJsonContext.Default.RepoInvitationAcceptResult
            )
        );
    }
}
