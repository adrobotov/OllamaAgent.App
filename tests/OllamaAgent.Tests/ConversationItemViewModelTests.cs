using System.Windows.Input;
using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

public sealed class ConversationItemViewModelTests
{
    private sealed class StubCommand : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) { }
    }

    private static MessageViewModel Message(ChatMessage message)
        => new(message, new StubCommand(), new StubCommand(), new StubCommand());

    [Fact]
    public void MessageViewModel_ExposesRoleFlagsAndHeader()
    {
        var viewModel = Message(new ChatMessage(MessageRole.User, "hi", DateTimeOffset.Now));

        Assert.True(viewModel.IsUser);
        Assert.False(viewModel.IsAssistant);
        Assert.False(viewModel.IsTool);
        Assert.False(viewModel.IsSystem);
        Assert.Equal("ВЫ", viewModel.Header);
        Assert.Equal("hi", viewModel.Content);
        Assert.False(viewModel.HasToolName);
        Assert.Equal("", viewModel.ToolLabel);
    }

    [Fact]
    public void MessageViewModel_ToolMessage_ExposesToolLabel()
    {
        var viewModel = Message(new ChatMessage(MessageRole.Tool, "out", DateTimeOffset.Now, "file_read"));

        Assert.True(viewModel.IsTool);
        Assert.True(viewModel.HasToolName);
        Assert.Equal("РЕЗУЛЬТАТ: file_read", viewModel.ToolLabel);
        Assert.Equal("ИНСТРУМЕНТ", viewModel.Header);
    }

    [Fact]
    public void MessageViewModel_ContentAndActionFlagsAreMutable()
    {
        var viewModel = Message(new ChatMessage(MessageRole.Assistant, "a", DateTimeOffset.Now));

        viewModel.Content = "b";
        viewModel.CanEdit = true;
        viewModel.CanRegenerate = true;

        Assert.Equal("b", viewModel.Content);
        Assert.True(viewModel.CanEdit);
        Assert.True(viewModel.CanRegenerate);
    }

    [Fact]
    public void MessageViewModel_ExposesAttachmentsAndImages()
    {
        var message = new ChatMessage(
            MessageRole.User, "with media", DateTimeOffset.Now,
            Images: ["aGVsbG8=", "d29ybGQ="],
            Attachments: [new ChatAttachment("notes.txt", "text/plain", "text")]);

        var viewModel = Message(message);

        Assert.True(viewModel.HasAttachments);
        Assert.Equal("Вложения: notes.txt", viewModel.AttachmentsLabel);
        Assert.True(viewModel.HasImages);
        Assert.Equal("Изображений: 2", viewModel.ImagesLabel);
    }

    [Fact]
    public void MessageViewModel_WithoutAttachments_HidesTheLabels()
    {
        var viewModel = Message(new ChatMessage(MessageRole.User, "plain", DateTimeOffset.Now));

        Assert.False(viewModel.HasAttachments);
        Assert.Equal("", viewModel.AttachmentsLabel);
        Assert.False(viewModel.HasImages);
        Assert.Equal("", viewModel.ImagesLabel);
    }

    [Fact]
    public void ToolCardViewModel_MapsLifecycleStates()
    {
        var viewModel = new ToolCardViewModel(new ToolExecutionEvent("1", "t", "arg", ToolExecutionStatus.Started, DateTimeOffset.Now), new StubCommand(), new StubCommand());

        Assert.Equal("Ожидание результата...", viewModel.StatusText);
        Assert.True(viewModel.CanCancel);
        Assert.False(viewModel.CanRetry);
        Assert.False(viewModel.IsCompleted);

        viewModel.Apply(new ToolExecutionEvent("1", "t", "arg", ToolExecutionStatus.Completed, DateTimeOffset.Now, DateTimeOffset.Now.AddSeconds(1), "ok"));

        Assert.True(viewModel.IsCompleted);
        Assert.True(viewModel.CanRetry);
        Assert.False(viewModel.CanCancel);
        Assert.Equal("ok", viewModel.Output);

        viewModel.Apply(new ToolExecutionEvent("1", "t", "arg", ToolExecutionStatus.Failed, DateTimeOffset.Now, DateTimeOffset.Now, Error: "boom"));

        Assert.True(viewModel.IsFailed);
        Assert.False(viewModel.IsCompleted);
        Assert.Equal("boom", viewModel.Output);
    }

    [Fact]
    public void ToolOptionViewModel_ReplacesUnderscoresAndToggles()
    {
        var viewModel = new ToolOptionViewModel("file_read", true);

        Assert.Equal("file read", viewModel.DisplayName);
        Assert.Equal("file_read", viewModel.Name);
        Assert.True(viewModel.IsChecked);

        viewModel.IsChecked = false;

        Assert.False(viewModel.IsChecked);
    }

    [Fact]
    public void WorkflowItemViewModel_FormatsTextAndKeepsEntry()
    {
        var entry = new WorkflowEntry("1", "git_status", ToolExecutionStatus.Completed, DateTimeOffset.Now, DateTimeOffset.Now, "clean");

        var viewModel = new WorkflowItemViewModel(entry, new StubCommand());

        Assert.Equal("git_status", viewModel.Name);
        Assert.Contains("git_status", viewModel.Text, StringComparison.Ordinal);
        Assert.Same(entry, viewModel.Entry);
    }

    [Fact]
    public void StreamingMessageViewModel_ContentIsMutable()
    {
        var viewModel = new StreamingMessageViewModel();

        Assert.Equal("", viewModel.Content);

        viewModel.Content = "abc";

        Assert.Equal("abc", viewModel.Content);
    }
}
