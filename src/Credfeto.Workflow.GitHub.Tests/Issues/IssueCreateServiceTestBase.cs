using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Labels;
using Credfeto.Workflow.GitHub.Tests.Helpers;
using Credfeto.Workflow.GitHub.Tests.Http;
using NSubstitute;

namespace Credfeto.Workflow.GitHub.Tests.Issues;

public abstract class IssueCreateServiceTestBase : GitHubClientTestBase
{
    protected const string OWNER = "credfeto";
    protected const string NAME = "credfeto-workflow-mcp";
    protected const string REPOSITORY = OWNER + "/" + NAME;
    protected const string TITLE = "feat(mcp): add issue create";
    protected const string BODY = "## Summary\n\nCreate an issue.";
    protected const string ISSUE_URL = "https://github.com/credfeto/credfeto-workflow-mcp/issues/90";
    protected const int ISSUE = 90;
    protected const string FIELD_ID = "PVTSSF_1";
    protected const string FIELD_NAME = "Status";
    protected const string OPTION_ID = "OPT_1";

    protected static readonly WorkflowProject Project = new(ProjectNodeId: "PVT_1", Number: 7, Owner: OWNER);

    protected static readonly Uri LabelsUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/labels");

    protected static readonly Uri IssuesUri = new(GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/issues");

    protected IssueCreateServiceTestBase()
    {
        this.LeakChecker = GetSubstitute<ILeakChecker>();
        this.BoardResolver = GetSubstitute<IWorkflowBoardResolver>();
        this.StatusResolver = GetSubstitute<IWorkflowStatusResolver>();
        this.BoardWriter = GetSubstitute<IBoardWriter>();

        // A substitute reports no board token unless a test configures one
        this.BoardFallbackWriter = GetSubstitute<IBoardFallbackWriter>();
        this.LabelFallbackWriter = GetSubstitute<ILabelFallbackWriter>();
        this.BoardLabelCreator = GetSubstitute<IBoardLabelCreator>();

        this.LeakChecker.CheckRepositoryReferencesAsync(
                repository: Arg.Any<string>(),
                subject: Arg.Any<LeakSubject>(),
                text: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns((LeakRefusal?)null);
        this.BoardResolver.ResolveAsync(repository: Arg.Any<string>(), cancellationToken: Arg.Any<CancellationToken>())
            .Returns(Project);
        this.StatusResolver.ResolveAsync(
                repository: Arg.Any<string>(),
                project: Project,
                state: Arg.Any<string>(),
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .Returns(new ResolvedStatusOption(FieldId: FIELD_ID, FieldName: FIELD_NAME, OptionId: OPTION_ID));
    }

    protected ILeakChecker LeakChecker { get; }

    protected IWorkflowBoardResolver BoardResolver { get; }

    protected IWorkflowStatusResolver StatusResolver { get; }

    protected IBoardWriter BoardWriter { get; }

    protected IBoardFallbackWriter BoardFallbackWriter { get; }

    protected ILabelFallbackWriter LabelFallbackWriter { get; }

    protected IBoardLabelCreator BoardLabelCreator { get; }

    protected static readonly Uri LabelsFileUri = new(
        GitHubServices.ApiBaseUrl + "repos/" + REPOSITORY + "/contents/.github/labels.yml"
    );

    // The repository has no labels file, so only the labels the issue needs are created
    protected static HttpResponseMessage NoLabelsFile()
    {
        return Responses.StatusWithJson(statusCode: HttpStatusCode.NotFound, json: """{"message":"Not Found"}""");
    }

    protected static HttpResponseMessage Unexpected(int index)
    {
        throw new InvalidOperationException("Unexpected request " + index.ToString(CultureInfo.InvariantCulture));
    }

    // GitHub answers with the labels it kept, which is every label asked for unless a test says otherwise
    protected static HttpResponseMessage CreatedIssue(string url, params IReadOnlyList<string> labels)
    {
        return Responses.Json("{\"html_url\":\"" + url + "\",\"labels\":" + LabelsJson(labels) + "}");
    }

    protected static string LabelsJson(IReadOnlyList<string> labels)
    {
        return "["
            + string.Join(separator: ',', values: labels.Select(static label => "{\"name\":\"" + label + "\"}"))
            + "]";
    }

    // Every label the tests use already exists, so the flow is one label listing then the issue create
    protected static HttpResponseMessage ExistingLabelsFlow(int index)
    {
        return index switch
        {
            0 => Responses.Json("""[{"name":"Medium"},{"name":"Urgent"},{"name":"Bug"},{"name":"custom"}]"""),
            1 => CreatedIssue(ISSUE_URL, "Medium", "Bug", "custom"),
            _ => Unexpected(index),
        };
    }

    private protected Task<IssueCreateResponse> CreateAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        string priority = "Medium",
        string title = TITLE,
        string body = BODY,
        IReadOnlyList<string>? labels = null,
        IReadOnlyList<string>? assignees = null,
        bool assignSelf = false
    )
    {
        return this.CreateService(upstream)
            .CreateAsync(
                repository: repository,
                priority: priority,
                title: title,
                body: body,
                labels: labels,
                assignees: assignees,
                assignSelf: assignSelf,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private protected Task<IssueCreateResponse> CreateTrackerAsync(
        RecordingHttpMessageHandler upstream,
        string repository = REPOSITORY,
        string title = TITLE,
        string body = BODY,
        IReadOnlyList<string>? labels = null,
        IReadOnlyList<string>? assignees = null,
        bool assignSelf = false
    )
    {
        return this.CreateService(upstream)
            .CreateTrackerAsync(
                repository: repository,
                title: title,
                body: body,
                labels: labels,
                assignees: assignees,
                assignSelf: assignSelf,
                cancellationToken: this.CancellationToken()
            )
            .AsTask();
    }

    private IssueCreateService CreateService(RecordingHttpMessageHandler upstream)
    {
        GitHubRestClient rest = new(
            httpClientFactory: MockHttpClientFactoryCreateClient(upstream),
            options: GitHubOptionsWith(),
            logger: this.GetTypedLogger<GitHubRestClient>()
        );

        return new(
            restClient: rest,
            leakChecker: this.LeakChecker,
            boardResolver: this.BoardResolver,
            statusResolver: this.StatusResolver,
            boardWriter: this.BoardWriter,
            boardFallbackWriter: this.BoardFallbackWriter,
            labelFallbackWriter: this.LabelFallbackWriter,
            labelEnsurer: new RepositoryLabelEnsurer(restClient: rest, boardLabelCreator: this.BoardLabelCreator),
            labelList: new LabelListService(restClient: rest)
        );
    }

    protected Task ReceivedBoardWriteAsync(string owner, string repo, int number)
    {
        return this
            .BoardWriter.Received(1)
            .SetItemStatusAsync(
                owner: owner,
                repo: repo,
                kind: WorkItemKind.ISSUE,
                number: number,
                project: Project,
                fieldId: FIELD_ID,
                fieldName: FIELD_NAME,
                optionId: OPTION_ID,
                cancellationToken: Arg.Any<CancellationToken>()
            )
            .AsTask();
    }

    protected Task DidNotWriteTheBoardAsync()
    {
        return this
            .BoardWriter.DidNotReceiveWithAnyArgs()
            .SetItemStatusAsync(
                owner: default!,
                repo: default!,
                kind: default,
                number: default,
                project: default!,
                fieldId: default!,
                fieldName: default!,
                optionId: default!,
                cancellationToken: default
            )
            .AsTask();
    }
}
