using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Repositories;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Repositories;

public sealed class RepoInvitationServiceTests : GitHubClientTestBase
{
    private const string OWNER = "credfeto";
    private const string LIST_FAILED = "could not list the caller's repository invitations";

    private static readonly Uri ListUri = new(GitHubServices.ApiBaseUrl + "user/repository_invitations?per_page=100");

    private static readonly DateTimeOffset CreatedAt = new(
        year: 2026,
        month: 12,
        day: 1,
        hour: 17,
        minute: 40,
        second: 22,
        offset: TimeSpan.Zero
    );

    private static string Item(
        long id = 7,
        string repository = "credfeto/credfeto-dhcp",
        string owner = "credfeto",
        bool expired = false,
        string permissions = "\"write\""
    )
    {
        return "{\"id\":"
            + id.ToString(CultureInfo.InvariantCulture)
            + ",\"repository\":{\"full_name\":\""
            + repository
            + "\",\"owner\":{\"login\":\""
            + owner
            + "\"}},\"inviter\":{\"login\":\"credfeto\"},\"permissions\":"
            + permissions
            + ",\"created_at\":\"2026-12-01T17:40:22Z\",\"expired\":"
            + (expired ? "true" : "false")
            + "}";
    }

    private static string Page(params string[] items)
    {
        return "[" + string.Join(separator: ',', value: items) + "]";
    }

    private static RepoInvitation Invitation(string id, string repository, bool expired = false)
    {
        return new(
            Id: id,
            Repository: repository,
            Inviter: "credfeto",
            Permission: "write",
            CreatedAt: CreatedAt,
            Expired: expired
        );
    }

    private static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    private RepoInvitationService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(rest);
    }

    private async Task<RepoInvitationListResponse> ListAsync(RecordingHttpMessageHandler upstream, string owner = OWNER)
    {
        return await this.CreateService(upstream).ListAsync(owner: owner, cancellationToken: this.CancellationToken());
    }

    private async Task<RepoInvitationListResponse> ListJsonAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(json));

        return await this.ListAsync(upstream);
    }

    private async Task<RepoInvitationAcceptResult> AcceptAsync(
        RecordingHttpMessageHandler upstream,
        string id = "7",
        string owner = OWNER
    )
    {
        return await this.CreateService(upstream)
            .AcceptAsync(owner: owner, id: id, cancellationToken: this.CancellationToken());
    }

    private static RecordingHttpMessageHandler ListThen(string page, HttpStatusCode patchStatus)
    {
        return new(index =>
            index switch
            {
                0 => Responses.Json(page),
                1 => Responses.Status(patchStatus),
                _ => Unexpected(index),
            }
        );
    }

    [Fact]
    public async Task ListsTheOwnersInvitationsAsync()
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(Page(Item())));

        RepoInvitationListResponse response = await this.ListAsync(upstream);

        Assert.Equal(expected: OWNER, actual: response.Owner);
        Assert.Equal(
            expected: [Invitation(id: "7", repository: "credfeto/credfeto-dhcp")],
            actual: response.Invitations
        );
        RecordedRequest request = Assert.Single(upstream.Requests);
        Assert.Equal(expected: HttpMethod.Get, actual: request.Method);
        Assert.Equal(expected: ListUri, actual: request.RequestUri);
    }

    [Fact]
    public async Task OtherOwnersInvitationsAreLeftOutAsync()
    {
        RepoInvitationListResponse response = await this.ListJsonAsync(
            Page(
                Item(id: 1, repository: "funfair-tech/a", owner: "funfair-tech"),
                Item(id: 2, repository: "credfeto/b")
            )
        );

        Assert.Equal(expected: [Invitation(id: "2", repository: "credfeto/b")], actual: response.Invitations);
    }

    [Fact]
    public async Task OwnerMatchesWhateverItsCaseAsync()
    {
        RepoInvitationListResponse response = await this.ListJsonAsync(
            Page(Item(id: 3, repository: "CredFeto/b", owner: "CredFeto"))
        );

        Assert.Equal(expected: "CredFeto/b", actual: Assert.Single(response.Invitations).Repository);
    }

    [Fact]
    public async Task ExpiredInvitationsAreListedAndSortedByRepositoryAsync()
    {
        RepoInvitationListResponse response = await this.ListJsonAsync(
            Page(Item(id: 1, repository: "credfeto/z", expired: true), Item(id: 2, repository: "credfeto/a"))
        );

        Assert.Equal(
            expected:
            [
                Invitation(id: "2", repository: "credfeto/a"),
                Invitation(id: "1", repository: "credfeto/z", expired: true),
            ],
            actual: response.Invitations
        );
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    public async Task MissingPermissionIsShownAsPlaceholderAsync(string permissions)
    {
        RepoInvitationListResponse response = await this.ListJsonAsync(Page(Item(permissions: permissions)));

        Assert.Equal(expected: "-", actual: Assert.Single(response.Invitations).Permission);
    }

    [Fact]
    public async Task EveryPageIsReadAsync()
    {
        const string secondPage = GitHubServices.ApiBaseUrl + "user/repository_invitations?per_page=100&page=2";
        using RecordingHttpMessageHandler upstream = new(index =>
            index switch
            {
                0 => Responses.Json(
                    json: Page(Item(id: 1, repository: "credfeto/b")),
                    nextLink: "<" + secondPage + ">; rel=\"next\""
                ),
                1 => Responses.Json(Page(Item(id: 2, repository: "credfeto/a"))),
                _ => Unexpected(index),
            }
        );

        RepoInvitationListResponse response = await this.ListAsync(upstream);

        Assert.Equal(
            expected: ["credfeto/a", "credfeto/b"],
            actual: [.. response.Invitations.Select(invitation => invitation.Repository)],
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
    }

    [Fact]
    public async Task MoreThanTheCapIsRefusedAsync()
    {
        string page = Page([.. Enumerable.Range(start: 1, count: 1001).Select(id => Item(id: id))]);

        RepoInvitationFailedException exception = await Assert.ThrowsAsync<RepoInvitationFailedException>(() =>
            this.ListJsonAsync(page)
        );

        Assert.Equal(
            expected: "the caller has more than 1000 repository invitations, so none is listed",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task HttpFailureIsFailedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.BadGateway));

        RepoInvitationFailedException exception = await Assert.ThrowsAsync<RepoInvitationFailedException>(() =>
            this.ListAsync(upstream)
        );

        Assert.Equal(expected: LIST_FAILED, actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Theory]
    [InlineData("<html></html>")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData(
        """[{"repository":{"full_name":"credfeto/a","owner":{"login":"credfeto"}},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":0,"repository":{"full_name":"credfeto/a","owner":{"login":"credfeto"}},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData("""[{"id":1,"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]""")]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/a"},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"other/a","owner":{"login":"credfeto"}},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/","owner":{"login":"credfeto"}},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/a b","owner":{"login":"credfeto"}},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/a","owner":{"login":"bad name"}},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/a","owner":{"login":"credfeto"}},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/a","owner":{"login":"credfeto"}},"inviter":{"login":"bad name"},"created_at":"2026-12-01T17:40:22Z","expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/a","owner":{"login":"credfeto"}},"inviter":{"login":"credfeto"},"expired":false}]"""
    )]
    [InlineData(
        """[{"id":1,"repository":{"full_name":"credfeto/a","owner":{"login":"credfeto"}},"inviter":{"login":"credfeto"},"created_at":"2026-12-01T17:40:22Z"}]"""
    )]
    public async Task InvalidResponseIsFailedAsync(string json)
    {
        using RecordingHttpMessageHandler upstream = new(_ =>
            json[0] == '<' ? Responses.Html(json) : Responses.Json(json)
        );

        RepoInvitationFailedException exception = await Assert.ThrowsAsync<RepoInvitationFailedException>(() =>
            this.ListAsync(upstream)
        );

        Assert.Equal(expected: LIST_FAILED, actual: exception.Message);
        _ = Assert.IsType<GitHubInvalidResponseException>(exception.InnerException);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-credfeto")]
    [InlineData("credfeto/repo")]
    [InlineData("bad name")]
    public async Task InvalidOwnerIsRejectedWithoutRequestAsync(string owner)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        ParameterValidationException exception = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.ListAsync(upstream: upstream, owner: owner)
        );

        Assert.Contains(
            expectedSubstring: "owner",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task AcceptsAPendingInvitationAsync()
    {
        using RecordingHttpMessageHandler upstream = ListThen(
            page: Page(Item()),
            patchStatus: HttpStatusCode.NoContent
        );

        RepoInvitationAcceptResult result = await this.AcceptAsync(upstream);

        Assert.Equal(
            expected: new RepoInvitationAcceptResult(
                Outcome: RepoInvitationAcceptOutcome.Accepted,
                Message: "Accepted invitation 7 to credfeto/credfeto-dhcp",
                Repository: "credfeto/credfeto-dhcp",
                Rule: null
            ),
            actual: result
        );
        Assert.Equal(expected: 2, actual: upstream.Requests.Count);
        RecordedRequest patch = upstream.Requests[1];
        Assert.Equal(expected: HttpMethod.Patch, actual: patch.Method);
        Assert.Equal(
            expected: new Uri(GitHubServices.ApiBaseUrl + "user/repository_invitations/7"),
            actual: patch.RequestUri
        );
    }

    [Fact]
    public async Task UnknownInvitationIsNotFoundWithoutAcceptingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(Page(Item(id: 8))) : Unexpected(index)
        );

        RepoInvitationAcceptResult result = await this.AcceptAsync(upstream);

        Assert.Equal(expected: RepoInvitationAcceptOutcome.NotFound, actual: result.Outcome);
        Assert.Equal(expected: "the caller has no repository invitation 7", actual: result.Message);
        Assert.Null(result.Repository);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AnotherOwnersInvitationIsRefusedWithoutAcceptingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0
                ? Responses.Json(Page(Item(repository: "funfair-tech/a", owner: "funfair-tech")))
                : Unexpected(index)
        );

        RepoInvitationAcceptResult result = await this.AcceptAsync(upstream);

        Assert.Equal(expected: RepoInvitationAcceptOutcome.Refused, actual: result.Outcome);
        Assert.Equal(expected: "owner", actual: result.Rule);
        Assert.Equal(expected: "funfair-tech/a", actual: result.Repository);
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task AnExpiredInvitationIsRefusedWithoutAcceptingAsync()
    {
        using RecordingHttpMessageHandler upstream = new(index =>
            index == 0 ? Responses.Json(Page(Item(expired: true))) : Unexpected(index)
        );

        RepoInvitationAcceptResult result = await this.AcceptAsync(upstream);

        Assert.Equal(expected: RepoInvitationAcceptOutcome.Refused, actual: result.Outcome);
        Assert.Equal(expected: "expired", actual: result.Rule);
        Assert.Equal(
            expected: "invitation 7 to credfeto/credfeto-dhcp has expired; the owner must send a new one",
            actual: result.Message
        );
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task InvitationGoneBeforeTheAcceptIsNotFoundAsync()
    {
        using RecordingHttpMessageHandler upstream = ListThen(page: Page(Item()), patchStatus: HttpStatusCode.NotFound);

        RepoInvitationAcceptResult result = await this.AcceptAsync(upstream);

        Assert.Equal(expected: RepoInvitationAcceptOutcome.NotFound, actual: result.Outcome);
    }

    [Fact]
    public async Task AcceptFailureIsFailedAsync()
    {
        using RecordingHttpMessageHandler upstream = ListThen(
            page: Page(Item()),
            patchStatus: HttpStatusCode.Forbidden
        );

        RepoInvitationFailedException exception = await Assert.ThrowsAsync<RepoInvitationFailedException>(() =>
            this.AcceptAsync(upstream)
        );

        Assert.Equal(expected: "could not accept invitation 7 to credfeto/credfeto-dhcp", actual: exception.Message);
        _ = Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task AcceptListFailureIsFailedAsync()
    {
        using RecordingHttpMessageHandler upstream = new(static _ => Responses.Status(HttpStatusCode.BadGateway));

        RepoInvitationFailedException exception = await Assert.ThrowsAsync<RepoInvitationFailedException>(() =>
            this.AcceptAsync(upstream)
        );

        Assert.Equal(expected: LIST_FAILED, actual: exception.Message);
    }

    [Theory]
    [InlineData("credfeto", "")]
    [InlineData("credfeto", "0")]
    [InlineData("credfeto", "abc")]
    [InlineData("credfeto", "-1")]
    [InlineData("", "7")]
    [InlineData("bad name", "7")]
    public async Task InvalidAcceptArgumentsAreRejectedWithoutRequestAsync(string owner, string id)
    {
        using RecordingHttpMessageHandler upstream = new(Unexpected);

        _ = await Assert.ThrowsAsync<ParameterValidationException>(() =>
            this.AcceptAsync(upstream: upstream, id: id, owner: owner)
        );

        Assert.Empty(upstream.Requests);
    }
}
