namespace OllamaAgent.App;

/// <summary>
/// Static knowledge about the git command line: which subcommands and flags exist, which of them mutate
/// the repository, and which options must never reach the process because they would hand execution back
/// to the repository or to an external program.
/// </summary>
/// <remarks>
/// Split out of <see cref="AgentTools"/> so the security-relevant tables have one owner. Everything here
/// is pure: the only thing that touches the filesystem is <see cref="BuildArguments"/>, which prepares an
/// empty hooks directory, and the path checks, which the caller supplies as a delegate because the
/// allowed-directories policy lives on the tool instance, not here.
/// </remarks>
internal static class GitCommandPolicy
{
    /// <summary>Subcommands that always change the repository, whatever flags they carry.</summary>
    private static readonly HashSet<string> AlwaysWrite = new(StringComparer.OrdinalIgnoreCase)
    {
        "add", "am", "apply", "checkout", "cherry-pick", "clean", "clone", "commit", "fetch",
        "gc", "init", "merge", "mv", "prune", "pull", "push", "rebase", "reset", "restore",
        "revert", "rm", "stash", "switch"
    };

    private static readonly HashSet<string> GlobalOptionsWithValue = new(StringComparer.OrdinalIgnoreCase)
    {
        "-C", "-c", "--git-dir", "--work-tree", "--namespace", "--exec-path", "--config-env",
        "--super-prefix", "--upload-pack", "--receive-pack"
    };

    private static readonly HashSet<string> ForbiddenGlobalOptions = new(StringComparer.Ordinal)
    {
        "-c", "--config-env", "--exec-path", "--upload-pack", "--receive-pack"
    };

    private static readonly HashSet<string> BranchWriteFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-d", "-D", "-m", "-M", "-c", "-C", "--delete", "--move", "--copy", "--edit-description",
        "--set-upstream-to", "--unset-upstream"
    };

    private static readonly HashSet<string> BranchReadFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-a", "-r", "-v", "-vv", "--list", "--show-current", "--contains", "--merged", "--no-merged",
        "--points-at", "--format", "--sort", "--column", "--omit-empty"
    };

    private static readonly HashSet<string> TagWriteFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-d", "--delete", "-a", "--annotate", "-s", "--sign", "-m", "-f", "--force", "-u",
        "--local-user", "-F", "--file", "--cleanup", "-e", "--edit"
    };

    private static readonly HashSet<string> TagReadFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "-l", "--list", "-n", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at",
        "--sort", "--format", "--column"
    };

    private static readonly HashSet<string> RemoteWriteSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "add", "remove", "rm", "rename", "set-url", "set-head", "prune", "update"
    };

    private static readonly HashSet<string> ConfigReadFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--get", "--get-all", "--get-regexp", "--list", "-l", "--show-origin", "--show-scope", "--name-only"
    };

    private static readonly HashSet<string> ConfigWriteFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--unset", "--unset-all", "--add", "--replace-all", "--rename-section", "--remove-section", "-e", "--edit"
    };

    private static readonly HashSet<string> AllowedSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "diff", "log", "show", "branch", "tag", "remote", "config", "add", "commit", "push",
        "reset", "checkout", "restore", "switch", "merge", "rebase", "cherry-pick", "revert", "rm", "mv",
        "clone", "fetch", "pull", "init", "apply", "am", "clean", "stash", "worktree", "submodule",
        "reflog", "rev-parse", "ls-files", "blame", "describe", "shortlog", "show-ref", "for-each-ref",
        "cat-file", "grep", "gc", "prune"
    };

    /// <summary>
    /// Options that make git run attacker-chosen code or an external program: hook and config injection,
    /// alternate executables, pagers and editors.
    /// </summary>
    private static readonly HashSet<string> ForbiddenOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--config-env", "--exec-path", "--upload-pack", "--receive-pack", "--exec", "--ext-diff",
        "--textconv", "--open-files-in-pager", "--pager", "--editor", "--template", "--separate-git-dir", "--config"
    };

    private static readonly string[] ForbiddenOptionPrefixes =
    [
        "--config-env=", "--exec-path=", "--upload-pack=", "--receive-pack=", "--exec=",
        "--open-files-in-pager=", "--pager=", "--editor=", "--template=", "--separate-git-dir=", "--config="
    ];

    private static readonly HashSet<string> DiffLikeSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "diff", "show", "log", "format-patch"
    };

    /// <summary>
    /// A hooks directory that is kept empty, so repository hooks cannot run during an agent turn.
    /// </summary>
    private static readonly Lazy<string> EmptyHooksDirectory = new(() =>
    {
        var path = Path.Combine(AppPaths.ApplicationDirectory, "git-hooks-empty");
        Directory.CreateDirectory(path);
        return path;
    });

    /// <summary>Splits a git command line into its subcommand and the arguments that follow it.</summary>
    internal static (string? Subcommand, IReadOnlyList<string> Arguments) GetOperation(IReadOnlyList<string> tokens)
    {
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--")
                return index + 1 < tokens.Count ? (tokens[index + 1], tokens.Skip(index + 2).ToArray()) : (null, []);

            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                if (GlobalOptionsWithValue.Contains(token) && index + 1 < tokens.Count) index++;
                continue;
            }

            if (token.StartsWith("-", StringComparison.Ordinal))
            {
                if (GlobalOptionsWithValue.Contains(token) && index + 1 < tokens.Count) index++;
                continue;
            }

            return (token, tokens.Skip(index + 1).ToArray());
        }

        return (null, []);
    }

    internal static bool IsSubcommandAllowed(string subcommand) => AllowedSubcommands.Contains(subcommand);

    internal static bool IsWriteOperation(string subcommand, IReadOnlyList<string> arguments)
    {
        if (AlwaysWrite.Contains(subcommand)) return true;

        return subcommand.ToLowerInvariant() switch
        {
            "branch" => IsBranchWrite(arguments),
            "tag" => IsTagWrite(arguments),
            "remote" => IsRemoteWrite(arguments),
            "config" => IsConfigWrite(arguments),
            "stash" => !FirstArgumentIn(arguments, "list", "show"),
            "worktree" => !FirstArgumentIn(arguments, "list"),
            "submodule" => !FirstArgumentIn(arguments, "status", "summary"),
            "reflog" => FirstArgumentIn(arguments, "expire", "delete"),
            _ => false
        };
    }

    internal static bool IsBranchWrite(IReadOnlyList<string> arguments)
    {
        if (arguments.Any(argument => BranchWriteFlags.Contains(argument))) return true;
        return arguments.Any(argument => !argument.StartsWith("-", StringComparison.Ordinal))
            && !arguments.Any(argument => BranchReadFlags.Contains(argument));
    }

    internal static bool ContainsOutputOption(IReadOnlyList<string> arguments)
        => arguments.Any(argument => argument.StartsWith("--output", StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns the first option that must not be passed to git, or null when the command is clean.</summary>
    internal static string? FindForbiddenOption(IReadOnlyList<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (token == "--") break;
            if (ForbiddenOptions.Contains(token)
                || token == "-c"
                || (token.Length > 1 && token[0] == '-' && token[1] == 'c' && !token.StartsWith("--", StringComparison.Ordinal)))
                return $"Git option is not allowed: {token}";
            foreach (var prefix in ForbiddenOptionPrefixes)
                if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return $"Git option is not allowed: {token}";
        }

        return null;
    }

    /// <summary>
    /// Prefixes the command with an empty hooks path and, for read-only diff-like commands, disables
    /// external diff and textconv drivers. The disabling flags are inserted before the <c>--</c> separator
    /// because git only accepts them as its own options.
    /// </summary>
    internal static List<string> BuildArguments(IReadOnlyList<string> arguments, string? subcommand)
    {
        var result = new List<string> { "-c", $"core.hooksPath={EmptyHooksDirectory.Value}" };
        if (subcommand is null || !DiffLikeSubcommands.Contains(subcommand))
        {
            result.AddRange(arguments);
            return result;
        }

        var separator = -1;
        for (var index = 0; index < arguments.Count; index++)
            if (arguments[index] == "--") { separator = index; break; }

        if (separator < 0)
        {
            result.AddRange(arguments);
            result.Add("--no-ext-diff");
            result.Add("--no-textconv");
        }
        else
        {
            result.AddRange(arguments.Take(separator));
            result.Add("--no-ext-diff");
            result.Add("--no-textconv");
            result.AddRange(arguments.Skip(separator));
        }

        return result;
    }

    /// <summary>
    /// Checks <c>--output</c> targets against the caller-supplied path guard, since writing a diff outside
    /// the allowed directories would bypass the sandbox.
    /// </summary>
    internal static string? ValidateOutputOptions(IReadOnlyList<string> tokens, Func<string, string?> checkPath)
    {
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Equals("--output", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= tokens.Count) return "Git option requires a value: --output";
                var error = checkPath(tokens[++index]);
                if (error is not null) return error;
            }
            else if (token.StartsWith("--output=", StringComparison.OrdinalIgnoreCase))
            {
                var error = checkPath(token[(token.IndexOf('=') + 1)..]);
                if (error is not null) return error;
            }
        }

        return null;
    }

    /// <summary>
    /// Walks the leading global options, resolving those that consume a value so a subcommand flag is not
    /// mistaken for one, and confines <c>-C</c>, <c>--git-dir</c> and <c>--work-tree</c> to allowed paths.
    /// </summary>
    internal static string? ValidateGlobalOptions(IReadOnlyList<string> tokens, bool unrestricted, Func<string, string?> checkPath)
    {
        if (unrestricted) return null;

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token == "--") break;
            if (!token.StartsWith("-", StringComparison.Ordinal)) break;

            if (ForbiddenGlobalOptions.Contains(token))
                return $"Git global option is not allowed: {token}";

            if (token.StartsWith("--config-env=", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--exec-path=", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--upload-pack=", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--receive-pack=", StringComparison.OrdinalIgnoreCase))
                return $"Git global option is not allowed: {token}";

            if (token is "-C" or "--git-dir" or "--work-tree")
            {
                if (index + 1 >= tokens.Count) return $"Git option requires a value: {token}";
                var error = checkPath(tokens[++index]);
                if (error is not null) return error;
                continue;
            }

            if (token.StartsWith("--git-dir=", StringComparison.OrdinalIgnoreCase) || token.StartsWith("--work-tree=", StringComparison.OrdinalIgnoreCase))
            {
                var error = checkPath(token[(token.IndexOf('=') + 1)..]);
                if (error is not null) return error;
                continue;
            }

            if (GlobalOptionsWithValue.Contains(token)) index++;
        }

        return null;
    }

    private static bool IsTagWrite(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0) return false;
        if (arguments.Any(argument => TagWriteFlags.Contains(argument))) return true;
        return arguments.Any(argument => !argument.StartsWith("-", StringComparison.Ordinal))
            && !arguments.Any(argument => TagReadFlags.Contains(argument));
    }

    private static bool IsRemoteWrite(IReadOnlyList<string> arguments)
        => arguments.Count > 0 && RemoteWriteSubcommands.Contains(arguments[0]);

    private static bool IsConfigWrite(IReadOnlyList<string> arguments)
    {
        if (arguments.Any(argument => ConfigWriteFlags.Contains(argument))) return true;
        if (arguments.Any(argument => ConfigReadFlags.Contains(argument))) return false;
        var values = arguments.Where(argument => !argument.StartsWith("-", StringComparison.Ordinal)).ToArray();
        return values.Length >= 2;
    }

    private static bool FirstArgumentIn(IReadOnlyList<string> arguments, params string[] values)
        => arguments.Count > 0 && values.Contains(arguments[0], StringComparer.OrdinalIgnoreCase);
}
