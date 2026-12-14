namespace OllamaAgent.App;

/// <summary>
/// The subset of YAML used by skill frontmatter: <c>key: value</c>, block scalars (<c>|</c> and <c>&gt;</c>)
/// and dash lists. A full YAML parser would be a dependency for six keys, so the subset is parsed here.
/// </summary>
public sealed class SkillFrontmatter
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _lists = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The text after the closing <c>---</c>; empty when the file has no body.</summary>
    public string Body { get; private set; } = string.Empty;

    /// <summary>Scalar value of a key, or null when the key is absent or holds a list.</summary>
    public string? Value(string key) => _values.GetValueOrDefault(key);

    /// <summary>List value of a key, or an empty list when the key is absent or holds a scalar.</summary>
    public IReadOnlyList<string> List(string key) => _lists.TryGetValue(key, out var values) ? values : [];

    /// <summary>Every scalar key, for diagnostics.</summary>
    public IReadOnlyCollection<string> Keys => _values.Keys;

    /// <summary>
    /// Parses a <c>SKILL.md</c> document. Returns false when the document does not open with a frontmatter block
    /// closed by a line that is exactly <c>---</c>.
    /// </summary>
    public static bool TryParse(string text, out SkillFrontmatter frontmatter)
    {
        frontmatter = new SkillFrontmatter();
        var lines = SplitLines(text);
        if (lines.Count == 0 || !IsDelimiter(lines[0])) return false;

        var close = -1;
        for (var index = 1; index < lines.Count; index++)
        {
            if (!IsDelimiter(lines[index])) continue;
            close = index;
            break;
        }

        if (close < 0) return false;

        frontmatter.Body = string.Join('\n', lines.Skip(close + 1)).Trim();
        frontmatter.ParseFields(lines.Skip(1).Take(close - 1).ToArray());
        return true;
    }

    private static bool IsDelimiter(string line) => line.TrimEnd() == "---";

    private static List<string> SplitLines(string text)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        return [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')];
    }

    private void ParseFields(string[] lines)
    {
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            if (line.TrimStart().StartsWith("- ", StringComparison.Ordinal)) continue;

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) continue;

            var key = line[..colon].Trim();
            if (key.Length == 0) continue;

            var raw = line[(colon + 1)..].Trim();
            if (raw.Length == 0)
            {
                var items = ReadList(lines, ref index);
                if (items.Count > 0) _lists[key] = items;
                continue;
            }

            if (raw is "|" or ">" or "|-" or ">-" or "|+" or ">+")
            {
                _values[key] = ReadBlock(lines, ref index, fold: raw[0] == '>');
                continue;
            }

            _values[key] = Unquote(raw);
        }
    }

    private static List<string> ReadList(string[] lines, ref int index)
    {
        var items = new List<string>();
        var cursor = index + 1;
        while (cursor < lines.Length)
        {
            var line = lines[cursor];
            if (string.IsNullOrWhiteSpace(line)) { cursor++; continue; }
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith("- ", StringComparison.Ordinal) && trimmed != "-") break;
            items.Add(Unquote(trimmed.Length > 2 ? trimmed[2..].Trim() : string.Empty));
            cursor++;
        }

        if (items.Count > 0) index = cursor - 1;
        return items;
    }

    private static string ReadBlock(string[] lines, ref int index, bool fold)
    {
        var block = new List<string>();
        var cursor = index + 1;
        while (cursor < lines.Length)
        {
            var line = lines[cursor];
            if (line.Trim().Length > 0 && !char.IsWhiteSpace(line[0])) break;
            block.Add(line.Trim());
            cursor++;
        }

        if (block.Count > 0) index = cursor - 1;
        return fold
            ? string.Join(' ', block.Where(part => part.Length > 0))
            : string.Join('\n', block).TrimEnd();
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            return value[1..^1];
        return value;
    }
}
