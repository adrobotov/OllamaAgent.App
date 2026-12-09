using System.Runtime.InteropServices;
using System.Text.Json;
using static OllamaAgent.App.ExecutableLocator;
using static OllamaAgent.App.ShellArgumentParser;
using static OllamaAgent.App.ToolArgumentParser;

namespace OllamaAgent.App;

/// <summary>
/// The tools that start a process: run one allowlisted command, run a build tool, probe the toolchain and
/// run dotnet test for a project or solution.
/// </summary>
/// <remarks>
/// Every entry point resolves an executable before anything runs and none of them accepts a shell, so the
/// allowlist is the only thing that decides what can execute. Command names are matched as whole tokens
/// rather than by prefix even though the setting is called a prefix list, because a prefix match would let
/// an entry like "dot" admit "dotnet".
/// </remarks>
internal sealed class BuildTools(IProcessRunner process, ToolPolicy policy, ToolPathPolicy paths)
{
    private static readonly string[] TestProjectExtensions = [".csproj", ".sln", ".slnx"];

    /// <summary>Runs one command directly, gated by the command allowlist unless the policy is unrestricted.</summary>
    public async Task<ToolResult> RunCommandAsync(string command, CancellationToken cancellationToken)
    {
        command = GetStructuredArgument(command, "command");
        if (string.IsNullOrWhiteSpace(command))
            return new(false, "Command is not allowed: empty command");

        List<string> arguments;
        bool hasShellComposition;
        try { arguments = ParseArguments(command, out hasShellComposition); }
        catch (FormatException ex) { return new(false, ex.Message); }

        if (hasShellComposition) return new(false, $"Command is not allowed: {command}");
        if (arguments.Count == 0) return new(false, "Command is not allowed: empty command");

        var commandName = arguments[0];
        if (!policy.UnrestrictedTools)
        {
            if (policy.AllowedCommandPrefixes.Count == 0
                || !policy.AllowedCommandPrefixes.Any(prefix => commandName.Equals(prefix, StringComparison.OrdinalIgnoreCase)))
                return new(false, $"Command is not allowed: {command}");

            if (commandName.Contains(Path.DirectorySeparatorChar) || commandName.Contains(Path.AltDirectorySeparatorChar))
                return new(false, $"Command is not allowed: {command}");
        }

        var executable = ResolveExecutable(commandName);
        if (executable is null) return new(false, $"Executable is not available: {commandName}");

        return await process.RunAsync(executable, arguments.Skip(1).ToArray(), cancellationToken);
    }

    /// <summary>Lists the toolchain on PATH, or runs --version for one requested tool.</summary>
    public async Task<ToolResult> ToolchainAsync(string argument, CancellationToken cancellationToken)
    {
        var requested = string.Empty;
        if (!string.IsNullOrWhiteSpace(argument))
        {
            try
            {
                using var document = JsonDocument.Parse(argument);
                if (document.RootElement.TryGetProperty("tool", out var tool)) requested = tool.GetString()?.Trim() ?? string.Empty;
            }
            catch (JsonException) { requested = argument.Trim(); }
        }
        if (requested.Length > 0)
        {
            if (!IsKnownBuildTool(requested)) return new(false, $"Tool is not allowed: {requested}");
            var resolved = FindOnPath(requested);
            return resolved is null ? new(false, $"Tool is not available on PATH: {requested}") : await process.RunAsync(resolved, ["--version"], cancellationToken);
        }

        return new(true, DiscoverToolchain());
    }

    /// <summary>Runs a compiler or build tool from the allowlist with the caller's arguments.</summary>
    public async Task<ToolResult> BuildAsync(string argument, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(argument);
            var root = document.RootElement;
            var tool = root.GetProperty("tool").GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(tool)) return new(false, "Build tool is required.");
            if (!IsKnownBuildTool(tool)) return new(false, $"Build tool is not allowed: {tool}");
            var arguments = root.TryGetProperty("arguments", out var value) ? ParseArguments(value.GetString() ?? "") : [];
            var resolved = FindOnPath(tool);
            return resolved is null ? new(false, $"Build tool is not available on PATH: {tool}") : await process.RunAsync(resolved, arguments, cancellationToken);
        }
        catch (JsonException) { return new(false, "Build requires JSON with string properties 'tool' and optional 'arguments'."); }
        catch (KeyNotFoundException) { return new(false, "Build requires JSON with string property 'tool'."); }
        catch (FormatException ex) { return new(false, ex.Message); }
    }

    /// <summary>Runs dotnet test for one project or solution inside the allowed directories.</summary>
    public async Task<ToolResult> ProjectTestAsync(string argument, CancellationToken cancellationToken)
    {
        if (!TryGetJsonStringProperty(argument, out var pathArgument, "path"))
            return new(false, "Project test requires JSON with string property 'path'.");
        var path = paths.Resolve(pathArgument);
        if (path.Error is not null) return new(false, path.Error);
        var extension = Path.GetExtension(path.FullPath);
        if (!TestProjectExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            return new(false, "Project test path must be a .csproj, .sln, or .slnx file.");
        if (!File.Exists(path.FullPath)) return new(false, $"Project or solution file not found: {path.FullPath}");
        var dotnet = FindOnPath(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet")
            ?? FindOnPath("dotnet");
        return dotnet is null
            ? new(false, "dotnet executable is not available on PATH.")
            : await process.RunAsync(dotnet, ["test", path.FullPath, "--no-restore"], cancellationToken);
    }
}
