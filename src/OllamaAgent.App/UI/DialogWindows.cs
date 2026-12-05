using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace OllamaAgent.App;

/// <summary>
/// Builds the small modal dialogs owned by the main window: the single-line prompt, the workflow entry
/// details and the tool/plan approval confirmations. Extracted from <c>MainWindow</c> so the window keeps
/// only navigation and bindings while the dialog composition lives in one place.
/// </summary>
internal static class DialogWindows
{
    public static async Task<string?> PromptAsync(Window owner, string title, string initial)
    {
        var input = new TextBox { Text = initial, MinWidth = 300 };
        var result = new TaskCompletionSource<string?>();
        var window = new Window
        {
            Title = title,
            Width = 420,
            Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(18),
                Children = { input, new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right } }
            }
        };
        ((Button)((StackPanel)window.Content).Children[1]).Click += (_, _) => { result.TrySetResult(input.Text); window.Close(); };
        window.Closed += (_, _) => result.TrySetResult(null);
        await window.ShowDialog(owner);
        return await result.Task;
    }

    public static async Task ShowWorkflowAsync(Window owner, WorkflowEntry entry)
    {
        var details = entry.Details ?? entry.Summary ?? entry.Status.ToString();
        var duration = entry.FinishedAt is { } finished ? $"{(finished - entry.StartedAt).TotalSeconds:F1} с" : "выполняется";
        var close = new Button { Content = "Закрыть", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right };
        var dialog = new Window
        {
            Title = $"Workflow · {entry.Name}",
            Width = 620,
            Height = 420,
            CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border
            {
                Padding = new Thickness(18),
                Child = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = $"Статус: {entry.Status} · Длительность: {duration}" },
                        new ScrollViewer { Content = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") }, MaxHeight = 320 },
                        close
                    }
                }
            }
        };
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }

    public static async Task<ToolApprovalDecision> ConfirmToolAsync(Window owner, string toolName, string argument, CancellationToken cancellationToken)
    {
        var dialog = new Window
        {
            Title = "Подтверждение операции",
            Width = 480,
            Height = 230,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildToolContent(toolName, argument, out var allowOnce, out var alwaysAllow, out var reject)
        };

        allowOnce.Click += (_, _) => dialog.Close(ToolApprovalDecision.AllowOnce);
        alwaysAllow.Click += (_, _) => dialog.Close(ToolApprovalDecision.AlwaysAllow);
        reject.Click += (_, _) => dialog.Close(ToolApprovalDecision.Reject);
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close(ToolApprovalDecision.Reject)));
        return await dialog.ShowDialog<ToolApprovalDecision>(owner);
    }

    public static async Task<bool> ConfirmPlanAsync(Window owner, AgentPlan plan, CancellationToken cancellationToken)
    {
        var allow = new Button { Content = "Выполнить план", MinWidth = 130 };
        var reject = new Button { Content = "Отклонить", MinWidth = 100 };
        var dialog = new Window
        {
            Title = "Подтверждение плана",
            Width = 560,
            Height = 360,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border
            {
                Padding = new Thickness(20),
                Child = new StackPanel
                {
                    Spacing = 14,
                    Children =
                    {
                        new TextBlock { Text = "Модель подготовила последовательность действий:" },
                        new ScrollViewer { Content = new TextBlock { Text = plan.Summary, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") }, MaxHeight = 230 },
                        new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { reject, allow } }
                    }
                }
            }
        };
        allow.Click += (_, _) => dialog.Close(true);
        reject.Click += (_, _) => dialog.Close(false);
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => dialog.Close(false)));
        return await dialog.ShowDialog<bool>(owner);
    }

    private static Control BuildToolContent(string toolName, string argument, out Button allowOnce, out Button alwaysAllow, out Button reject)
    {
        allowOnce = new Button { Content = "Разрешить один раз", MinWidth = 130 };
        alwaysAllow = new Button { Content = "Всегда разрешать", MinWidth = 130, IsVisible = AgentTools.AllowsAlwaysApproval(toolName, argument) };
        reject = new Button { Content = "Отклонить", MinWidth = 100 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(reject); buttons.Children.Add(allowOnce); buttons.Children.Add(alwaysAllow);
        return new Border
        {
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = $"Инструмент запрашивает выполнение: {toolName}", TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = AgentTools.BuildToolPreview(toolName, argument), TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), MaxHeight = 90 },
                    new TextBlock { Text = toolName.StartsWith("git", StringComparison.OrdinalIgnoreCase) || toolName.Equals("github", StringComparison.OrdinalIgnoreCase) ? "Проверьте репозиторий и изменяемые данные перед подтверждением." : "Проверьте аргументы перед подтверждением.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#F0C477")) },
                    buttons
                }
            }
        };
    }
}
