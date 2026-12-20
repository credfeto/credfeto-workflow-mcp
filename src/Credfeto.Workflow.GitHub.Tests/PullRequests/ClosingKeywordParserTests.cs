using System;
using System.Collections.Generic;
using System.Globalization;
using Credfeto.Workflow.GitHub.PullRequests;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.PullRequests;

public sealed class ClosingKeywordParserTests : TestBase
{
    // Sorted in the order GitHub documents them
    private static readonly IReadOnlyList<string> Keywords =
    [
        "close",
        "closes",
        "closed",
        "fix",
        "fixes",
        "fixed",
        "resolve",
        "resolves",
        "resolved",
    ];

    [Fact]
    public static void TheRegexHasATimeout()
    {
        Assert.Equal(expected: TimeSpan.FromSeconds(1), actual: ClosingKeywordParser.ClosingReference().MatchTimeout);
    }

    [Fact]
    public static void EveryKeywordInAnyCaseWithOrWithoutAColonIsRead()
    {
        // Sorted by how the keyword is written
        IReadOnlyList<Func<string, string>> spellings =
        [
            keyword => keyword,
            keyword => keyword.ToUpperInvariant(),
            keyword => char.ToUpperInvariant(keyword[0]) + keyword[1..],
        ];

        // Sorted by length
        IReadOnlyList<string> separators = [" ", "\t", ": ", ":\t", "  "];

        int issue = 1;

        foreach (string keyword in Keywords)
        {
            foreach (Func<string, string> spelling in spellings)
            {
                foreach (string separator in separators)
                {
                    string body =
                        "Some text\n"
                        + spelling(keyword)
                        + separator
                        + "#"
                        + issue.ToString(CultureInfo.InvariantCulture);
                    IReadOnlyList<int> expected = [issue];

                    Assert.Equal(expected: expected, actual: ClosingKeywordParser.Parse(body));
                    ++issue;
                }
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("## Summary\n\nNo issue here.")]
    [InlineData("Related to #218")]
    [InlineData("See #218")]
    [InlineData("#218")]
    [InlineData("prefixes #218")]
    [InlineData("unfixed #218")]
    [InlineData("closes_ #218")]
    [InlineData("closing #218")]
    [InlineData("closes#218")]
    [InlineData("closes:#218")]
    [InlineData("closes\n#218")]
    [InlineData("closes # 218")]
    [InlineData("closes #218a")]
    [InlineData("closes #218_")]
    [InlineData("closes #0")]
    [InlineData("closes #00")]
    [InlineData("closes #2147483648")]
    [InlineData("closes #99999999999999999999")]
    [InlineData("Closes credfeto/other#218")]
    [InlineData("Closes credfeto/credfeto-workflow-mcp#218")]
    [InlineData("Closes https://github.com/credfeto/credfeto-workflow-mcp/issues/218")]
    public static void TextWithNoClosingKeywordBeforeAShortIssueReferenceIsEmpty(string body)
    {
        Assert.Empty(ClosingKeywordParser.Parse(body));
    }

    [Theory]
    [InlineData("Closes #218", 218)]
    [InlineData("Closes #218.", 218)]
    [InlineData("Closes #218, thanks", 218)]
    [InlineData("(fixes #7)", 7)]
    [InlineData("- Resolves: #42\n", 42)]
    [InlineData("Closes #0218", 218)]
    [InlineData("Closes #2147483647", int.MaxValue)]
    public static void OneClosedIssueIsRead(string body, int expected)
    {
        IReadOnlyList<int> issues = [expected];

        Assert.Equal(expected: issues, actual: ClosingKeywordParser.Parse(body));
    }

    [Fact]
    public static void IssuesAreReadInTheOrderTheyAppearWithoutDuplicates()
    {
        IReadOnlyList<int> expected = [300, 218, 12];

        IReadOnlyList<int> issues = ClosingKeywordParser.Parse(
            "## Summary\n\nCloses #300\nFixes #218\ncloses #300\nRelated to #5\nResolves #12"
        );

        Assert.Equal(expected: expected, actual: issues);
    }
}
