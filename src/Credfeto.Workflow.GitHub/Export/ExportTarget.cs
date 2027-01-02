using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;

namespace Credfeto.Workflow.GitHub.Export;

// One item being exported: a pull request, or an issue (which, as gh issue view allows, may also be a pull request)
[DebuggerDisplay("{Reference}")]
internal sealed class ExportTarget
{
    private const string HEADER = "query($owner:String!,$repo:String!,$number:Int!";

    private ExportTarget(string owner, string name, int number, bool pullRequest)
    {
        this.Owner = owner;
        this.Name = name;
        this.Number = number;
        this.PullRequest = pullRequest;
        this.Reference = owner + "/" + name + "#" + number.ToString(CultureInfo.InvariantCulture);
    }

    public string Owner { get; }

    public string Name { get; }

    public int Number { get; }

    public bool PullRequest { get; }

    public string Reference { get; }

    // The field of the repository the item is read from
    public string Kind => this.PullRequest ? "pullRequest" : "issueOrPullRequest";

    public static ExportTarget For(string repository, int number, bool pullRequest)
    {
        // The repository has been validated, so it has exactly one separator between a non-empty owner and name
        int separator = repository.IndexOf('/', StringComparison.Ordinal);

        return new(
            owner: repository[..separator],
            name: repository[(separator + 1)..],
            number: number,
            pullRequest: pullRequest
        );
    }

    public string ItemQuery(IReadOnlyList<string> fields)
    {
        string selection = string.Join(separator: ' ', values: fields.Select(ExportFields.Selection));

        return HEADER + "){repository(owner:$owner,name:$repo){" + this.Wrap(selection) + "}}";
    }

    public string PageQuery(string field)
    {
        return HEADER
            + ",$after:String!){repository(owner:$owner,name:$repo){"
            + this.Wrap(ExportFields.PageSelection(field))
            + "}}";
    }

    public Exception NotFound(Exception innerException)
    {
        return this.PullRequest
            ? new PullRequestNotFoundException(
                message: $"pull request {this.Reference} was not found",
                innerException: innerException
            )
            : new IssueNotFoundException(
                message: $"issue {this.Reference} was not found",
                innerException: innerException
            );
    }

    public Exception Incomplete()
    {
        return this.PullRequest
            ? new PullRequestViewFailedException(this.IncompleteMessage())
            : new IssueViewFailedException(this.IncompleteMessage());
    }

    public Exception Incomplete(Exception innerException)
    {
        return this.PullRequest
            ? new PullRequestViewFailedException(message: this.IncompleteMessage(), innerException: innerException)
            : new IssueViewFailedException(message: this.IncompleteMessage(), innerException: innerException);
    }

    private string IncompleteMessage()
    {
        return (this.PullRequest ? "the pull request " : "the issue ")
            + this.Reference
            + " could not be read completely";
    }

    // An issue number can name a pull request, so the fields are asked of whichever it is; both have each issue field
    private string Wrap(string selection)
    {
        return this.PullRequest
            ? "pullRequest(number:$number){" + selection + "}"
            : "issueOrPullRequest(number:$number){...on Issue{" + selection + "} ...on PullRequest{" + selection + "}}";
    }
}
