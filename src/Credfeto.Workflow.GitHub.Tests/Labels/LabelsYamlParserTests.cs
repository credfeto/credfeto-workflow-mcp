using System.Collections.Generic;
using System.Linq;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Labels;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Workflow.GitHub.Tests.Labels;

public sealed class LabelsYamlParserTests : TestBase
{
    [Fact]
    public static void TheTemplateShapeIsRead()
    {
        const string text = """
            # Labels the repository uses
            - name: "Bug"
              color: "d73a4a"
              description: "Generic bug fix"
            - name: 'Tech Debt'
              color: '30027a'
              description: 'Technical debt'
            """;

        IReadOnlyList<StandardLabel>? labels = LabelsYamlParser.Parse(text);

        Assert.Equal(
            expected:
            [
                new StandardLabel(Name: "Bug", Colour: "d73a4a", Description: "Generic bug fix"),
                new StandardLabel(Name: "Tech Debt", Colour: "30027a", Description: "Technical debt"),
            ],
            actual: labels
        );
    }

    [Fact]
    public static void PlainValuesCommentsAndADocumentStartAreRead()
    {
        const string text =
            "\uFEFF--- # labels\r\n"
            + "\r\n"
            + "- name: docs # the documentation label\r\n"
            + "  # a comment inside an entry\r\n"
            + "  color: '#ABCDEF' # upper case with a hash\r\n"
            + "  description: Documentation changes\r\n"
            + "- color: 123456\r\n"
            + "  name: \"No description\"   # trailing comment\r\n";

        IReadOnlyList<StandardLabel>? labels = LabelsYamlParser.Parse(text);

        Assert.Equal(
            expected:
            [
                new StandardLabel(Name: "docs", Colour: "abcdef", Description: "Documentation changes"),
                new StandardLabel(Name: "No description", Colour: "123456", Description: ""),
            ],
            actual: labels
        );
    }

    [Theory]
    [InlineData("description:", "")]
    [InlineData("description: # nothing", "")]
    [InlineData("description: 'it''s here'", "it's here")]
    [InlineData("description: \"a: b # c\"", "a: b # c")]
    [InlineData("description: a#b", "a#b")]
    public static void DescriptionValuesAreRead(string line, string expected)
    {
        IReadOnlyList<StandardLabel>? labels = LabelsYamlParser.Parse("- name: x\n  color: 000000\n  " + line + "\n");

        StandardLabel label = Assert.Single(labels!);
        Assert.Equal(expected: expected, actual: label.Description);
    }

    [Fact]
    public static void ANameIsTrimmed()
    {
        IReadOnlyList<StandardLabel>? labels = LabelsYamlParser.Parse("- name: ' spaced '\n  color: 000000\n");

        StandardLabel label = Assert.Single(labels!);
        Assert.Equal(expected: "spaced", actual: label.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("---")]
    [InlineData("# only a comment")]
    public static void AFileWithNoEntriesIsAnEmptyList(string text)
    {
        IReadOnlyList<StandardLabel>? labels = LabelsYamlParser.Parse(text);

        Assert.NotNull(labels);
        Assert.Empty(labels);
    }

    [Theory]
    [InlineData("name: x\ncolor: 000000\n")]
    [InlineData("- name: x\n")]
    [InlineData("- color: 000000\n")]
    [InlineData("- name: ''\n  color: 000000\n")]
    [InlineData("- name: x\n  color: 00000\n")]
    [InlineData("- name: x\n  color: 0000000\n")]
    [InlineData("- name: x\n  color: 00000g\n")]
    [InlineData("- name: x\n  color: 000000\n  colour: 000000\n")]
    [InlineData("- name: x\n  color: 000000\n  name: y\n")]
    [InlineData("- name: x\n  color:000000\n")]
    [InlineData("- name: x\ncolor: 000000\n")]
    [InlineData("- : x\n  color: 000000\n")]
    [InlineData("- name x\n  color: 000000\n")]
    [InlineData("- name: \"x\n  color: 000000\n")]
    [InlineData("- name: \"a\\\"b\"\n  color: 000000\n")]
    [InlineData("- name: \"x\" y\n  color: 000000\n")]
    [InlineData("- name: \"x\"# y\n  color: 000000\n")]
    [InlineData("- name: 'x\n  color: 000000\n")]
    [InlineData("- name: 'x' y\n  color: 000000\n")]
    [InlineData("- name: [x]\n  color: 000000\n")]
    [InlineData("- name: &anchor x\n  color: 000000\n")]
    [InlineData("- name: |\n  color: 000000\n")]
    [InlineData("--- x\n- name: x\n  color: 000000\n")]
    [InlineData("- name: x\n  color: 000000\n---\n")]
    [InlineData("labels:\n  - name: x\n    color: 000000\n")]
    [InlineData("- name: x\n- name: y\n  color: 000000\n")]
    [InlineData("- name: x\n  color: 00000g\n- name: y\n  color: 000000\n")]
    public static void AnythingOutsideTheTemplateShapeDoesNotParse(string text)
    {
        Assert.Null(LabelsYamlParser.Parse(text));
    }

    [Fact]
    public static void FiveHundredLabelsAreRead()
    {
        IReadOnlyList<StandardLabel>? labels = LabelsYamlParser.Parse(Entries(500));

        Assert.Equal(expected: 500, actual: labels?.Count);
    }

    [Fact]
    public static void MoreThanFiveHundredLabelsDoNotParse()
    {
        Assert.Null(LabelsYamlParser.Parse(Entries(501)));
    }

    private static string Entries(int count)
    {
        return string.Concat(
            Enumerable.Range(start: 0, count: count).Select(static index => $"- name: l{index}\n  color: 000000\n")
        );
    }
}
