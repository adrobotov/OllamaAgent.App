using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace OllamaAgent.App;

public sealed class ProjectWindow : Window
{
    public ProjectWindow()
    {
        Title = "Новый проект";
        Width = 520;
        Height = 220;
        VerticalAlignment = VerticalAlignment.Stretch;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var name = new TextBox { PlaceholderText = "Название проекта" };
        var path = new TextBox { PlaceholderText = "Рабочая папка" };
        var browse = new Button { Content = "…", Width = 36, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var save = new Button { Content = "Создать", HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 10,
            Children =
        {
            new TextBlock { Text = "Название" }, name,
            new TextBlock { Text = "Рабочая папка" }, new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { path, browse } },
            status, save
        }
        };
        Grid.SetColumn(browse, 1);
        Content = panel;
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Выберите рабочую папку", AllowMultiple = false });
            if (folders.Count > 0) path.Text = folders[0].Path.LocalPath;
        };
        save.Click += (_, _) =>
        {
            try
            {
                Result = Project.Create(name.Text ?? "", path.Text ?? "");
                Close(true);
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
    }

    public Project? Result { get; private set; }
}
