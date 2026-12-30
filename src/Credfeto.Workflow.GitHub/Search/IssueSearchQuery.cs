using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;

namespace Credfeto.Workflow.GitHub.Search;

public static class IssueSearchQuery
{
    public const int DEFAULT_LIMIT = 30;
    public const int MAX_LIMIT = 100;

    private const string LIMIT_RULE = "it must be a whole number from 1 to 100";

    public static IssueSearchState State(string? value, string parameterName)
    {
        return value switch
        {
            null or "" or "open" => IssueSearchState.OPEN,
            "closed" => IssueSearchState.CLOSED,
            "all" => IssueSearchState.ALL,
            _ => throw ParameterValidationException.For(
                parameterName: parameterName,
                rule: "it must be open, closed or all"
            ),
        };
    }

    public static int Limit(int value, string parameterName)
    {
        return value is >= 1 and <= MAX_LIMIT
            ? value
            : throw ParameterValidationException.For(parameterName: parameterName, rule: LIMIT_RULE);
    }

    // The repository and type qualifiers are always added here, after the words, so the caller's text can never
    // choose them
    public static string Build(string repository, string words, IssueSearchState state, bool titleOnly)
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));
        string scope = titleOnly ? "in:title" : "in:title,body";
        string query = $"{scope} {words} repo:{validRepository} type:issue";

        return state switch
        {
            IssueSearchState.OPEN => query + " state:open",
            IssueSearchState.CLOSED => query + " state:closed",
            _ => query,
        };
    }
}
