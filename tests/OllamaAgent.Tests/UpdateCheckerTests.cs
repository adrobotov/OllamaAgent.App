using System.Net;
using OllamaAgent.App;
using OllamaAgent.App.UI.ViewModels;

namespace OllamaAgent.Tests;

// The update check runs on every start and must never take the application down with it, so the
// assertions here are about what the caller can observe: an UpdateInfo when a newer release exists,
// and null for every reason the network or the API can fail.
public sealed class UpdateCheckerTests
{
    private const string ReleaseJson = """
        {"tag_name":"v0.7.3","html_url":"https://github.com/adrobotov/OllamaAgent.App/releases/tag/v0.7.3","assets":[]}
        """;

    [Fact]
    public async Task CheckAsyncReturnsNullWhenThePublishedVersionIsNotNewer()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(new StubHandler(ReleaseJson)));

        var result = await checker.CheckAsync(new Version(0, 7, 3));

        Assert.Null(result);
    }

    [Fact]
    public async Task CheckAsyncReturnsNullWhenThePublishedVersionIsOlder()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(new StubHandler(ReleaseJson)));

        var result = await checker.CheckAsync(new Version(0, 7, 4));

        Assert.Null(result);
    }

    [Fact]
    public async Task CheckAsyncReportsANewerReleaseWithItsDownloadPage()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(new StubHandler(ReleaseJson)));

        var result = await checker.CheckAsync(new Version(0, 7, 2));

        Assert.NotNull(result);
        Assert.Equal(new Version(0, 7, 3), result!.Version);
        Assert.Equal(new Uri("https://github.com/adrobotov/OllamaAgent.App/releases/tag/v0.7.3"), result.DownloadUri);
    }

    [Fact]
    public async Task CheckAsyncIgnoresAPrereleaseSuffixOnTheTag()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(
            new StubHandler("""{"tag_name":"v0.8.0-rc.1","html_url":"https://example.test/r","assets":[]}""")));

        var result = await checker.CheckAsync(new Version(0, 7, 2));

        Assert.Equal(new Version(0, 8, 0), result?.Version);
    }

    [Fact]
    public async Task CheckAsyncFallsBackToTheFirstAssetWhenTheReleaseHasNoPage()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(new StubHandler("""
            {"tag_name":"0.9.0","assets":[{"browser_download_url":"https://example.test/ollama-agent.msix"}]}
            """)));

        var result = await checker.CheckAsync(new Version(0, 7, 2));

        Assert.Equal(new Uri("https://example.test/ollama-agent.msix"), result?.DownloadUri);
    }

    [Fact]
    public async Task CheckAsyncSwallowsNetworkFailure()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(new ThrowingHandler()));

        var result = await checker.CheckAsync(new Version(0, 7, 2));

        Assert.Null(result);
    }

    [Fact]
    public async Task CheckAsyncSwallowsAnApiFailure()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(
            new StatusHandler(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}")));

        var result = await checker.CheckAsync(new Version(0, 7, 2));

        Assert.Null(result);
    }

    [Fact]
    public async Task CheckAsyncSwallowsABodyThatIsNotARelease()
    {
        var checker = new UpdateChecker(new RecordingHttpClientProvider(new StubHandler("{\"message\":\"Moved\"}")));

        var result = await checker.CheckAsync(new Version(0, 7, 2));

        Assert.Null(result);
    }

    [Fact]
    public async Task CheckAsyncSendsTheVersionInTheUserAgent()
    {
        var handler = new CapturingHandler();

        await new UpdateChecker(new RecordingHttpClientProvider(handler)).CheckAsync(new Version(0, 7, 2));

        Assert.Contains($"OllamaAgent/{ProductInfo.Version}", handler.CapturedRequest?.Headers.UserAgent.ToString() ?? "");
    }

    [Fact]
    public async Task CheckAsyncRethrowsCancellationFromTheCaller()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var checker = new UpdateChecker(new RecordingHttpClientProvider(new CancellingHandler()));

        // HttpClient wraps the handler's OperationCanceledException in a TaskCanceledException, so the
        // contract is asserted on the base type: a caller's cancellation is propagated, not swallowed.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => checker.CheckAsync(new Version(0, 7, 2), cancelled.Token));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("no network");
    }

    private sealed class CancellingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ReleaseJson) });
        }
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ReleaseJson) });
        }

        public HttpRequestMessage? CapturedRequest { get; private set; }
    }
}

/// <summary>
/// The view model side of the check: the banner has to stay hidden until the feed answers, and the button
/// has to hand the release page to the window.
/// </summary>
public sealed class MainViewModelUpdateTests
{
    private static readonly Uri DownloadPage = new("https://github.com/adrobotov/OllamaAgent.App/releases/tag/v9.0.0");

    [Fact]
    public async Task InitializeAsyncShowsTheBannerOnceTheFeedAnswers()
    {
        var gate = new TaskCompletionSource<UpdateInfo?>();
        var viewModel = new MainViewModel(
            new NullAppLogger(), new StubRuntimeFactory(), new StubUiInteraction(), updateChecker: new GatedUpdateChecker(gate));

        await viewModel.InitializeAsync();
        Assert.False(viewModel.HasUpdate);

        gate.SetResult(new UpdateInfo(new Version(9, 0, 0), DownloadPage));
        await WaitUntilAsync(() => viewModel.HasUpdate);

        Assert.True(viewModel.HasUpdate);
        Assert.Contains("9.0.0", viewModel.UpdateText);
    }

    [Fact]
    public async Task InitializeAsyncKeepsTheBannerHiddenWhenNothingNewerExists()
    {
        var gate = new TaskCompletionSource<UpdateInfo?>();
        var viewModel = new MainViewModel(
            new NullAppLogger(), new StubRuntimeFactory(), new StubUiInteraction(), updateChecker: new GatedUpdateChecker(gate));

        await viewModel.InitializeAsync();
        gate.SetResult(null);
        await WaitUntilAsync(() => gate.Task.IsCompleted);

        Assert.False(viewModel.HasUpdate);
        Assert.Equal("", viewModel.UpdateText);
    }

    [Fact]
    public async Task OpenUpdateCommandHandsTheReleasePageToTheWindow()
    {
        var gate = new TaskCompletionSource<UpdateInfo?>();
        var ui = new StubUiInteraction();
        var viewModel = new MainViewModel(
            new NullAppLogger(), new StubRuntimeFactory(), ui, updateChecker: new GatedUpdateChecker(gate));

        await viewModel.InitializeAsync();
        gate.SetResult(new UpdateInfo(new Version(9, 0, 0), DownloadPage));
        await WaitUntilAsync(() => viewModel.HasUpdate);

        await viewModel.OpenUpdateCommand.ExecuteAsync(null);

        Assert.Equal(DownloadPage, Assert.Single(ui.OpenedUris));
    }

    /// <summary>Waits for a continuation the view model started without awaiting it.</summary>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
            await Task.Delay(10);

        Assert.True(condition(), "The view model never finished the update check.");
    }

    private sealed class GatedUpdateChecker(TaskCompletionSource<UpdateInfo?> gate) : IUpdateChecker
    {
        public Task<UpdateInfo?> CheckAsync(Version current, CancellationToken cancellationToken = default) => gate.Task;
    }
}

