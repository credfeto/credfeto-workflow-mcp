using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Export;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Export;

public abstract class ItemFieldExportTestBase : GitHubClientTestBase
{
    protected const string REPOSITORY = "credfeto/credfeto-workflow-mcp";
    protected const int NUMBER = 275;
    protected const string REFERENCE = REPOSITORY + "#275";
    protected const string PR_INCOMPLETE = "the pull request " + REFERENCE + " could not be read completely";
    protected const string ISSUE_INCOMPLETE = "the issue " + REFERENCE + " could not be read completely";

    protected const string EMPTY_LIST =
        """{"totalCount":0,"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[]}""";

    // A pull request answer holding the given item fields
    protected static string PullRequest(string fields)
    {
        return """{"data":{"repository":{"pullRequest":{""" + fields + "}}}}";
    }

    // An issue answer holding the given item fields
    protected static string Issue(string fields)
    {
        return """{"data":{"repository":{"issueOrPullRequest":{""" + fields + "}}}}";
    }

    // One page of a list: its nodes, the total and, when another page follows, the cursor of the next
    protected static string Page(IEnumerable<string> nodes, int total, string? next = null)
    {
        string pageInfo = next is null
            ? """{"hasNextPage":false,"endCursor":null}"""
            : """{"hasNextPage":true,"endCursor":""" + "\"" + next + "\"}";

        return "{\"totalCount\":"
            + total.ToString(CultureInfo.InvariantCulture)
            + ",\"pageInfo\":"
            + pageInfo
            + ",\"nodes\":["
            + string.Join(separator: ',', values: nodes)
            + "]}";
    }

    protected static string List(params string[] nodes)
    {
        return Page(nodes: nodes, total: nodes.Length);
    }

    // count copies of the node
    protected static IReadOnlyList<string> Repeat(string node, int count)
    {
        return [.. Enumerable.Repeat(element: node, count: count)];
    }

    // The head commit's checks, as the rollup alias holds them
    protected static string Rollup(string contexts, string oid = "abc123")
    {
        return """{"nodes":[{"commit":{"oid":"""
            + "\""
            + oid
            + "\",\"statusCheckRollup\":{\"contexts\":"
            + contexts
            + "}}}]}";
    }

    private protected ItemFieldExportService Service(HttpMessageHandler upstream)
    {
        return new(
            graphQlClient: new GitHubGraphQlClient(
                httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
                options: GitHubOptionsWith(),
                logger: this.GetTypedLogger<GitHubGraphQlClient>()
            )
        );
    }

    private protected async Task<JsonObject> ExportPullRequestAsync(
        RecordingHttpMessageHandler upstream,
        params string[] fields
    )
    {
        return await this.Service(upstream)
            .ExportPullRequestAsync(
                repository: REPOSITORY,
                pullRequest: NUMBER,
                fields: fields,
                cancellationToken: this.CancellationToken()
            );
    }

    private protected async Task<JsonObject> ExportIssueAsync(
        RecordingHttpMessageHandler upstream,
        params string[] fields
    )
    {
        return await this.Service(upstream)
            .ExportIssueAsync(
                repository: REPOSITORY,
                issue: NUMBER,
                fields: fields,
                cancellationToken: this.CancellationToken()
            );
    }

    // The export of the one field, as JSON text
    private protected async Task<string> ExportedAsync(string field, string answer)
    {
        using RecordingHttpMessageHandler upstream = new(_ => Responses.Json(PullRequest(answer)));

        JsonObject export = await this.ExportPullRequestAsync(upstream, field);

        return export.ToJsonString();
    }

    private protected async Task<PullRequestViewFailedException> PullRequestIncompleteAsync(
        RecordingHttpMessageHandler upstream,
        params string[] fields
    )
    {
        PullRequestViewFailedException exception = await Assert.ThrowsAsync<PullRequestViewFailedException>(() =>
            this.ExportPullRequestAsync(upstream, fields)
        );

        Assert.Equal(expected: PR_INCOMPLETE, actual: exception.Message);

        return exception;
    }

    protected static void AssertJson(string expected, string actual)
    {
        Assert.Equal(expected: expected, actual: actual, ignoreLineEndingDifferences: false);
    }

    protected static string Quoted(string value)
    {
        return "\"" + value + "\"";
    }

    // Each answer in turn, the last one again for any later request
    protected static Func<int, HttpResponseMessage> InTurn(params string[] answers)
    {
        return index => Responses.Json(answers[Math.Min(val1: index, val2: answers.Length - 1)]);
    }
}
