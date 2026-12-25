using CommunityToolkit.Mvvm.Input;

namespace OllamaAgent.App.UI.ViewModels;

public sealed partial class MainViewModel
{
    private async Task LoadConversationListAsync()
    {
        try
        {
            var conversations = await ConversationStore.SearchAsync(_conversation.ConversationDirectory, SearchQuery);
            Conversations.Clear();
            foreach (var conversation in conversations) Conversations.Add(conversation);
            SelectedConversation = conversations.FirstOrDefault(item => PathsEqual(item.Path, _conversation.ConversationFilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Load conversation list failed", ex, "ui");
            Conversations.Clear();
            ConnectionStatus = UiText.Format("Strings.ConversationsLoadFailed", "Не удалось загрузить список разговоров: {0}", ex.Message);
        }
    }

    partial void OnSearchQueryChanged(string value)
        => LogIfFaulted(LoadConversationListAsync(), "Reloading the conversation list");

    partial void OnSelectedConversationChanged(ConversationSummary? value)
    {
        if (value is null || PathsEqual(value.Path, _conversation.ConversationFilePath)) return;
        LogIfFaulted(OpenConversationAsync(value), $"Opening conversation '{value.DisplayName}'");
    }

    private async Task OpenConversationAsync(ConversationSummary summary)
    {
        if (_activeRun is not null) return;
        var path = summary.Path;
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(_conversation.ConversationDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        var version = ++_conversation.LoadVersion;
        try
        {
            var document = await ConversationStore.LoadDocumentAsync(path);
            if (version != _conversation.LoadVersion) return;
            _conversation.ConversationFilePath = path;
            _conversation.CreatedAt = document?.CreatedAt ?? DateTimeOffset.Now;
            _conversation.Title = document?.Title;
            ConversationItems.Clear();
            Attachments.Clear();
            _conversation.History.Clear();
            _toolCards.Clear();
            foreach (var message in document?.Messages ?? [])
            {
                if (version != _conversation.LoadVersion) return;
                await AddMessageAsync(message, persist: false);
            }

            await SaveSessionAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Open conversation failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ConversationOpenFailed", "Не удалось открыть разговор: {0}", ex.Message);
        }
    }

    [RelayCommand]
    private async Task NewChatAsync()
    {
        if (_activeRun is not null) return;
        try
        {
            _conversation.Reset(ConversationStore.NewConversationPath(_conversation.ConversationDirectory));
            ConversationItems.Clear();
            Attachments.Clear();
            _toolCards.Clear();
            await AddMessageAsync(new(MessageRole.Assistant, UiText.Get("Strings.NewConversationReady", "Новый диалог готов."), DateTimeOffset.Now));
            await LoadConversationListAsync();
            await SaveSessionAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.Error("New chat failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ConversationCreateFailed", "Не удалось создать диалог: {0}", ex.Message);
        }
    }

    [RelayCommand]
    private async Task RenameConversationAsync()
    {
        if (_activeRun is not null) return;
        var path = SelectedConversationPath();
        if (path is null) return;
        var name = await _ui.PromptAsync(UiText.Get("Strings.RenameConversation", "Переименовать диалог"), Path.GetFileNameWithoutExtension(path));
        if (string.IsNullOrWhiteSpace(name)) return;
        var safeName = ConversationNaming.Sanitize(name);
        if (safeName.Length == 0) return;
        var destination = ConversationStore.RenamedConversationPath(_conversation.ConversationDirectory, safeName);
        try
        {
            await ConversationStore.RenameAsync(path, destination);
            if (PathsEqual(path, _conversation.ConversationFilePath))
            {
                _conversation.ConversationFilePath = destination;
                _conversation.Title = safeName;
            }

            await ConversationStore.UpdateTitleAsync(destination, safeName);
            await LoadConversationListAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Rename conversation failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ConversationRenameFailed", "Не удалось переименовать: {0}", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteConversationAsync()
    {
        var path = SelectedConversationPath();
        if (path is null || _activeRun is not null) return;
        try
        {
            var snapshot = Conversations.ToList();
            var index = snapshot.FindIndex(item => PathsEqual(item.Path, path));
            await ConversationStore.DeleteAsync(path);
            snapshot.RemoveAt(index);

            if (snapshot.Count > 0)
            {
                // Rebuild the visible list so the deleted element disappears, then position the
                // selection on the element above the deleted one (falling back to the one below).
                Conversations.Clear();
                foreach (var conversation in snapshot) Conversations.Add(conversation);
                SelectedConversation = index > 0 ? snapshot[index - 1] : snapshot[0];
                return;
            }

            _conversation.Reset(ConversationStore.NewConversationPath(_conversation.ConversationDirectory));
            ConversationItems.Clear();
            Attachments.Clear();
            _toolCards.Clear();
            await AddMessageAsync(new(MessageRole.Assistant, UiText.Get("Strings.ConversationDeleted", "Разговор удалён. Новый диалог готов."), DateTimeOffset.Now));
            await LoadConversationListAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error("Delete conversation failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ConversationDeleteFailed", "Не удалось удалить: {0}", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportConversationAsync()
    {
        var path = SelectedConversationPath();
        if (path is null) return;
        var destination = await _ui.PickSaveFileAsync(Path.GetFileName(path));
        if (destination is null) return;
        try
        {
            await ConversationStore.ExportAsync(path, destination);
            ConnectionStatus = UiText.Get("Strings.ConversationExported", "Разговор экспортирован");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error("Export conversation failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ConversationExportFailed", "Не удалось экспортировать: {0}", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ImportConversationAsync()
    {
        if (_activeRun is not null) return;
        var source = await _ui.PickOpenFileAsync();
        if (source is null) return;
        try
        {
            _conversation.LoadVersion++;
            _conversation.ConversationFilePath = await ConversationStore.ImportAsync(source, _conversation.ConversationDirectory, _project.Id);
            var document = await ConversationStore.LoadDocumentAsync(_conversation.ConversationFilePath);
            _conversation.CreatedAt = document?.CreatedAt ?? DateTimeOffset.Now;
            _conversation.Title = document?.Title;
            ConversationItems.Clear();
            _conversation.History.Clear();
            _toolCards.Clear();
            foreach (var message in document?.Messages ?? []) await AddMessageAsync(message, persist: false);
            await LoadConversationListAsync();
            await SaveSessionAsync();
            ConnectionStatus = UiText.Get("Strings.ConversationImported", "Разговор импортирован");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            _logger.Error("Import conversation failed", ex, "ui");
            ConnectionStatus = UiText.Format("Strings.ConversationImportFailed", "Не удалось импортировать: {0}", ex.Message);
        }
    }

    private string? SelectedConversationPath()
    {
        if (SelectedConversation is not { } summary) return null;
        var path = Path.GetFullPath(summary.Path);
        var root = Path.GetFullPath(_conversation.ConversationDirectory) + Path.DirectorySeparatorChar;
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    private static bool PathsEqual(string left, string right) => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
}
