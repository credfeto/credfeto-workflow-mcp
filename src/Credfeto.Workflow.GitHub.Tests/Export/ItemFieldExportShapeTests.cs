using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Export;

// One test per exported field: the answer GitHub gives for the field's selection, and the JSON gh printed for it
public sealed class ItemFieldExportShapeTests : ItemFieldExportTestBase
{
    [Theory]
    [InlineData("state", "\"OPEN\"")]
    [InlineData("title", "\"Export field shapes\"")]
    [InlineData("body", "\"line one\\nline two\\n\"")]
    [InlineData("isDraft", "true")]
    [InlineData("headRefOid", "\"0123456789abcdef0123456789abcdef01234567\"")]
    [InlineData("headRefName", "\"feat/275-export-field-shapes\"")]
    [InlineData("baseRefName", "\"main\"")]
    [InlineData("mergeable", "\"MERGEABLE\"")]
    [InlineData("mergeStateStatus", "\"BLOCKED\"")]
    [InlineData("isCrossRepository", "false")]
    [InlineData("number", "275")]
    [InlineData("url", "\"https://github.com/credfeto/credfeto-workflow-mcp/pull/275\"")]
    [InlineData("reviewDecision", "\"APPROVED\"")]
    public async Task ScalarFieldIsAsGitHubGaveItAsync(string field, string value)
    {
        string json = await this.ExportedAsync(field: field, answer: Quoted(field) + ":" + value);

        AssertJson(expected: "{" + Quoted(field) + ":" + value + "}", actual: json);
    }

    [Fact]
    public async Task ReviewDecisionWithNoReviewsIsEmptyAsync()
    {
        string json = await this.ExportedAsync(field: "reviewDecision", answer: Quoted("reviewDecision") + ":null");

        AssertJson(expected: """{"reviewDecision":""}""", actual: json);
    }

    [Fact]
    public async Task LabelsHaveTheirIdsColoursAndDescriptionsAsync()
    {
        string json = await this.ExportedAsync(
            field: "labels",
            answer: "\"labels\":"
                + List(
                    """{"id":"LA_1","name":"bug","description":"Something is broken","color":"d73a4a"}""",
                    """{"id":"LA_2","name":"High","description":null,"color":"b60205"}"""
                )
        );

        AssertJson(
            expected: """{"labels":[{"id":"LA_1","name":"bug","description":"Something is broken","color":"d73a4a"},{"id":"LA_2","name":"High","description":"","color":"b60205"}]}""",
            actual: json
        );
    }

    [Fact]
    public async Task AssigneesHaveTheirIdsNamesAndDatabaseIdsAsync()
    {
        string json = await this.ExportedAsync(
            field: "assignees",
            answer: "\"assignees\":"
                + List(
                    """{"id":"U_1","login":"alice","name":"Alice","databaseId":5}""",
                    """{"id":"U_2","login":"bob","name":null,"databaseId":null}"""
                )
        );

        AssertJson(
            expected: """{"assignees":[{"id":"U_1","login":"alice","name":"Alice","databaseId":5},{"id":"U_2","login":"bob","name":"","databaseId":0}]}""",
            actual: json
        );
    }

    [Theory]
    [InlineData(
        """{"login":"alice","id":"U_1","name":"Alice"}""",
        """{"id":"U_1","is_bot":false,"login":"alice","name":"Alice"}"""
    )]
    [InlineData(
        """{"login":"alice","id":"U_1","name":null}""",
        """{"id":"U_1","is_bot":false,"login":"alice","name":""}"""
    )]
    [InlineData("""{"login":"dependabot"}""", """{"is_bot":true,"login":"app/dependabot"}""")]
    [InlineData("null", """{"is_bot":true,"login":"app/"}""")]
    public async Task AuthorIsAUserWithAnIdOrAnAppAsync(string author, string expected)
    {
        string json = await this.ExportedAsync(field: "author", answer: "\"author\":" + author);

        AssertJson(expected: """{"author":""" + expected + "}", actual: json);
    }

    [Theory]
    [InlineData(
        """{"number":3,"title":"v1","description":"First","dueOn":"2027-02-01T00:00:00Z"}""",
        """{"number":3,"title":"v1","description":"First","dueOn":"2027-02-01T00:00:00Z"}"""
    )]
    [InlineData(
        """{"number":null,"title":null,"description":null,"dueOn":null}""",
        """{"number":0,"title":"","description":"","dueOn":null}"""
    )]
    [InlineData("null", "null")]
    public async Task MilestoneIsItsFieldsOrNullAsync(string milestone, string expected)
    {
        string json = await this.ExportedAsync(field: "milestone", answer: "\"milestone\":" + milestone);

        AssertJson(expected: """{"milestone":""" + expected + "}", actual: json);
    }

    [Theory]
    [InlineData(
        """{"authorEmail":null,"commitBody":null,"commitHeadline":null,"mergeMethod":"SQUASH","enabledAt":"2027-01-01T10:00:00Z","enabledBy":{"login":"alice","id":"U_1","name":"Alice"}}""",
        """{"authorEmail":null,"commitBody":null,"commitHeadline":null,"mergeMethod":"SQUASH","enabledAt":"2027-01-01T10:00:00Z","enabledBy":{"id":"U_1","is_bot":false,"login":"alice","name":"Alice"}}"""
    )]
    [InlineData(
        """{"authorEmail":"a@example.com","commitBody":"body","commitHeadline":"head","mergeMethod":null,"enabledAt":"2027-01-01T10:00:00Z","enabledBy":{"login":"bot"}}""",
        """{"authorEmail":"a@example.com","commitBody":"body","commitHeadline":"head","mergeMethod":"","enabledAt":"2027-01-01T10:00:00Z","enabledBy":{"is_bot":true,"login":"app/bot"}}"""
    )]
    [InlineData("null", "null")]
    public async Task AutoMergeRequestIsItsFieldsOrNullAsync(string request, string expected)
    {
        string json = await this.ExportedAsync(field: "autoMergeRequest", answer: "\"autoMergeRequest\":" + request);

        AssertJson(expected: """{"autoMergeRequest":""" + expected + "}", actual: json);
    }

    [Fact]
    public async Task CommentsKeepTheGivenReactionsAndAnyUrlAsync()
    {
        string json = await this.ExportedAsync(
            field: "comments",
            answer: "\"comments\":"
                + List(
                    """{"id":"IC_1","author":{"login":"alice","id":"U_1","name":"Alice"},"authorAssociation":"OWNER","body":"Looks good","createdAt":"2027-01-01T09:00:00Z","includesCreatedEdit":true,"isMinimized":false,"minimizedReason":null,"reactionGroups":[{"content":"THUMBS_UP","users":{"totalCount":2}},{"content":"LAUGH","users":{"totalCount":0}}],"url":"https://github.com/credfeto/credfeto-workflow-mcp/pull/275#issuecomment-1","viewerDidAuthor":false}""",
                    """{"id":"IC_2","author":null,"authorAssociation":"NONE","body":"Hidden","createdAt":"2027-01-01T09:30:00Z","includesCreatedEdit":false,"isMinimized":true,"minimizedReason":"spam","reactionGroups":null,"url":"","viewerDidAuthor":true}"""
                )
        );

        AssertJson(
            expected: """{"comments":[{"id":"IC_1","author":{"login":"alice"},"authorAssociation":"OWNER","body":"Looks good","createdAt":"2027-01-01T09:00:00Z","includesCreatedEdit":true,"isMinimized":false,"minimizedReason":"","reactionGroups":[{"content":"THUMBS_UP","users":{"totalCount":2}}],"url":"https://github.com/credfeto/credfeto-workflow-mcp/pull/275#issuecomment-1","viewerDidAuthor":false},{"id":"IC_2","author":{"login":""},"authorAssociation":"NONE","body":"Hidden","createdAt":"2027-01-01T09:30:00Z","includesCreatedEdit":false,"isMinimized":true,"minimizedReason":"spam","reactionGroups":[],"viewerDidAuthor":true}]}""",
            actual: json
        );
    }

    [Fact]
    public async Task ReviewsHaveTheirStateAndCommitAsync()
    {
        string json = await this.ExportedAsync(
            field: "reviews",
            answer: "\"reviews\":"
                + List(
                    """{"id":"PRR_1","author":{"login":"alice"},"authorAssociation":"OWNER","submittedAt":"2027-01-01T11:00:00Z","body":"","state":"APPROVED","commit":{"oid":"abc123"},"reactionGroups":[]}""",
                    """{"id":"PRR_2","author":null,"authorAssociation":"NONE","submittedAt":null,"body":"Pending","state":"PENDING","commit":null,"reactionGroups":[{"content":"HEART","users":{"totalCount":1}}]}"""
                )
        );

        AssertJson(
            expected: """{"reviews":[{"id":"PRR_1","author":{"login":"alice"},"authorAssociation":"OWNER","body":"","submittedAt":"2027-01-01T11:00:00Z","includesCreatedEdit":false,"reactionGroups":[],"state":"APPROVED","commit":{"oid":"abc123"}},{"id":"PRR_2","author":{"login":""},"authorAssociation":"NONE","body":"Pending","submittedAt":null,"includesCreatedEdit":false,"reactionGroups":[{"content":"HEART","users":{"totalCount":1}}],"state":"PENDING","commit":{"oid":""}}]}""",
            actual: json
        );
    }

    [Fact]
    public async Task ReviewRequestsAreUsersAndTeamsAsync()
    {
        string json = await this.ExportedAsync(
            field: "reviewRequests",
            answer: "\"reviewRequests\":"
                + List(
                    """{"requestedReviewer":{"__typename":"User","login":"alice","name":"Alice"}}""",
                    """{"requestedReviewer":{"__typename":"Team","organization":{"login":"credfeto"},"name":"Reviewers","slug":"reviewers"}}""",
                    """{"requestedReviewer":{"__typename":"Bot","login":"copilot"}}""",
                    """{"requestedReviewer":null}"""
                )
        );

        AssertJson(
            expected: """{"reviewRequests":[{"__typename":"User","login":"alice"},{"__typename":"Team","name":"Reviewers","slug":"credfeto/reviewers"}]}""",
            actual: json
        );
    }

    [Fact]
    public async Task FilesHaveTheirAdditionsDeletionsAndChangeTypeAsync()
    {
        string json = await this.ExportedAsync(
            field: "files",
            answer: "\"files\":"
                + List(
                    """{"additions":10,"deletions":2,"path":"README.md","changeType":"MODIFIED"}""",
                    """{"additions":5,"deletions":0,"path":"src/New.cs","changeType":"ADDED"}"""
                )
        );

        AssertJson(
            expected: """{"files":[{"path":"README.md","additions":10,"deletions":2,"changeType":"MODIFIED"},{"path":"src/New.cs","additions":5,"deletions":0,"changeType":"ADDED"}]}""",
            actual: json
        );
    }

    [Fact]
    public async Task CommitsHaveTheirHeadlinesDatesAndAuthorsAsync()
    {
        string json = await this.ExportedAsync(
            field: "commits",
            answer: "\"commits\":"
                + List(
                    """{"commit":{"authors":{"nodes":[{"name":"Alice","email":"alice@example.com","user":{"id":"U_1","login":"alice"}},{"name":"Bot","email":"bot@example.com","user":null}],"totalCount":2},"messageHeadline":"feat: export","messageBody":"Detail","oid":"abc123","committedDate":"2027-01-01T08:00:00Z","authoredDate":"2027-01-01T07:00:00Z"}}"""
                )
        );

        AssertJson(
            expected: """{"commits":[{"authoredDate":"2027-01-01T07:00:00Z","authors":[{"email":"alice@example.com","id":"U_1","login":"alice","name":"Alice"},{"email":"bot@example.com","id":"","login":"","name":"Bot"}],"committedDate":"2027-01-01T08:00:00Z","messageBody":"Detail","messageHeadline":"feat: export","oid":"abc123"}]}""",
            actual: json
        );
    }

    [Fact]
    public async Task ChecksAreCheckRunsAndStatusContextsAsync()
    {
        string json = await this.ExportedAsync(
            field: "statusCheckRollup",
            answer: "\"statusCheckRollup\":"
                + Rollup(
                    List(
                        """{"__typename":"CheckRun","name":"build","checkSuite":{"workflowRun":{"workflow":{"name":"PR: Build"}}},"status":"COMPLETED","conclusion":"SUCCESS","startedAt":"2027-01-01T08:00:00Z","completedAt":"2027-01-01T08:05:00Z","detailsUrl":"https://github.com/credfeto/credfeto-workflow-mcp/runs/1"}""",
                        """{"__typename":"CheckRun","name":"queued","checkSuite":{"workflowRun":null},"status":"QUEUED","conclusion":null,"startedAt":null,"completedAt":null,"detailsUrl":null}""",
                        """{"__typename":"StatusContext","context":"ci/legacy","state":"PENDING","targetUrl":null,"createdAt":"2027-01-01T08:01:00Z","description":"Waiting"}"""
                    )
                )
        );

        AssertJson(
            expected: """{"statusCheckRollup":[{"__typename":"CheckRun","completedAt":"2027-01-01T08:05:00Z","conclusion":"SUCCESS","detailsUrl":"https://github.com/credfeto/credfeto-workflow-mcp/runs/1","name":"build","startedAt":"2027-01-01T08:00:00Z","status":"COMPLETED","workflowName":"PR: Build"},{"__typename":"CheckRun","completedAt":"0001-01-01T00:00:00Z","conclusion":"","detailsUrl":"","name":"queued","startedAt":"0001-01-01T00:00:00Z","status":"QUEUED","workflowName":""},{"__typename":"StatusContext","context":"ci/legacy","startedAt":"2027-01-01T08:01:00Z","state":"PENDING","targetUrl":""}]}""",
            actual: json
        );
    }

    [Fact]
    public async Task ChecksOfAPullRequestWithoutCommitsAreNullAsync()
    {
        string json = await this.ExportedAsync(
            field: "statusCheckRollup",
            answer: Quoted("statusCheckRollup") + ":" + """{"nodes":[]}"""
        );

        AssertJson(expected: """{"statusCheckRollup":null}""", actual: json);
    }

    [Fact]
    public async Task ChecksOfACommitNothingReportedOnAreEmptyAsync()
    {
        string json = await this.ExportedAsync(
            field: "statusCheckRollup",
            answer: Quoted("statusCheckRollup")
                + ":"
                + """{"nodes":[{"commit":{"oid":"abc123","statusCheckRollup":null}}]}"""
        );

        AssertJson(expected: """{"statusCheckRollup":[]}""", actual: json);
    }

    [Fact]
    public async Task ClosingIssuesHaveTheirRepositoryAndOwnerAsync()
    {
        string json = await this.ExportedAsync(
            field: "closingIssuesReferences",
            answer: "\"closingIssuesReferences\":"
                + List(
                    """{"id":"I_1","number":275,"url":"https://github.com/credfeto/credfeto-workflow-mcp/issues/275","repository":{"id":"R_1","name":"credfeto-workflow-mcp","owner":{"id":"O_1","login":"credfeto"}}}"""
                )
        );

        AssertJson(
            expected: """{"closingIssuesReferences":[{"id":"I_1","number":275,"repository":{"id":"R_1","name":"credfeto-workflow-mcp","owner":{"id":"O_1","login":"credfeto"}},"url":"https://github.com/credfeto/credfeto-workflow-mcp/issues/275"}]}""",
            actual: json
        );
    }
}
