using CommunityToolkit.Mvvm.ComponentModel;

namespace OllamaAgent.App.UI.ViewModels;

/// <summary>Editable row of the MCP server list in the settings dialog.</summary>
/// <remarks>
/// The dialog edits one flat row per server; the transport is chosen from a fixed list so the user cannot
/// type a value the loader will not understand. The row is converted back to <see cref="McpServerConfig"/>
/// only on save, where it is validated by the same rules the loader uses.
/// </remarks>
public sealed partial class McpServerOptionViewModel : ObservableObject
{
    public static IReadOnlyList<string> TransportOptions { get; } = ["stdio", "http", "sse"];

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _transport = "stdio";
    [ObservableProperty] private string _command = "";
    [ObservableProperty] private string _url = "";
    [ObservableProperty] private bool _isEnabled = true;

    public bool IsRemote => !string.Equals(Transport, "stdio", StringComparison.OrdinalIgnoreCase);

    partial void OnTransportChanged(string value) => OnPropertyChanged(nameof(IsRemote));

    public static McpServerOptionViewModel From(McpServerConfig config) => new()
    {
        Name = config.Name,
        Transport = config.ResolvedTransport switch
        {
            McpTransportKind.StreamableHttp => "http",
            McpTransportKind.Sse => "sse",
            _ => "stdio"
        },
        Command = config.Command ?? "",
        Url = config.Url ?? "",
        IsEnabled = config.Enabled
    };

    public McpServerConfig ToConfig() => IsRemote
        ? new McpServerConfig(Name.Trim(), Url: Url.Trim(), Transport: ParseTransport(), Enabled: IsEnabled)
        : new McpServerConfig(Name.Trim(), Command: Command.Trim(), Enabled: IsEnabled);

    /// <summary>An untouched row the user added but never filled in; it is dropped instead of failing the save.</summary>
    public bool IsBlank => string.IsNullOrWhiteSpace(Name)
        && string.IsNullOrWhiteSpace(Command)
        && string.IsNullOrWhiteSpace(Url);

    private McpTransportKind ParseTransport()
        => Transport switch
        {
            "sse" => McpTransportKind.Sse,
            "http" => McpTransportKind.StreamableHttp,
            _ => McpTransportKind.Stdio
        };
}
