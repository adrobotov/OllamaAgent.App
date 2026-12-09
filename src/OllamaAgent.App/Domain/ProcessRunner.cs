using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OllamaAgent.App;

/// <summary>
/// Runs one executable and reports the outcome as text. The seam that lets tool tests assert which
/// executable and arguments a tool decided to start without spawning a real process.
/// </summary>
public interface IProcessRunner
{
    /// <summary>Runs <paramref name="executable"/>; failure is reported through <see cref="ToolResult"/>, never thrown.</summary>
    Task<ToolResult> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

/// <summary>
/// Starts one executable directly, with no shell in between, and returns its combined output.
/// </summary>
/// <remarks>
/// No shell means no shell operators to reason about: the argument list reaches the process verbatim.
/// Batch scripts are refused on Windows because the only way to run them is through a shell, which would
/// reintroduce exactly the parsing this class avoids.
/// </remarks>
internal sealed class ProcessRunner(string? workingDirectory, TimeSpan commandTimeout, ToolOutputLimiter output) : IProcessRunner
{
    /// <summary>
    /// Runs <paramref name="executable"/> and reports failure through <see cref="ToolResult"/> rather than
    /// throwing, so a failing or hanging command reaches the model as text instead of an exception.
    /// </summary>
    public async Task<ToolResult> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(executable)) return new(false, "Executable is required.");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            && (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
            return new(false, $"Batch script cannot be executed directly: {executable}");

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var value in arguments) startInfo.ArgumentList.Add(value);
        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process is null) return new(false, $"Failed to start executable: {executable}");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(commandTimeout);
            var outputTask = output.ReadLimitedAsync(process.StandardOutput, timeout.Token);
            var errorTask = output.ReadLimitedAsync(process.StandardError, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var standardOutput = await outputTask;
            var standardError = await errorTask;
            var combined = string.IsNullOrWhiteSpace(standardError) ? standardOutput : standardOutput + Environment.NewLine + standardError;
            return new(process.ExitCode == 0, output.Limit(combined));
        }
        catch (OperationCanceledException)
        {
            // The timeout and the user share this catch; only the caller's token says which one fired.
            try { process?.Kill(entireProcessTree: true); } catch { }
            return new(false, cancellationToken.IsCancellationRequested ? "Command canceled." : "Command timed out.");
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }
}
