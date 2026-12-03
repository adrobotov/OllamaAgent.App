using OllamaAgent.App;
using System.Runtime.InteropServices;

namespace OllamaAgent.Tests;

/// <summary>
/// Covers both quoting dialects of <see cref="ShellArgumentParser"/>. The dialect is injected so a single
/// runner exercises both: the PR gate is Linux-only, so without injection the MSVCRT rules the Windows
/// desktop build depends on would never execute before a release tag.
/// </summary>
public sealed class ShellArgumentParserTests
{
    [Fact]
    public void WindowsDialect_DoublesQuoteInsideQuotedSegmentBecomesLiteralQuote()
    {
        var args = ShellArgumentParser.ParseArguments("echo \"He said \"\"hello\"\"\"", windows: true);

        Assert.Equal(["echo", "He said \"hello\""], args);
    }

    [Fact]
    public void WindowsDialect_EvenBackslashesBeforeQuoteCollapseAndQuoteStaysDelimiter()
    {
        var args = ShellArgumentParser.ParseArguments("echo \\\\\"hello\"", windows: true);

        Assert.Equal(["echo", "\\hello"], args);
    }

    [Fact]
    public void WindowsDialect_OddBackslashBeforeQuoteMakesQuoteLiteral()
    {
        // No closing quote after: the trailing " would open a new quoted segment instead.
        var args = ShellArgumentParser.ParseArguments("echo \\\"hello", windows: true);

        Assert.Equal(["echo", "\"hello"], args);
    }

    [Fact]
    public void WindowsDialect_TrailingBackslashesAreKeptVerbatim()
    {
        var args = ShellArgumentParser.ParseArguments("echo C:\\src\\\\", windows: true);

        Assert.Equal(["echo", "C:\\src\\\\"], args);
    }

    [Fact]
    public void PosixDialect_SingleQuotesGroupWordsAndSurviveInsideDoubleQuotes()
    {
        var args = ShellArgumentParser.ParseArguments("echo 'a b' \"c 'd e' f\"", windows: false);

        Assert.Equal(["echo", "a b", "c 'd e' f"], args);
    }

    [Fact]
    public void PosixDialect_BackslashInsideSingleQuotesStaysLiteral()
    {
        var args = ShellArgumentParser.ParseArguments("echo 'a\\nb'", windows: false);

        Assert.Equal(["echo", "a\\nb"], args);
    }

    [Fact]
    public void PosixDialect_BackslashOutsideQuotesEscapesNextCharacter()
    {
        var args = ShellArgumentParser.ParseArguments("echo a\\nb", windows: false);

        Assert.Equal(["echo", "anb"], args);
    }

    [Fact]
    public void PosixDialect_BackslashBeforeQuoteMakesQuoteLiteral()
    {
        // Same observable as the Windows dialect: the escape branch is not dialect-specific for ".
        var args = ShellArgumentParser.ParseArguments("echo \\\"hello", windows: false);

        Assert.Equal(["echo", "\"hello"], args);
    }

    [Fact]
    public void PosixDialect_TrailingBackslashWithoutNextCharacterIsDropped()
    {
        var args = ShellArgumentParser.ParseArguments("echo ab\\", windows: false);

        Assert.Equal(["echo", "ab"], args);
    }

    [Fact]
    public void SingleQuotesAreLiteralOutsidePosixDialect()
    {
        var args = ShellArgumentParser.ParseArguments("echo 'a b'", windows: true);

        Assert.Equal(["echo", "'a", "b'"], args);
    }

    [Theory]
    [InlineData("echo a | grep b", new[] { "echo", "a", "|", "grep", "b" })]
    [InlineData("echo a && grep b", new[] { "echo", "a", "&&", "grep", "b" })]
    [InlineData("echo a;b", new[] { "echo", "a;b" })]
    [InlineData("echo $HOME", new[] { "echo", "$HOME" })]
    [InlineData("echo a > out.txt", new[] { "echo", "a", ">", "out.txt" })]
    public void ShellCompositionIsReportedIndependentlyOfDialect(string command, string[] expected)
    {
        var windowsArgs = ShellArgumentParser.ParseArguments(command, out var windowsShell, windows: true);
        var posixArgs = ShellArgumentParser.ParseArguments(command, out var posixShell, windows: false);

        Assert.Equal(expected, windowsArgs);
        Assert.True(windowsShell);

        // None of these inputs contain a dialect-specific construct, so both must agree.
        Assert.Equal(expected, posixArgs);
        Assert.True(posixShell);
    }

    [Fact]
    public void NewlineAndCarriageReturnCountAsShellComposition()
    {
        ShellArgumentParser.ParseArguments("echo hello\nworld", out var newline, windows: true);
        ShellArgumentParser.ParseArguments("echo hello\rworld", out var carriageReturn, windows: true);
        ShellArgumentParser.ParseArguments("echo hello world", out var plain, windows: true);

        Assert.True(newline);
        Assert.True(carriageReturn);
        Assert.False(plain);
    }

    [Fact]
    public void UnclosedDoubleQuoteThrowsInBothDialects()
    {
        Assert.Throws<FormatException>(() => ShellArgumentParser.ParseArguments("echo \"unterminated", windows: true));
        Assert.Throws<FormatException>(() => ShellArgumentParser.ParseArguments("echo \"unterminated", windows: false));
        Assert.Null(ShellArgumentParser.TryParseArguments("echo \"unterminated", windows: true));
        Assert.Null(ShellArgumentParser.TryParseArguments("echo \"unterminated", windows: false));
    }

    [Fact]
    public void UnclosedSingleQuoteThrowsOnlyInPosixDialect()
    {
        // The asymmetry is the point: on Windows a stray apostrophe is just a character in a token,
        // so a message like "don't" parses instead of being rejected as malformed.
        Assert.Equal(["echo", "don't"], ShellArgumentParser.ParseArguments("echo don't", windows: true));
        Assert.Throws<FormatException>(() => ShellArgumentParser.ParseArguments("echo don't", windows: false));
        Assert.Null(ShellArgumentParser.TryParseArguments("echo don't", windows: false));
    }

    [Fact]
    public void DialectsDisagreeOnTheSameInput()
    {
        // Without a real divergence the injection would be a no-op and the suite would not prove anything.
        Assert.NotEqual(
            ShellArgumentParser.ParseArguments("echo 'a b'", windows: true),
            ShellArgumentParser.ParseArguments("echo 'a b'", windows: false));
        Assert.NotEqual(
            ShellArgumentParser.ParseArguments("echo a\\b", windows: true),
            ShellArgumentParser.ParseArguments("echo a\\b", windows: false));
    }

    [Fact]
    public void AmbientDialectFollowsCurrentOs()
    {
        var command = "echo 'a b'";
        var ambient = ShellArgumentParser.ParseArguments(command);
        var asWindows = ShellArgumentParser.ParseArguments(command, windows: true);
        var asPosix = ShellArgumentParser.ParseArguments(command, windows: false);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Assert.Equal(asWindows, ambient);
            Assert.NotEqual(asPosix, ambient);
        }
        else
        {
            Assert.Equal(asPosix, ambient);
            Assert.NotEqual(asWindows, ambient);
        }
    }

    [Fact]
    public void GetStructuredArgumentReadsNamedPropertyAndKeepsPlainText()
    {
        Assert.Equal("status", ShellArgumentParser.GetStructuredArgument("{\"arguments\":\"status\"}", "arguments"));
        Assert.Equal("plain text", ShellArgumentParser.GetStructuredArgument("plain text", "arguments"));
        Assert.Equal("", ShellArgumentParser.GetStructuredArgument("", "arguments"));
    }

    [Fact]
    public void GetStructuredArgumentFallsBackToOriginalOnMalformedOrMissingJson()
    {
        // A brace-shaped but broken payload must come back unchanged rather than throw: model output is
        // untrusted, and the tool handler reports the parse failure itself.
        Assert.Equal("{\"arguments\":", ShellArgumentParser.GetStructuredArgument("{\"arguments\":", "arguments"));
        Assert.Equal("{\"other\":\"x\"}", ShellArgumentParser.GetStructuredArgument("{\"other\":\"x\"}", "arguments"));
        Assert.Equal("[1,2]", ShellArgumentParser.GetStructuredArgument("[1,2]", "arguments"));
    }

    [Fact]
    public void ShellArgumentParser_PreservesWindowsPaths()
    {
        if (!OperatingSystem.IsWindows()) return;

        var arguments = ShellArgumentParser.ParseArguments("dotnet build C:\\src\\app.csproj \"C:\\Program Files\\app\"");

        Assert.Equal(["dotnet", "build", "C:\\src\\app.csproj", "C:\\Program Files\\app"], arguments);
    }

    [Fact]
    public void ShellArgumentParser_RejectsUnclosedQuote()
    {
        Assert.Throws<FormatException>(() => ShellArgumentParser.ParseArguments("dotnet \"--version"));
    }
}