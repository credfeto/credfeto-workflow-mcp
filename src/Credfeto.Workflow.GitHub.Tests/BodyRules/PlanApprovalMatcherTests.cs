using Credfeto.Workflow.GitHub.BodyRules;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.BodyRules;

public sealed class PlanApprovalMatcherTests : TestBase
{
    // Built from fragments so this file does not itself read as a plan sign-off when quoted in a review
    private const string PLAN_KEYWORD = "appro" + "ved";
    private const string SHORT_KEYWORD = "lg" + "tm";

    [Theory]
    [InlineData(PLAN_KEYWORD)]
    [InlineData("APPRO" + "VED")]
    [InlineData(SHORT_KEYWORD)]
    [InlineData("LG" + "TM")]
    [InlineData("Looks good, " + PLAN_KEYWORD + ".")]
    [InlineData("**" + PLAN_KEYWORD + "**")]
    [InlineData("_" + SHORT_KEYWORD + "_")]
    [InlineData(PLAN_KEYWORD + "\r")]
    [InlineData("Thanks\n" + PLAN_KEYWORD)]
    [InlineData("> quoted\n" + PLAN_KEYWORD)]
    [InlineData("`code` " + PLAN_KEYWORD)]
    [InlineData("```\ncode\n```\n" + PLAN_KEYWORD)]
    [InlineData("~~~\ncode\n~~~\n" + PLAN_KEYWORD)]
    [InlineData("````\n```\n````\n" + PLAN_KEYWORD)]
    [InlineData("```\ncode\n```  \n" + PLAN_KEYWORD)]
    [InlineData("   " + PLAN_KEYWORD)]
    public static void PlainProseKeywordApproves(string body)
    {
        Assert.True(condition: PlanApprovalMatcher.IsApproval(body), userMessage: body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Looks fine")]
    [InlineData("un" + PLAN_KEYWORD)]
    [InlineData(PLAN_KEYWORD + "ness")]
    [InlineData(PLAN_KEYWORD + "_by")]
    [InlineData("> " + PLAN_KEYWORD)]
    [InlineData("   > " + SHORT_KEYWORD)]
    [InlineData("`" + PLAN_KEYWORD + "`")]
    [InlineData("``" + SHORT_KEYWORD + "``")]
    [InlineData("use `x " + PLAN_KEYWORD + " y` here")]
    [InlineData("```\n" + PLAN_KEYWORD + "\n```")]
    [InlineData("~~~\n" + PLAN_KEYWORD + "\n~~~")]
    [InlineData("```\n" + PLAN_KEYWORD)]
    [InlineData("````\n```\n" + PLAN_KEYWORD + "\n````")]
    [InlineData("```\n~~~\n" + PLAN_KEYWORD + "\n```")]
    [InlineData("```\n```text\n" + PLAN_KEYWORD + "\n```")]
    [InlineData("```csharp\n" + PLAN_KEYWORD + "\n```")]
    [InlineData("   ```\n" + PLAN_KEYWORD + "\n```")]
    [InlineData("    " + PLAN_KEYWORD)]
    [InlineData("\t" + PLAN_KEYWORD)]
    [InlineData("    > " + PLAN_KEYWORD)]
    public static void KeywordOutsideProseDoesNotApprove(string body)
    {
        Assert.False(condition: PlanApprovalMatcher.IsApproval(body), userMessage: body);
    }

    [Theory]
    [InlineData(PLAN_KEYWORD + "?")]
    [InlineData("Is this " + PLAN_KEYWORD + "? Thanks")]
    [InlineData("not " + PLAN_KEYWORD)]
    [InlineData("Not yet " + PLAN_KEYWORD)]
    [InlineData("no, " + SHORT_KEYWORD + " is premature")]
    [InlineData("never " + PLAN_KEYWORD)]
    [InlineData("cannot say " + PLAN_KEYWORD)]
    [InlineData(PLAN_KEYWORD + " pending tests")]
    [InlineData("awaiting " + PLAN_KEYWORD)]
    [InlineData(PLAN_KEYWORD + " until the review")]
    [InlineData(PLAN_KEYWORD + " unless CI fails")]
    [InlineData(PLAN_KEYWORD + " once the tests pass")]
    [InlineData(PLAN_KEYWORD + " if the tests pass")]
    [InlineData("almost " + PLAN_KEYWORD)]
    [InlineData("nearly " + PLAN_KEYWORD)]
    [InlineData("partially " + PLAN_KEYWORD)]
    [InlineData("I don't think it is " + PLAN_KEYWORD)]
    [InlineData("I don’t think it is " + PLAN_KEYWORD)]
    [InlineData("It isn't " + PLAN_KEYWORD)]
    [InlineData("NOT " + PLAN_KEYWORD)]
    public static void QuestionOrNegationOnTheLineDoesNotApprove(string body)
    {
        Assert.False(condition: PlanApprovalMatcher.IsApproval(body), userMessage: body);
    }

    [Theory]
    [InlineData("nothing here\n" + PLAN_KEYWORD)]
    [InlineData("not sure about step 2\n" + PLAN_KEYWORD)]
    [InlineData("any questions?\n" + SHORT_KEYWORD)]
    [InlineData("knot " + PLAN_KEYWORD)]
    [InlineData("notable: " + PLAN_KEYWORD)]
    [InlineData("`is it ok?` " + PLAN_KEYWORD + "?\n" + PLAN_KEYWORD)]
    public static void QuestionOrNegationOnAnotherLineOrInsideAWordStillApproves(string body)
    {
        Assert.True(condition: PlanApprovalMatcher.IsApproval(body), userMessage: body);
    }
}
