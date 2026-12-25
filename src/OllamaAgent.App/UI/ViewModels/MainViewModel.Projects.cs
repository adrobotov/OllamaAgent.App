using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    private async Task LoadProjectsAsync()
    {
        try
        {
            var projects = await ProjectStore.LoadAsync(ProjectsPath);
            Projects.Clear();
            foreach (var project in projects) Projects.Add(project);
            SelectedProject = projects.FirstOrDefault(project => project.Id == _project.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logger.Error("Load projects failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ProjectsLoadFailed", "Не удалось загрузить проекты: {0}", ex.Message);
        }
    }

    partial void OnSelectedProjectChanged(Project? value)
    {
        if (!_projectSelectionReady || value is null || value.Id == _project.Id) return;
        LogIfFaulted(SwitchProjectAsync(value), $"Switching to project '{value.Name}'");
    }

    [RelayCommand]
    private async Task CreateProjectAsync()
    {
        try
        {
            var project = await _ui.CreateProjectAsync();
            if (project is null) return;
            var projects = (await ProjectStore.LoadAsync(ProjectsPath)).ToList();
            projects.Add(project);
            await ProjectStore.SaveAsync(ProjectsPath, projects);
            await SwitchProjectAsync(project, createInitialConversation: true);
            await LoadProjectsAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException or DirectoryNotFoundException)
        {
            _logger.Error("Create project failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ProjectCreateFailed", "Не удалось создать проект: {0}", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteProjectAsync()
    {
        if (SelectedProject is not { } project) return;
        if (Projects.Count <= 1)
        {
            ConnectionStatus = UiText.Get("Strings.ProjectDeleteSingle", "Нельзя удалить единственный проект.");
            return;
        }

        try
        {
            var projects = (await ProjectStore.LoadAsync(ProjectsPath)).ToList();
            projects.RemoveAll(p => p.Id == project.Id);
            await ProjectStore.SaveAsync(ProjectsPath, projects);

            if (_project.Id == project.Id)
            {
                var next = projects.FirstOrDefault();
                if (next is not null) await SwitchProjectAsync(next);
            }

            await LoadProjectsAsync();
            ConnectionStatus = UiText.Format("Strings.ProjectDeleted", "Проект «{0}» удалён.", project.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _logger.Error("Delete project failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ProjectDeleteFailed", "Не удалось удалить проект: {0}", ex.Message);
        }
    }

    private async Task SwitchProjectAsync(Project project, bool createInitialConversation = false)
    {
        await CancelActiveRunAsync();
        _conversation.LoadVersion++;
        _project = project;
        _conversation.ConversationDirectory = project.ConversationDirectory(ApplicationDirectory);
        _conversation.ConversationFilePath = createInitialConversation
            ? ConversationStore.NewConversationPath(_conversation.ConversationDirectory)
            : Path.Combine(_conversation.ConversationDirectory, "conversation.json");
        _conversation.CreatedAt = DateTimeOffset.Now;
        _conversation.Title = null;
        if (!createInitialConversation && !File.Exists(_conversation.ConversationFilePath))
        {
            var existingConversations = await ConversationStore.ListAsync(_conversation.ConversationDirectory);
            _conversation.ConversationFilePath = existingConversations.Count > 0
                ? existingConversations
                    .Select(name => Path.Combine(_conversation.ConversationDirectory, name))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .First()
                : ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
        }

        CurrentProjectName = project.Name;
        CurrentProjectPath = project.RootPath;
        CreateRuntime(project);
        _conversation.History.Clear();
        ConversationItems.Clear();
        Attachments.Clear();
        _toolCards.Clear();
        ConversationDocument? document = null;
        try
        {
            document = await ConversationStore.LoadDocumentAsync(_conversation.ConversationFilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Restore conversation failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ConversationRestoreFailed", "Не удалось восстановить разговор: {0}", ex.Message);
            _conversation.ConversationFilePath = ConversationStore.NewConversationPath(_conversation.ConversationDirectory);
            _conversation.CreatedAt = DateTimeOffset.Now;
            _conversation.Title = null;
        }

        if (document is not null)
        {
            _conversation.CreatedAt = document.CreatedAt;
            _conversation.Title = document.Title;
        }

        var messages = document?.Messages ?? [];
        if (messages.Count == 0) await AddMessageAsync(new(MessageRole.Assistant, UiText.Format("Strings.ProjectReady", "Проект «{0}» готов.", project.Name), DateTimeOffset.Now));
        else foreach (var message in messages) await AddMessageAsync(message, persist: false);
        await LoadConversationListAsync();
        await SaveSessionAsync();
    }
}
