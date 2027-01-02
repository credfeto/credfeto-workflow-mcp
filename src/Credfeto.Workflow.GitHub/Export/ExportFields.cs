using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Export;

// The fields the exports read, with the GraphQL selection gh pr view and gh issue view sent for each (gh 2.106.1
// api/query_builder.go); every list also asks for its page info and total, so it can be read to the end
internal static class ExportFields
{
    public const int PAGE_SIZE = 100;

    public const string ASSIGNEES = "assignees";
    public const string AUTHOR = "author";
    public const string AUTO_MERGE_REQUEST = "autoMergeRequest";
    public const string CLOSING_ISSUES = "closingIssuesReferences";
    public const string COMMENTS = "comments";
    public const string COMMITS = "commits";
    public const string FILES = "files";
    public const string LABELS = "labels";
    public const string MILESTONE = "milestone";
    public const string REVIEW_DECISION = "reviewDecision";
    public const string REVIEW_REQUESTS = "reviewRequests";
    public const string REVIEWS = "reviews";
    public const string STATUS_CHECK_ROLLUP = "statusCheckRollup";

    private const string PAGE = "pageInfo{hasNextPage endCursor}totalCount";

    private const string AUTHOR_SELECTION = "{login ...on User{id name}}";

    private const string REACTIONS = "reactionGroups{content users{totalCount}}";

    private const string CHECK_NODES =
        "nodes{__typename ...on StatusContext{context state targetUrl createdAt description}"
        + " ...on CheckRun{name checkSuite{workflowRun{workflow{name}}} status conclusion startedAt completedAt"
        + " detailsUrl}}";

    // The node selection of each list read page by page from the item itself
    private static readonly FrozenDictionary<string, string> Lists = new Dictionary<string, string>(
        StringComparer.Ordinal
    )
    {
        [ASSIGNEES] = "nodes{id login name databaseId}",
        [LABELS] = "nodes{id name description color}",
        [COMMENTS] =
            "nodes{id author"
            + AUTHOR_SELECTION
            + " authorAssociation body createdAt includesCreatedEdit isMinimized minimizedReason "
            + REACTIONS
            + " url viewerDidAuthor}",
        [REVIEWS] = "nodes{id author{login} authorAssociation submittedAt body state commit{oid} " + REACTIONS + "}",
        [REVIEW_REQUESTS] =
            "nodes{requestedReviewer{__typename ...on User{login name} ...on Bot{login}"
            + " ...on Team{organization{login} name slug}}}",
        [FILES] = "nodes{additions deletions path changeType}",
        [COMMITS] =
            "nodes{commit{authors(first:100){nodes{name email user{id login}}totalCount}"
            + " messageHeadline messageBody oid committedDate authoredDate}}",
        [CLOSING_ISSUES] = "nodes{id number url repository{id name owner{id login}}}",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> Objects = new Dictionary<string, string>(
        StringComparer.Ordinal
    )
    {
        [AUTHOR] = AUTHOR + AUTHOR_SELECTION,
        [MILESTONE] = "milestone{number title description dueOn}",
        [AUTO_MERGE_REQUEST] =
            "autoMergeRequest{authorEmail commitBody commitHeadline mergeMethod enabledAt enabledBy"
            + AUTHOR_SELECTION
            + "}",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly IReadOnlyList<string> PullRequestFields =
    [
        ASSIGNEES,
        AUTHOR,
        AUTO_MERGE_REQUEST,
        "baseRefName",
        "body",
        CLOSING_ISSUES,
        COMMENTS,
        COMMITS,
        FILES,
        "headRefName",
        "headRefOid",
        "isCrossRepository",
        "isDraft",
        LABELS,
        "mergeStateStatus",
        "mergeable",
        MILESTONE,
        "number",
        REVIEW_DECISION,
        REVIEW_REQUESTS,
        REVIEWS,
        "state",
        STATUS_CHECK_ROLLUP,
        "title",
        "url",
    ];

    private static readonly IReadOnlyList<string> IssueFields =
    [
        ASSIGNEES,
        AUTHOR,
        "body",
        COMMENTS,
        LABELS,
        MILESTONE,
        "number",
        "state",
        "title",
        "url",
    ];

    // The requested fields once each, in the order given, or a refusal naming the fields that can be asked for
    public static IReadOnlyList<string> Resolve(IReadOnlyList<string>? fields, bool pullRequest, string parameterName)
    {
        IReadOnlyList<string> known = pullRequest ? PullRequestFields : IssueFields;
        string names = string.Join(separator: ", ", values: known);

        if (fields is not { Count: > 0 })
        {
            throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "it must name at least one of " + names
            );
        }

        bool allKnown = fields.All(field => known.Contains(value: field, comparer: StringComparer.Ordinal));
        IReadOnlyList<string> distinct = [.. fields.Distinct(StringComparer.Ordinal)];

        return allKnown
            ? distinct
            : throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "it must only contain " + names
            );
    }

    // Whether the field is a list read page by page, other than the head commit's checks
    public static bool IsList(string field)
    {
        return Lists.ContainsKey(field);
    }

    // The selection of the field on its first page
    public static string Selection(string field)
    {
        return field switch
        {
            STATUS_CHECK_ROLLUP => RollupSelection(string.Empty),
            _ when Lists.TryGetValue(key: field, out string? nodes) => ListSelection(
                field: field,
                nodes: nodes,
                after: string.Empty
            ),
            _ => Objects.GetValueOrDefault(key: field, defaultValue: field),
        };
    }

    // The selection of the page of the list after the $after cursor
    public static string PageSelection(string field)
    {
        const string after = ",after:$after";

        return StringComparer.Ordinal.Equals(x: field, y: STATUS_CHECK_ROLLUP)
            ? RollupSelection(after)
            : ListSelection(field: field, nodes: Lists[field], after: after);
    }

    private static string ListSelection(string field, string nodes, string after)
    {
        return field + "(first:100" + after + "){" + nodes + " " + PAGE + "}";
    }

    // The head commit's checks: the commit's id is read too, so a push while the checks are paged is noticed
    private static string RollupSelection(string after)
    {
        return STATUS_CHECK_ROLLUP
            + ":commits(last:1){nodes{commit{oid statusCheckRollup{contexts(first:100"
            + after
            + "){"
            + CHECK_NODES
            + " "
            + PAGE
            + "}}}}}";
    }
}
