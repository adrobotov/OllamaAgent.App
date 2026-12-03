using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace OllamaAgent.App;

/// <summary>
/// Parses a command line into arguments and detects shell composition characters, so the caller can
/// reject a command that would be reinterpreted by a shell.
/// </summary>
/// <remarks>
/// The parser follows the Windows argument-quoting rules (MSVCRT <c>CommandLineToArgvW</c>) on Windows
/// and POSIX single-quote rules elsewhere, because the model is told which platform it is on and tends to
/// produce the quoting style of that platform. Splitting on whitespace alone would let <c>"a b"</c> through
/// as two arguments and break every path with a space in it.
/// </remarks>
internal static class ShellArgumentParser
{
    /// <summary>Extracts a named property from a JSON object, or returns the original string as-is.</summary>
    internal static string GetStructuredArgument(string value, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.TrimStart()[0] != '{') return value;
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString() ?? string.Empty
                : value;
        }
        catch (JsonException)
        {
            return value;
        }
    }

    /// <summary>Like <see cref="ParseArguments(string)"/> but returns null instead of throwing on an unclosed quote.</summary>
    internal static List<string>? TryParseArguments(string command, bool? windows = null)
    {
        try { return ParseArguments(command, out _, windows); }
        catch (FormatException) { return null; }
    }

    internal static List<string> ParseArguments(string command, bool? windows = null) => ParseArguments(command, out _, windows);

    /// <param name="hasShellComposition">True when the command contains characters a shell would reinterpret.</param>
    /// <param name="windows">
    /// Quoting dialect to apply. Null keeps the dialect of the current OS, which is what production uses.
    /// Passing it explicitly is what lets the test suite exercise both dialects on any single runner —
    /// the PR gate runs on Linux, so without this the Windows quoting rules the desktop app relies on
    /// would never be executed before release.
    /// </param>
    /// <exception cref="FormatException">The command ends inside a quoted argument.</exception>
    internal static List<string> ParseArguments(string command, out bool hasShellComposition, bool? windows = null)
    {
        hasShellComposition = false;
        var arguments = new List<string>();
        var isWindows = windows ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var index = 0;
        while (index < command.Length)
        {
            var character = command[index];
            if (char.IsWhiteSpace(character))
            {
                if (character is '\r' or '\n') hasShellComposition = true;
                index++;
                continue;
            }

            var current = new StringBuilder();
            var inQuotes = false;
            var quote = '\0';
            while (index < command.Length)
            {
                character = command[index];
                if (!inQuotes && char.IsWhiteSpace(character))
                {
                    if (character is '\r' or '\n') hasShellComposition = true;
                    break;
                }

                if (character == '"')
                {
                    if (isWindows && inQuotes && quote == '"' && index + 1 < command.Length && command[index + 1] == '"')
                    {
                        current.Append('"');
                        index += 2;
                        continue;
                    }

                    if (!inQuotes)
                    {
                        inQuotes = true;
                        quote = '"';
                        index++;
                        continue;
                    }

                    if (quote == '"')
                    {
                        inQuotes = false;
                        quote = '\0';
                        index++;
                        continue;
                    }

                    current.Append(character);
                    index++;
                    continue;
                }

                if (!isWindows && character == '\'')
                {
                    if (!inQuotes)
                    {
                        inQuotes = true;
                        quote = '\'';
                        index++;
                        continue;
                    }

                    if (quote == '\'')
                    {
                        inQuotes = false;
                        quote = '\0';
                        index++;
                        continue;
                    }

                    current.Append(character);
                    index++;
                    continue;
                }

                if (character == '\\')
                {
                    if (isWindows)
                    {
                        var slashCount = 0;
                        while (index < command.Length && command[index] == '\\')
                        {
                            slashCount++;
                            index++;
                        }

                        if (index < command.Length && command[index] == '"')
                        {
                            current.Append('\\', slashCount / 2);
                            if (slashCount % 2 == 0)
                            {
                                inQuotes = !inQuotes;
                                quote = inQuotes ? '"' : '\0';
                            }
                            else current.Append('"');
                            index++;
                            continue;
                        }

                        current.Append('\\', slashCount);
                        continue;
                    }

                    if (quote == '\'')
                    {
                        current.Append('\\');
                        index++;
                        continue;
                    }

                    index++;
                    if (index < command.Length)
                    {
                        current.Append(command[index]);
                        index++;
                    }
                    continue;
                }

                if (!inQuotes && IsShellCompositionCharacter(character)) hasShellComposition = true;

                current.Append(character);
                index++;
            }

            if (inQuotes) throw new FormatException("Command contains an unclosed quote");
            arguments.Add(current.ToString());
        }

        return arguments;
    }

    private static bool IsShellCompositionCharacter(char character)
        => character is '&' or ';' or '|' or '`' or '$' or '\r' or '\n' or '<' or '>';
}
