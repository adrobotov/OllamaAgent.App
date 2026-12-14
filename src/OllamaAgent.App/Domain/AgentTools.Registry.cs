using static OllamaAgent.App.ExecutableLocator;
using static OllamaAgent.App.ShellArgumentParser;

namespace OllamaAgent.App;

public sealed partial class AgentTools
{
    private static readonly ToolParameters EmptyParameters = new("object", new Dictionary<string, ToolProperty>(), []);
    private static readonly IReadOnlyDictionary<string, ToolParameters> Schemas = BuildSchemas();

    private IReadOnlyDictionary<string, ToolRegistration> CreateRegistry() => new Dictionary<string, ToolRegistration>(StringComparer.OrdinalIgnoreCase)
    {
        ["filesystem"] = new("Read a file or list a directory. Read-only.", _filesystem.ListOrReadAsync),
        ["filesystem_write"] = new("Write a UTF-8 file. Argument JSON: {path, content}. Requires approval.", _filesystem.WriteAsync),
        ["filesystem_mkdir"] = new("Create a directory. Argument JSON: {path}.", _filesystem.MakeDirectoryAsync),
        ["file_read"] = new("Read a UTF-8 text file. Argument JSON: {path}.", _filesystem.ReadAsync),
        ["file_write"] = new("Write a UTF-8 text file. Argument JSON: {path, content}. Requires approval.", _filesystem.WriteAsync),
        ["project_analyzer"] = new("Inspect a project directory without executing commands. Argument JSON: {path} optional.", ProjectAnalyzerAsync),
        ["project_docs_search"] = new("Search project documentation and source text. Argument JSON: {query, path}.", ProjectDocsSearchAsync),
        ["project_test"] = new("Run dotnet test for one project or solution after approval. Argument JSON: {path}.", _build.ProjectTestAsync),
        ["process"] = new("List running processes.", (argument, _) => Task.FromResult(ProcessList())),
        ["command"] = new("Execute one allowed executable directly and return its output. Requires approval. Runtime: " + PlatformCommandGuidance(), _build.RunCommandAsync),
        ["terminal"] = new("Execute an allowed command directly and return its output. Requires approval.", _build.RunCommandAsync),
        ["toolchain"] = new("Discover compilers and build tools available on PATH. Optionally pass a tool name to run its version command.", _build.ToolchainAsync),
        ["build"] = new("Run a compiler or build tool resolved from PATH. Argument JSON: {tool, arguments}. Requires approval.", _build.BuildAsync),
        ["git_status"] = new("Read git working tree status.", (argument, cancellationToken) => RunGitAsync("status", argument, cancellationToken)),
        ["git_diff"] = new("Read git diff.", (argument, cancellationToken) => RunGitAsync("diff", argument, cancellationToken)),
        ["git_log"] = new("Read git commit history.", (argument, cancellationToken) => RunGitAsync("log", argument, cancellationToken)),
        ["git_branch"] = new("Read git branches.", (argument, cancellationToken) => RunGitAsync("branch", argument, cancellationToken)),
        ["git_show"] = new("Read a git object or commit.", (argument, cancellationToken) => RunGitAsync("show", argument, cancellationToken)),
        ["git_add"] = new("Stage files in git. Requires approval.", (argument, cancellationToken) => RunGitAsync("add", argument, cancellationToken)),
        ["git_commit"] = new("Create a git commit. Requires approval.", (argument, cancellationToken) => RunGitAsync("commit", argument, cancellationToken)),
        ["git_push"] = new("Push git commits to a remote. Requires approval.", (argument, cancellationToken) => RunGitAsync("push", argument, cancellationToken)),
        ["git_reset"] = new("Reset git state. Requires approval.", (argument, cancellationToken) => RunGitAsync("reset", argument, cancellationToken)),
        ["git_checkout"] = new("Change git checkout or branch. Requires approval.", (argument, cancellationToken) => RunGitAsync("checkout", argument, cancellationToken)),
        ["git"] = new("Execute an allowed git command directly. Write operations require approval.", RunGitCommandAsync),
        ["github"] = new("Execute an allowed git command directly. Write operations require approval.", RunGitCommandAsync),
        ["web_search"] = new("Search the public web. Argument JSON: {query}.", (argument, cancellationToken) => SearchAsync(GetStructuredArgument(argument, "query"), cancellationToken))
    };

    private static IReadOnlyDictionary<string, ToolParameters> BuildSchemas()
    {
        static ToolParameters ObjectSchema(params (string Name, string Type, string Description, bool Required)[] properties)
            => new("object",
                properties.ToDictionary(property => property.Name, property => new ToolProperty(property.Type, property.Description)),
                properties.Where(property => property.Required).Select(property => property.Name).ToArray());

        var path = ("path", "string", "File or directory path", true);
        var optionalPath = ("path", "string", "Optional project or directory path", false);
        var content = ("content", "string", "UTF-8 file content", true);
        var command = ("command", "string", "Single command line without shell operators", true);
        var optionalArguments = ("arguments", "string", "Additional command arguments", false);
        var requiredArguments = ("arguments", "string", "Git command and arguments", true);
        var query = ("query", "string", "Search query", true);
        return new Dictionary<string, ToolParameters>(StringComparer.OrdinalIgnoreCase)
        {
            ["filesystem"] = ObjectSchema(path),
            ["filesystem_write"] = ObjectSchema(path, content),
            ["filesystem_mkdir"] = ObjectSchema(path),
            ["file_read"] = ObjectSchema(path),
            ["file_write"] = ObjectSchema(path, content),
            ["project_analyzer"] = ObjectSchema(optionalPath),
            ["project_docs_search"] = ObjectSchema(query, optionalPath),
            ["project_test"] = ObjectSchema(path),
            ["process"] = EmptyParameters,
            ["command"] = ObjectSchema(command),
            ["terminal"] = ObjectSchema(command),
            ["toolchain"] = ObjectSchema(("tool", "string", "Optional tool name", false)),
            ["build"] = ObjectSchema(("tool", "string", "Build tool name", true), optionalArguments),
            ["git_status"] = ObjectSchema(optionalArguments),
            ["git_diff"] = ObjectSchema(optionalArguments),
            ["git_log"] = ObjectSchema(optionalArguments),
            ["git_branch"] = ObjectSchema(optionalArguments),
            ["git_show"] = ObjectSchema(optionalArguments),
            ["git_add"] = ObjectSchema(optionalArguments),
            ["git_commit"] = ObjectSchema(optionalArguments),
            ["git_push"] = ObjectSchema(optionalArguments),
            ["git_reset"] = ObjectSchema(optionalArguments),
            ["git_checkout"] = ObjectSchema(optionalArguments),
            ["git"] = ObjectSchema(requiredArguments),
            ["github"] = ObjectSchema(requiredArguments),
            ["web_search"] = ObjectSchema(query)
        };
    }
}
