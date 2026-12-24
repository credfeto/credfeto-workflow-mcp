using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Credfeto.Workflow.GitHub.Interfaces.Models;

namespace Credfeto.Workflow.GitHub.Labels;

// Reads the label list the repository template keeps in .github/labels.yml: a list of entries, each with a name, a
// colour and an optional description. No YAML library is referenced, and the file comes from the repository, so
// anything outside that shape is not guessed at: the whole file is treated as not parsing and only the standard labels
// are used
public static class LabelsYamlParser
{
    // A repository cannot make one call create an unbounded number of labels
    private const int MAX_LABELS = 500;

    private const string ENTRY_START = "- ";

    private const string NAME_KEY = "name";

    private const string COLOR_KEY = "color";

    private const string DESCRIPTION_KEY = "description";

    private const int COLOUR_LENGTH = 6;

    public static IReadOnlyList<StandardLabel>? Parse(string text)
    {
        List<StandardLabel> labels = [];
        Dictionary<string, string>? entry = null;
        bool first = true;

        foreach (string line in SignificantLines(text))
        {
            if (first && IsDocumentStart(line))
            {
                first = false;

                continue;
            }

            first = false;

            if (!TryReadLine(line: line, labels: labels, entry: ref entry))
            {
                return null;
            }
        }

        return TryFinish(entry: entry, labels: labels) ? labels : null;
    }

    private static bool TryReadLine(string line, List<StandardLabel> labels, ref Dictionary<string, string>? entry)
    {
        if (line.StartsWith(value: ENTRY_START, comparisonType: StringComparison.Ordinal))
        {
            if (!TryFinish(entry: entry, labels: labels))
            {
                return false;
            }

            entry = [with(StringComparer.Ordinal)];

            return TryAddField(entry: entry, text: line[ENTRY_START.Length..]);
        }

        return entry is not null && line[0] == ' ' && TryAddField(entry: entry, text: line.TrimStart(' '));
    }

    private static IEnumerable<string> SignificantLines(string text)
    {
        return text.TrimStart('\uFEFF')
            .Split('\n')
            .Select(static line => line.TrimEnd())
            .Where(static line => line.Length != 0 && line.TrimStart() is not ['#', ..]);
    }

    private static bool IsDocumentStart(string line)
    {
        if (!line.StartsWith(value: "---", comparisonType: StringComparison.Ordinal))
        {
            return false;
        }

        string rest = line[3..];

        // Trailing white space was already removed, so anything after white space is a comment or content
        return rest.Length == 0 || char.IsWhiteSpace(rest[0]) && rest.TrimStart() is ['#', ..];
    }

    private static bool TryAddField(Dictionary<string, string> entry, string text)
    {
        int separator = text.IndexOf(value: ':', comparisonType: StringComparison.Ordinal);

        if (separator <= 0)
        {
            return false;
        }

        string key = text[..separator];

        if (key is not (NAME_KEY or COLOR_KEY or DESCRIPTION_KEY))
        {
            return false;
        }

        string valueText = text[(separator + 1)..];

        // YAML only separates a key from its value with a colon followed by white space
        if (valueText.Length != 0 && valueText[0] != ' ')
        {
            return false;
        }

        return TryParseValue(text: valueText.Trim(), value: out string value) && entry.TryAdd(key: key, value: value);
    }

    private static bool TryParseValue(string text, out string value)
    {
        value = string.Empty;

        if (text.Length == 0)
        {
            return true;
        }

        return text[0] switch
        {
            // A value that is only a comment is empty
            '#' => true,
            '"' => TryParseDoubleQuoted(text: text, value: out value),
            '\'' => TryParseSingleQuoted(text: text, value: out value),
            _ => TryParsePlain(text: text, value: out value),
        };
    }

    private static bool TryParseDoubleQuoted(string text, out string value)
    {
        value = string.Empty;

        int closing = text.AsSpan(1).IndexOf('"');

        if (closing < 0)
        {
            return false;
        }

        int end = closing + 1;
        string quoted = text[1..end];

        // Escape sequences are not decoded, so a value that has one is not guessed at
        if (quoted.Contains('\\', StringComparison.Ordinal) || !IsOnlyComment(text[(end + 1)..]))
        {
            return false;
        }

        value = quoted;

        return true;
    }

    private static bool TryParseSingleQuoted(string text, out string value)
    {
        value = string.Empty;
        StringBuilder quoted = new();
        int index = 1;

        while (index < text.Length)
        {
            char character = text[index];

            if (character != '\'')
            {
                quoted.Append(character);
                ++index;

                continue;
            }

            // A doubled quote is the only escape a single-quoted value has
            if (index + 1 < text.Length && text[index + 1] == '\'')
            {
                quoted.Append('\'');
                index += 2;

                continue;
            }

            if (!IsOnlyComment(text[(index + 1)..]))
            {
                return false;
            }

            value = quoted.ToString();

            return true;
        }

        return false;
    }

    private static bool TryParsePlain(string text, out string value)
    {
        int comment = text.IndexOf(value: " #", comparisonType: StringComparison.Ordinal);
        value = (comment < 0 ? text : text[..comment]).TrimEnd();

        // These start the YAML forms (flow collections, anchors, tags, block scalars) that are not read here
        return !"[]{}&*!|>@`%".Contains(value[0], StringComparison.Ordinal);
    }

    private static bool IsOnlyComment(string rest)
    {
        string trimmed = rest.Trim();

        return trimmed.Length == 0 || trimmed[0] == '#' && rest.Length != trimmed.Length;
    }

    private static bool TryFinish(Dictionary<string, string>? entry, List<StandardLabel> labels)
    {
        if (entry is null)
        {
            return true;
        }

        if (labels.Count == MAX_LABELS || ToLabel(entry) is not { } label)
        {
            return false;
        }

        labels.Add(label);

        return true;
    }

    private static StandardLabel? ToLabel(Dictionary<string, string> entry)
    {
        if (!entry.TryGetValue(key: NAME_KEY, value: out string? name) || name.Trim().Length == 0)
        {
            return null;
        }

        if (!entry.TryGetValue(key: COLOR_KEY, value: out string? color) || ValidColour(color) is not { } colour)
        {
            return null;
        }

        return new(
            Name: name.Trim(),
            Colour: colour,
            Description: entry.GetValueOrDefault(key: DESCRIPTION_KEY, defaultValue: string.Empty)
        );
    }

    // GitHub takes the colour as six hexadecimal digits without the leading '#'
    private static string? ValidColour(string color)
    {
        string digits = color is ['#', ..] ? color[1..] : color;

        return digits.Length == COLOUR_LENGTH && digits.All(char.IsAsciiHexDigit)
            ? digits.ToLower(CultureInfo.InvariantCulture)
            : null;
    }
}
