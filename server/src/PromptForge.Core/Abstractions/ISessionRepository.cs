using PromptForge.Core.Domain;

namespace PromptForge.Core.Abstractions;

/// <summary>A row in the history list: enough to show and sort sessions without loading them.</summary>
/// <param name="Id">Session id.</param>
/// <param name="Title">Short title.</param>
/// <param name="Status">Workflow status.</param>
/// <param name="StrictMode">Whether strict mode is on.</param>
/// <param name="Confidence">Latest effective confidence, if analysed.</param>
/// <param name="CreatedAt">When the session was started.</param>
/// <param name="UpdatedAt">When it last changed.</param>
public sealed record SessionSummary(
    string Id,
    string Title,
    SessionStatus Status,
    bool StrictMode,
    int? Confidence,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Storage for sessions. Every method is scoped to an owner (the Firebase uid), so one user can
/// never read or change another user's sessions. Implementations: Firestore (production),
/// files on disk (offline installs) and memory (tests).
/// </summary>
public interface ISessionRepository
{
    /// <summary>Loads a session, or returns null when it does not exist for this owner.</summary>
    Task<RefinementSession?> GetAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Lists the owner's sessions, most recently updated first.</summary>
    Task<IReadOnlyList<SessionSummary>> ListAsync(string ownerId, int limit, CancellationToken cancellationToken = default);

    /// <summary>Inserts or replaces a session (keyed by its owner and id).</summary>
    Task SaveAsync(RefinementSession session, CancellationToken cancellationToken = default);

    /// <summary>Deletes a session; returns false when it did not exist for this owner.</summary>
    Task<bool> DeleteAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default);
}
