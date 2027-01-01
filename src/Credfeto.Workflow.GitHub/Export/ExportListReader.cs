using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Credfeto.Workflow.GitHub.PullRequests;

namespace Credfeto.Workflow.GitHub.Export;

// Gathers one list page by page, refusing anything that shows it changed or was cut short while it was read
[DebuggerDisplay("Nodes={Nodes.Count}")]
internal sealed class ExportListReader
{
    private readonly HashSet<string> _cursors = [with(StringComparer.Ordinal)];
    private readonly List<JsonNode> _nodes = [];
    private readonly ExportTarget _target;
    private int? _total;

    public ExportListReader(ExportTarget target)
    {
        this._target = target;
    }

    public IReadOnlyList<JsonNode> Nodes => this._nodes;

    // Takes one page and returns the cursor of the next, or null once every node has been read
    public string? Accept(JsonNode? connection)
    {
        int? totalCount = ExportJson.IntegerAt(connection, "totalCount");
        bool? more = ExportJson.BooleanAt(connection, "pageInfo", "hasNextPage");
        JsonNode? listed = ExportJson.Field(node: connection, name: "nodes");

        if (
            connection is not JsonObject
            || totalCount is not { } total
            || total < 0
            || this._total is not null && this._total != total
            || more is not { } hasNextPage
            || listed is not JsonArray nodes
        )
        {
            throw this._target.Incomplete();
        }

        this._total = total;

        foreach (JsonNode? node in nodes)
        {
            // A node the token cannot read arrives as null, which would leave a gap in the list
            this._nodes.Add(node ?? throw this._target.Incomplete());
        }

        // More nodes than the total can only be checked against it, which Last does
        return hasNextPage && this._nodes.Count <= total
            ? this.NextCursor(nodes: nodes, connection: connection)
            : this.Last(total);
    }

    private string? Last(int total)
    {
        return this._nodes.Count == total ? null : throw this._target.Incomplete();
    }

    private string NextCursor(JsonArray nodes, JsonNode connection)
    {
        string? cursor = ExportJson.TextAt(connection, "pageInfo", "endCursor");

        // A page followed by another is always full, and a missing or repeated cursor must fail rather than loop
        return nodes.Count != ExportFields.PAGE_SIZE || !GraphQlCursor.IsValid(cursor) || !this._cursors.Add(cursor)
            ? throw this._target.Incomplete()
            : cursor;
    }
}
