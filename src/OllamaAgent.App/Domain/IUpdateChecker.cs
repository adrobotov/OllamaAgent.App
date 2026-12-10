namespace OllamaAgent.App;

/// <summary>
/// A release that is newer than the running one, together with the page the user can download it from.
/// </summary>
public sealed record UpdateInfo(Version Version, Uri DownloadUri);

/// <summary>
/// Looks for a newer release of the application.
/// </summary>
/// <remarks>
/// The check is a convenience, never a gate: it answers <c>null</c> when nothing newer was found and
/// also when the check could not be completed, because a missing update prompt must not be a reason to
/// keep the user from working with the agent.
/// </remarks>
public interface IUpdateChecker
{
    /// <summary>
    /// Returns the newer release, or <c>null</c> when the published version is not newer than
    /// <paramref name="current"/> or the check failed. Cancelling <paramref name="cancellationToken"/>
    /// is rethrown, so a caller that shuts down is not told the application is up to date.
    /// </summary>
    Task<UpdateInfo?> CheckAsync(Version current, CancellationToken cancellationToken = default);
}
