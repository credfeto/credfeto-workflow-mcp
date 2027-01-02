using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Credfeto.Workflow.GitHub.Export;

// The JSON gh pr view and gh issue view printed for --json fields (gh 2.106.1 api/export_pr.go and the structs it
// marshals): each field's GraphQL answer reshaped as gh reshaped it, a null where gh's Go string held it printed as "",
// a null number as 0, a null time as Go's zero time, and a map's keys in name order, as Go prints them
internal static class ExportShapes
{
    private const string ZERO_TIME = "0001-01-01T00:00:00Z";

    private const string TYPE_NAME = "__typename";

    private static readonly Shaped[] AssigneeSpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "login", Source: "login", Form: Form.TEXT),
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "databaseId", Source: "databaseId", Form: Form.NUMBER),
    ];

    private static readonly Shaped[] LabelSpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "description", Source: "description", Form: Form.TEXT),
        new(Output: "color", Source: "color", Form: Form.TEXT),
    ];

    private static readonly Shaped[] MilestoneSpec =
    [
        new(Output: "number", Source: "number", Form: Form.NUMBER),
        new(Output: "title", Source: "title", Form: Form.TEXT),
        new(Output: "description", Source: "description", Form: Form.TEXT),
        new(Output: "dueOn", Source: "dueOn", Form: Form.AS_IS),
    ];

    private static readonly Shaped[] FileSpec =
    [
        new(Output: "path", Source: "path", Form: Form.TEXT),
        new(Output: "additions", Source: "additions", Form: Form.NUMBER),
        new(Output: "deletions", Source: "deletions", Form: Form.NUMBER),
        new(Output: "changeType", Source: "changeType", Form: Form.TEXT),
    ];

    private static readonly Shaped[] CommitAuthorSpec =
    [
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "email", Source: "email", Form: Form.TEXT),
        new(Output: "id", Source: "user.id", Form: Form.TEXT),
        new(Output: "login", Source: "user.login", Form: Form.TEXT),
    ];

    private static readonly Shaped[] CommitSpec =
    [
        new(Output: "oid", Source: "oid", Form: Form.TEXT),
        new(Output: "messageHeadline", Source: "messageHeadline", Form: Form.TEXT),
        new(Output: "messageBody", Source: "messageBody", Form: Form.TEXT),
        new(Output: "committedDate", Source: "committedDate", Form: Form.TIME),
        new(Output: "authoredDate", Source: "authoredDate", Form: Form.TIME),
    ];

    private static readonly Shaped[] CheckRunSpec =
    [
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "workflowName", Source: "checkSuite.workflowRun.workflow.name", Form: Form.TEXT),
        new(Output: "status", Source: "status", Form: Form.TEXT),
        new(Output: "conclusion", Source: "conclusion", Form: Form.TEXT),
        new(Output: "startedAt", Source: "startedAt", Form: Form.TIME),
        new(Output: "completedAt", Source: "completedAt", Form: Form.TIME),
        new(Output: "detailsUrl", Source: "detailsUrl", Form: Form.TEXT),
    ];

    private static readonly Shaped[] StatusContextSpec =
    [
        new(Output: "context", Source: "context", Form: Form.TEXT),
        new(Output: "state", Source: "state", Form: Form.TEXT),
        new(Output: "targetUrl", Source: "targetUrl", Form: Form.TEXT),
        new(Output: "startedAt", Source: "createdAt", Form: Form.TIME),
    ];

    private static readonly Shaped[] ClosingIssueSpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "number", Source: "number", Form: Form.NUMBER),
        new(Output: "url", Source: "url", Form: Form.TEXT),
    ];

    private static readonly Shaped[] RepositorySpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "name", Source: "name", Form: Form.TEXT),
    ];

    private static readonly Shaped[] OwnerSpec =
    [
        new(Output: "id", Source: "owner.id", Form: Form.TEXT),
        new(Output: "login", Source: "owner.login", Form: Form.TEXT),
    ];

    // The requested fields in name order; lists holds every list read to the end, and no entry for the checks of a
    // pull request without a commit
    public static JsonObject Export(
        JsonNode item,
        IReadOnlyList<string> fields,
        IReadOnlyDictionary<string, IReadOnlyList<JsonNode>> lists
    )
    {
        return Sorted(
            fields.Select(field =>
            {
                JsonNode? value = Field(item: item, field: field, lists: lists);

                return Property(name: field, value: value);
            })
        );
    }

    private static JsonNode? Field(
        JsonNode item,
        string field,
        IReadOnlyDictionary<string, IReadOnlyList<JsonNode>> lists
    )
    {
        JsonNode? value = ExportJson.Field(node: item, name: field);

        return field switch
        {
            ExportFields.STATUS_CHECK_ROLLUP => lists.TryGetValue(key: field, out IReadOnlyList<JsonNode>? checks)
                ? Array(nodes: checks, shape: Check)
                : null,
            ExportFields.AUTHOR => Author(value),
            ExportFields.MILESTONE => value is JsonObject ? Shape(node: value, spec: MilestoneSpec) : null,
            ExportFields.AUTO_MERGE_REQUEST => value is JsonObject ? AutoMerge(value) : null,
            ExportFields.REVIEW_DECISION => Text(value),
            _ when lists.TryGetValue(key: field, out IReadOnlyList<JsonNode>? nodes) => List(
                field: field,
                nodes: nodes
            ),
            _ => value?.DeepClone(),
        };
    }

    private static JsonArray List(string field, IReadOnlyList<JsonNode> nodes)
    {
        return field switch
        {
            ExportFields.COMMENTS => Array(nodes: nodes, shape: Comment),
            ExportFields.REVIEWS => Array(nodes: nodes, shape: Review),
            ExportFields.CLOSING_ISSUES => Array(nodes: nodes, shape: ClosingIssue),
            ExportFields.ASSIGNEES => Array(nodes: nodes, shape: static node => Shape(node: node, spec: AssigneeSpec)),
            ExportFields.LABELS => Array(nodes: nodes, shape: static node => Shape(node: node, spec: LabelSpec)),
            ExportFields.FILES => Array(nodes: nodes, shape: static node => Shape(node: node, spec: FileSpec)),
            ExportFields.COMMITS => Array(nodes: nodes, shape: Commit),
            _ => ReviewRequests(nodes),
        };
    }

    private static JsonArray Array(IReadOnlyList<JsonNode> nodes, Func<JsonNode, JsonNode> shape)
    {
        return [.. nodes.Select(shape)];
    }

    private static JsonNode Comment(JsonNode node)
    {
        JsonNode minimizedReason = TextAt(node, "minimizedReason");
        List<KeyValuePair<string, JsonNode?>> properties =
        [
            Copy(node: node, name: "id"),
            Property(name: "author", value: Login(node)),
            Copy(node: node, name: "authorAssociation"),
            Copy(node: node, name: "body"),
            Copy(node: node, name: "createdAt"),
            Copy(node: node, name: "includesCreatedEdit"),
            Copy(node: node, name: "isMinimized"),
            Property(name: "minimizedReason", value: minimizedReason),
            Property(name: "reactionGroups", value: Reactions(node)),
        ];

        // gh leaves out an empty url
        if (ExportJson.TextAt(node, "url") is { Length: > 0 } url)
        {
            KeyValuePair<string, JsonNode?> urlProperty = Property(name: "url", value: TextValue(url));
            properties.Add(urlProperty);
        }

        KeyValuePair<string, JsonNode?> viewerDidAuthor = Copy(node: node, name: "viewerDidAuthor");
        properties.Add(viewerDidAuthor);

        return new JsonObject(properties);
    }

    private static JsonNode Review(JsonNode node)
    {
        JsonNode oid = TextAt(node, "commit", "oid");

        return new JsonObject([
            Copy(node: node, name: "id"),
            Property(name: "author", value: Login(node)),
            Copy(node: node, name: "authorAssociation"),
            Copy(node: node, name: "body"),
            Copy(node: node, name: "submittedAt"),
            Property(name: "includesCreatedEdit", value: JsonValue.Create(false)),
            Property(name: "reactionGroups", value: Reactions(node)),
            Copy(node: node, name: "state"),
            Property(name: "commit", value: new JsonObject([Property(name: "oid", value: oid)])),
        ]);
    }

    // gh's CommentAuthor: the login alone, "" for a deleted account
    private static JsonObject Login(JsonNode node)
    {
        JsonNode login = TextAt(node, "author", "login");

        return new([Property(name: "login", value: login)]);
    }

    // gh's Author: an account without an id is an App, its login prefixed with app/
    private static JsonObject Author(JsonNode? author)
    {
        string id = ExportJson.TextAt(author, "id") ?? string.Empty;
        string login = ExportJson.TextAt(author, "login") ?? string.Empty;
        JsonNode name = TextAt(author, "name");

        return id.Length == 0
            ? Sorted([
                Property(name: "is_bot", value: JsonValue.Create(true)),
                Property(name: "login", value: TextValue("app/" + login)),
            ])
            : Sorted([
                Property(name: "id", value: TextValue(id)),
                Property(name: "is_bot", value: JsonValue.Create(false)),
                Property(name: "login", value: TextValue(login)),
                Property(name: "name", value: name),
            ]);
    }

    private static JsonObject AutoMerge(JsonNode request)
    {
        JsonNode mergeMethod = TextAt(request, "mergeMethod");

        return new([
            Copy(node: request, name: "authorEmail"),
            Copy(node: request, name: "commitBody"),
            Copy(node: request, name: "commitHeadline"),
            Property(name: "mergeMethod", value: mergeMethod),
            Copy(node: request, name: "enabledAt"),
            Property(name: "enabledBy", value: Author(ExportJson.Field(node: request, name: "enabledBy"))),
        ]);
    }

    // Users and teams only, as gh exported them (a Bot reviewer is left out)
    private static JsonArray ReviewRequests(IReadOnlyList<JsonNode> nodes)
    {
        return
        [
            .. nodes
                .Select(static node => ExportJson.Field(node: node, name: "requestedReviewer"))
                .Select(ReviewRequest)
                .OfType<JsonNode>(),
        ];
    }

    private static JsonObject? ReviewRequest(JsonNode? reviewer)
    {
        string? type = ExportJson.TextAt(reviewer, TYPE_NAME);
        JsonNode login = TextAt(reviewer, "login");
        JsonNode name = TextAt(reviewer, "name");

        return type switch
        {
            "User" => Sorted([
                Property(name: TYPE_NAME, value: TextValue(type)),
                Property(name: "login", value: login),
            ]),
            "Team" => Sorted([
                Property(name: TYPE_NAME, value: TextValue(type)),
                Property(name: "name", value: name),
                Property(name: "slug", value: TextValue(TeamSlug(reviewer))),
            ]),
            _ => null,
        };
    }

    // gh names a team organisation/slug
    private static string TeamSlug(JsonNode? reviewer)
    {
        string organisation = ExportJson.TextAt(reviewer, "organization", "login") ?? string.Empty;
        string slug = ExportJson.TextAt(reviewer, "slug") ?? string.Empty;

        return organisation + "/" + slug;
    }

    private static JsonNode Commit(JsonNode node)
    {
        JsonNode? commit = ExportJson.Field(node: node, name: "commit");
        JsonNode? authorList = ExportJson.Field(node: commit, name: "authors");
        IReadOnlyList<JsonNode> authors = Nodes(authorList);
        JsonArray shapedAuthors = Array(nodes: authors, shape: CommitAuthor);

        return Sorted([.. Properties(node: commit, spec: CommitSpec), Property(name: "authors", value: shapedAuthors)]);
    }

    private static JsonNode CommitAuthor(JsonNode author)
    {
        IReadOnlyList<KeyValuePair<string, JsonNode?>> properties = Properties(node: author, spec: CommitAuthorSpec);

        return Sorted(properties);
    }

    // A connection's nodes, none when it has none
    private static IReadOnlyList<JsonNode> Nodes(JsonNode? connection)
    {
        return ExportJson.Field(node: connection, name: "nodes") is JsonArray nodes
            ? [.. nodes.OfType<JsonNode>()]
            : [];
    }

    private static JsonNode Check(JsonNode node)
    {
        string type = ExportJson.TextAt(node, TYPE_NAME) ?? string.Empty;
        Shaped[] spec = StringComparer.Ordinal.Equals(x: type, y: "CheckRun") ? CheckRunSpec : StatusContextSpec;

        return Sorted([Property(name: TYPE_NAME, value: TextValue(type)), .. Properties(node: node, spec: spec)]);
    }

    private static JsonNode ClosingIssue(JsonNode node)
    {
        JsonNode? repository = ExportJson.Field(node: node, name: "repository");
        JsonObject shapedRepository = Sorted([
            .. Properties(node: repository, spec: RepositorySpec),
            Property(name: "owner", value: Sorted(Properties(node: repository, spec: OwnerSpec))),
        ]);

        return Sorted([
            .. Properties(node: node, spec: ClosingIssueSpec),
            Property(name: "repository", value: shapedRepository),
        ]);
    }

    // The fields in the spec's order, each from its source path in the form gh's Go type gave it
    private static JsonObject Shape(JsonNode node, Shaped[] spec)
    {
        return new(Properties(node: node, spec: spec));
    }

    private static IReadOnlyList<KeyValuePair<string, JsonNode?>> Properties(JsonNode? node, Shaped[] spec)
    {
        return
        [
            .. spec.Select(field =>
            {
                JsonNode? value = ExportJson.Path(node, field.Source.Split('.'));

                return Property(
                    name: field.Output,
                    value: field.Form switch
                    {
                        Form.TEXT => Text(value),
                        Form.NUMBER => Number(value),
                        Form.TIME => Time(value),
                        _ => value?.DeepClone(),
                    }
                );
            }),
        ];
    }

    // gh's ReactionGroups: only the reactions someone gave
    private static JsonArray Reactions(JsonNode node)
    {
        return ExportJson.Field(node: node, name: "reactionGroups") is JsonArray groups
            ?
            [
                .. groups
                    .OfType<JsonNode>()
                    .Where(static group => ExportJson.IntegerAt(group, "users", "totalCount") > 0)
                    .Select(static group => group.DeepClone()),
            ]
            : [];
    }

    private static KeyValuePair<string, JsonNode?> Copy(JsonNode node, string name)
    {
        return Property(name: name, value: ExportJson.Field(node: node, name: name)?.DeepClone());
    }

    private static KeyValuePair<string, JsonNode?> Property(string name, JsonNode? value)
    {
        return new(key: name, value: value);
    }

    // A Go string: null, or anything that is not a string, prints as ""
    private static JsonNode Text(JsonNode? value)
    {
        string text = ExportJson.Text(value) ?? string.Empty;

        return TextValue(text);
    }

    // A Go number: null prints as 0
    private static JsonNode Number(JsonNode? value)
    {
        return value is JsonValue number && number.GetValueKind() == JsonValueKind.Number
            ? number.DeepClone()
            : JsonValue.Create(0);
    }

    // A Go string read from the node's field
    private static JsonNode TextAt(JsonNode? node, params string[] names)
    {
        string text = ExportJson.TextAt(node: node, names: names) ?? string.Empty;

        return TextValue(text);
    }

    // A Go time.Time: null prints as the zero time
    private static JsonNode Time(JsonNode? value)
    {
        string time = ExportJson.Text(value) ?? ZERO_TIME;

        return TextValue(time);
    }

    // A string value, never null for a string
    private static JsonNode TextValue(string value)
    {
        return JsonValue.Create(value);
    }

    private static JsonObject Sorted(IEnumerable<KeyValuePair<string, JsonNode?>> properties)
    {
        return new(properties.OrderBy(static property => property.Key, StringComparer.Ordinal));
    }

    // How gh's Go type held a field: a string (null as ""), a number (null as 0), a time (null as the zero time) or
    // the value as GitHub gave it
    private enum Form
    {
        TEXT,
        NUMBER,
        TIME,
        AS_IS,
    }

    // One exported field: its name, the path of the GraphQL field it comes from and its form
    [DebuggerDisplay("{Output}")]
    private readonly record struct Shaped(string Output, string Source, Form Form);
}
