using System.Collections.Generic;
using System.Linq;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Validation;

namespace Credfeto.Workflow.GitHub.Dependabot;

public static class DependabotAlertDismissArguments
{
    public const int MAX_ALERTS = 50;

    // GitHub refuses a dismissal comment longer than this
    public const int MAX_COMMENT_LENGTH = 280;

    private const string ALERTS_RULE = "it must name from 1 to 50 alerts";
    private const string ALERT_NUMBER_RULE = "every alert number must be above 0";
    private const string DUPLICATE_ALERT_RULE = "every alert must be named only once";

    private const string REASON_RULE = "it must be fix_started, inaccurate, no_bandwidth, not_used or tolerable_risk";

    private const string COMMENT_RULE = "it must be visible text of at most 280 characters, with no control characters";

    public static IReadOnlyList<int> Alerts(IReadOnlyList<int>? value, string parameterName)
    {
        if (value is null || value.Count is 0 or > MAX_ALERTS)
        {
            throw ParameterValidationException.For(parameterName: parameterName, rule: ALERTS_RULE);
        }

        if (value.Any(number => number <= 0))
        {
            throw ParameterValidationException.For(parameterName: parameterName, rule: ALERT_NUMBER_RULE);
        }

        // A repeated number would read the alert twice and report it twice, once as dismissed and once as already
        // dismissed, which hides that the caller asked for it more than once
        if (value.ToHashSet().Count != value.Count)
        {
            throw ParameterValidationException.For(parameterName: parameterName, rule: DUPLICATE_ALERT_RULE);
        }

        return value;
    }

    // The reasons GitHub accepts for a dismissal
    public static string Reason(string value, string parameterName)
    {
        return value switch
        {
            // Sort order: alphabetical, ascending
            "fix_started" or "inaccurate" or "no_bandwidth" or "not_used" or "tolerable_risk" => value,
            _ => throw ParameterValidationException.For(parameterName: parameterName, rule: REASON_RULE),
        };
    }

    public static string Comment(string value, string parameterName)
    {
        return TitleValidator.IsValidText(value: value, maxLength: MAX_COMMENT_LENGTH)
            ? value
            : throw ParameterValidationException.For(parameterName: parameterName, rule: COMMENT_RULE);
    }

    // No package means every alert is dismissed whatever its package
    public static string? Package(string? value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
