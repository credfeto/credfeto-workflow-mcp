using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Http;

namespace Credfeto.Workflow.GitHub.Issues;

// Turns upstream comments into the tool's output, refusing any comment with a missing or malformed required field
[DebuggerDisplay("{_reference}")]
internal sealed class IssueCommentsProjector
{
    public const string TIMESTAMP_FORMAT = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    private const int MAX_COMMENTS = 100;

    internal const string BOT_SUFFIX = "[bot]";

    private readonly string _reference;

    public IssueCommentsProjector(string reference)
    {
        this._reference = reference;
    }

    public static bool TryParseTimestamp(string value, out DateTime timestamp)
    {
        return DateTime.TryParseExact(
            s: value,
            format: TIMESTAMP_FORMAT,
            provider: CultureInfo.InvariantCulture,
            style: DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            result: out timestamp
        );
    }

    // Every comment, oldest first, with its body exactly as GitHub holds it
    public IReadOnlyList<IssueViewComment> ProjectWhole(IReadOnlyList<IssueCommentResponse?> responses)
    {
        return [.. responses.Select(response => this.WholeComment(response ?? throw this.Incomplete()).Comment)];
    }

    // The matching comments, oldest first, keeping only the most recent when more match than can be returned
    public (IReadOnlyList<IssueViewComment> Comments, IssueCommentsSummary Summary) ProjectRecent(
        IReadOnlyList<IssueCommentResponse?> responses,
        DateTime? since,
        string? author
    )
    {
        IReadOnlyList<IssueViewComment> matched =
        [
            .. responses
                .Select(response => this.WholeComment(response ?? throw this.Incomplete()))
                .Where(comment => Matches(comment: comment, since: since, author: author))
                .Select(comment => comment.Comment),
        ];

        IReadOnlyList<IssueViewComment> kept =
            matched.Count > MAX_COMMENTS ? [.. matched.Skip(matched.Count - MAX_COMMENTS)] : matched;

        return (
            kept,
            new(
                Printed: kept.Count,
                Matched: matched.Count,
                Total: responses.Count,
                Omitted: matched.Count - kept.Count
            )
        );
    }

    private (IssueViewComment Comment, DateTime Created) WholeComment(IssueCommentResponse response)
    {
        string createdAt = this.Header(response.CreatedAt);

        if (!TryParseTimestamp(value: createdAt, out DateTime created))
        {
            throw this.Incomplete();
        }

        return (
            new(
                Id: this.Id(response.Id),
                Author: this.Author(response.User),
                Association: this.Header(response.AuthorAssociation),
                CreatedAt: createdAt,
                UpdatedAt: this.Timestamp(response.UpdatedAt),
                Body: response.Body ?? throw this.Incomplete()
            ),
            created
        );
    }

    private string Timestamp(string? value)
    {
        string timestamp = this.Header(value);

        return TryParseTimestamp(value: timestamp, out _) ? timestamp : throw this.Incomplete();
    }

    private static bool Matches((IssueViewComment Comment, DateTime Created) comment, DateTime? since, string? author)
    {
        return (since is null || comment.Created >= since.Value)
            && (author is null || StringComparer.OrdinalIgnoreCase.Equals(x: comment.Comment.Author, y: author));
    }

    private string Id(long? value)
    {
        return value is > 0 ? value.Value.ToString(CultureInfo.InvariantCulture) : throw this.Incomplete();
    }

    // A deleted account leaves no author, which is reported as an empty author rather than refused
    private string Author(IssueCommentUserResponse? user)
    {
        if (user is null)
        {
            return string.Empty;
        }

        string login = this.Header(user.Login);

        return this.Header(user.Type) switch
        {
            "User" => login,
            "Bot" => "app/" + StripBotSuffix(login),
            string type => type.ToLowerInvariant() + "/" + login,
        };
    }

    internal static string StripBotSuffix(string login)
    {
        return login.EndsWith(value: BOT_SUFFIX, comparisonType: StringComparison.Ordinal)
            ? login[..^BOT_SUFFIX.Length]
            : login;
    }

    // Header values are printed one per line, so anything that could start a new line is flattened to a space
    private string Header(string? value)
    {
        if (value is null)
        {
            throw this.Incomplete();
        }

        return UpstreamText.ReplaceLineBreaking(value);
    }

    private Exception Incomplete()
    {
        return IssueCommentsFailure.Incomplete(this._reference);
    }
}
