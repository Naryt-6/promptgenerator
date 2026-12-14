using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;

namespace PromptForge.Core.Persistence;

/// <summary>
/// Stores sessions as JSON files on the local disk, for running the web app fully offline
/// (no Firebase) without losing history when the server restarts.
/// </summary>
/// <remarks>
/// Layout: <c>{root}/{sha256(ownerId)}/{sessionId}.json</c>. The owner id is hashed so it can never
/// be used to escape the root folder, and session ids are checked against a strict pattern for the
/// same reason. Writes go to a temporary file first and are then moved into place, so a crash
/// mid-write cannot leave a half-written session behind. A single lock serialises access, which is
/// plenty for the one-user, one-machine case this store is meant for.
/// </remarks>
public sealed partial class FileSessionRepository : ISessionRepository
{
    private readonly string _root;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>Creates the store, creating <paramref name="rootDirectory"/> if it does not exist.</summary>
    public FileSessionRepository(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _root = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(_root);
    }

    /// <inheritdoc />
    public async Task<RefinementSession?> GetAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default)
    {
        if (!IsValidId(sessionId))
        {
            return null;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var path = SessionPath(ownerId, sessionId);
            return File.Exists(path) ? await ReadAsync(path, cancellationToken) : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SessionSummary>> ListAsync(string ownerId, int limit, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var folder = OwnerFolder(ownerId);
            if (!Directory.Exists(folder))
            {
                return [];
            }

            var sessions = new List<RefinementSession>();
            foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
            {
                // A corrupt file should not take the whole history down with it; skip it.
                if (await TryReadAsync(file, cancellationToken) is { } session)
                {
                    sessions.Add(session);
                }
            }

            return sessions
                .OrderByDescending(s => s.UpdatedAt)
                .Take(limit)
                .Select(SessionJson.ToSummary)
                .ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync(RefinementSession session, CancellationToken cancellationToken = default)
    {
        if (!IsValidId(session.Id))
        {
            throw new ArgumentException($"Invalid session id '{session.Id}'.", nameof(session));
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(OwnerFolder(session.OwnerId));
            var path = SessionPath(session.OwnerId, session.Id);
            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(session, SessionJson.Options), cancellationToken);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default)
    {
        if (!IsValidId(sessionId))
        {
            return false;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var path = SessionPath(ownerId, sessionId);
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
        finally
        {
            _lock.Release();
        }
    }

    private string OwnerFolder(string ownerId) =>
        Path.Combine(_root, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ownerId))));

    private string SessionPath(string ownerId, string sessionId) =>
        Path.Combine(OwnerFolder(ownerId), sessionId + ".json");

    private static async Task<RefinementSession> ReadAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<RefinementSession>(stream, SessionJson.Options, ct)
            ?? throw new InvalidDataException($"Session file '{path}' is empty.");
    }

    private static async Task<RefinementSession?> TryReadAsync(string path, CancellationToken ct)
    {
        try
        {
            return await ReadAsync(path, ct);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or IOException)
        {
            return null;
        }
    }

    /// <summary>Session ids are generated as GUIDs; anything else (dots, slashes) is rejected.</summary>
    private static bool IsValidId(string id) => SafeId().IsMatch(id);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex SafeId();
}
