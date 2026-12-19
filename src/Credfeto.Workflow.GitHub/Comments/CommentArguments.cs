using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.BodyRules;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Leaks;
using Credfeto.Workflow.GitHub.Validation;

namespace Credfeto.Workflow.GitHub.Comments;

// Shared so adding, viewing and editing a comment name and refuse the same arguments in the same words
internal static class CommentArguments
{
    public const string PR_PARAMETER = "pr";

    public const string ISSUE_PARAMETER = "issue";

    private const string EMPTY_BODY = "the body is empty";

    private const string APPROVAL_KEYWORD_RULE = "approval keyword";

    // Whitespace and invisible characters alone would show as an empty comment on GitHub
    public static void CheckBodyIsVisible(string body)
    {
        if (!TitleValidator.HasVisibleText(body))
        {
            throw new ParameterValidationException(EMPTY_BODY) { ParameterName = nameof(body), Rule = EMPTY_BODY };
        }
    }

    public static int IssueNumber(int? issue)
    {
        return issue switch
        {
            null => throw ParameterValidationException.For(parameterName: ISSUE_PARAMETER, rule: "must be given"),
            > 0 => issue.Value,
            _ => throw ParameterValidationException.For(parameterName: ISSUE_PARAMETER, rule: "must be above 0"),
        };
    }

    // A pull request's conversation comments are issue comments, so either names the same number space
    public static int TargetNumber(int? pullRequest, int? issue)
    {
        if (pullRequest.HasValue == issue.HasValue)
        {
            throw ParameterValidationException.For(
                parameterName: PR_PARAMETER,
                rule: "exactly one of pr or issue must be given"
            );
        }

        (int number, string parameterName) = pullRequest is { } pullRequestNumber
            ? (pullRequestNumber, PR_PARAMETER)
            : (issue.GetValueOrDefault(), ISSUE_PARAMETER);

        return number > 0
            ? number
            : throw ParameterValidationException.For(parameterName: parameterName, rule: "must be above 0");
    }

    public static ParameterValidationException NotAnIssue()
    {
        return ParameterValidationException.For(
            parameterName: ISSUE_PARAMETER,
            rule: "must be an issue, not a pull request"
        );
    }

    // Null when the body may be written; otherwise the rule it broke and, for a rule that applies to one line, the line
    public static async ValueTask<CommentBodyRefusal?> CheckBodyAsync(
        ILeakChecker leakChecker,
        string validRepository,
        string body,
        CancellationToken cancellationToken
    )
    {
        LeakRefusal? leak = leakChecker.CheckBody(body)
            ?? await leakChecker.CheckRepositoryReferencesAsync(
                repository: validRepository,
                subject: LeakSubject.BODY,
                text: body,
                cancellationToken: cancellationToken
            );

        if (leak is not null)
        {
            return new(Rule: LeakRuleNames.Name(leak.Rule), LineNumber: leak.LineNumber);
        }

        // Such a comment could be read as a human approving a plan; quoting a human's own words is allowed
        return ApprovalKeywordMatcher.FindFirstKeywordLine(body) is { } approval
            ? new(Rule: APPROVAL_KEYWORD_RULE, LineNumber: approval.LineNumber)
            : null;
    }
}
