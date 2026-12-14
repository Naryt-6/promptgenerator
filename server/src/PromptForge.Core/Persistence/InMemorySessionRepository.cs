using System.Collections.Concurrent;
using System.Text.Json;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;

namespace PromptForge.Core.Persistence;

/// <summary>
/// Process-local repository for development and tests. Sessions are stored as JSON
/// so callers never share mutable instances with the store.
/// </summary>
public sealed class InMemorySessionRepository : ISessionRepository
{
    private readonly ConcurrentDictionary<(string Owner, string Id), string> _store = new();

    /// <inheritdoc />
    public Task<RefinementSession?> GetAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.TryGetValue((ownerId, sessionId), out var json)
            ? JsonSerializer.Deserialize<RefinementSession>(json, SessionJson.Options)
            : null);

    /// <inheritdoc />
    public Task<IReadOnlyList<SessionSummary>> ListAsync(string ownerId, int limit, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SessionSummary> list = _store
            .Where(kv => kv.Key.Owner == ownerId)
            .Select(kv => JsonSerializer.Deserialize<RefinementSession>(kv.Value, SessionJson.Options)!)
            .OrderByDescending(s => s.UpdatedAt)
            .Take(limit)
            .Select(SessionJson.ToSummary)
            .ToList();
        return Task.FromResult(list);
    }

    /// <inheritdoc />
    public Task SaveAsync(RefinementSession session, CancellationToken cancellationToken = default)
    {
        _store[(session.OwnerId, session.Id)] = JsonSerializer.Serialize(session, SessionJson.Options);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.TryRemove((ownerId, sessionId), out _));
}
