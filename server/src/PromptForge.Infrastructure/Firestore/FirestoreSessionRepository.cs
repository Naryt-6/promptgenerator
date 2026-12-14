using System.Text.Json;
using Google.Cloud.Firestore;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;
using PromptForge.Core.Persistence;

namespace PromptForge.Infrastructure.Firestore;

/// <summary>
/// Stores sessions at users/{uid}/sessions/{sessionId}. Summary fields are stored as
/// top-level fields for listing and ordering; the full aggregate is stored as JSON.
/// </summary>
public sealed class FirestoreSessionRepository(FirestoreDb db) : ISessionRepository
{
    private const int SchemaVersion = 1;

    private CollectionReference Sessions(string ownerId) =>
        db.Collection("users").Document(ownerId).Collection("sessions");

    /// <inheritdoc />
    public async Task<RefinementSession?> GetAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default)
    {
        var snapshot = await Sessions(ownerId).Document(sessionId).GetSnapshotAsync(cancellationToken);
        return snapshot.Exists ? FromSnapshot(snapshot) : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SessionSummary>> ListAsync(string ownerId, int limit, CancellationToken cancellationToken = default)
    {
        var query = Sessions(ownerId).OrderByDescending("updatedAt").Limit(limit)
            .Select("title", "status", "strictMode", "confidence", "createdAt", "updatedAt");
        var result = await query.GetSnapshotAsync(cancellationToken);

        return result.Documents.Select(d => new SessionSummary(
            d.Id,
            d.GetValue<string>("title"),
            Enum.Parse<SessionStatus>(d.GetValue<string>("status"), ignoreCase: true),
            d.GetValue<bool>("strictMode"),
            d.TryGetValue<int?>("confidence", out var c) ? c : null,
            d.GetValue<Timestamp>("createdAt").ToDateTimeOffset(),
            d.GetValue<Timestamp>("updatedAt").ToDateTimeOffset())).ToList();
    }

    /// <inheritdoc />
    public Task SaveAsync(RefinementSession session, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object?>
        {
            ["title"] = session.Title,
            ["status"] = session.Status.ToString(),
            ["strictMode"] = session.Options.StrictMode,
            ["confidence"] = session.CurrentRound?.Confidence.Effective,
            ["createdAt"] = Timestamp.FromDateTimeOffset(session.CreatedAt),
            ["updatedAt"] = Timestamp.FromDateTimeOffset(session.UpdatedAt),
            ["schemaVersion"] = SchemaVersion,
            ["payload"] = JsonSerializer.Serialize(session, SessionJson.Options),
        };
        return Sessions(session.OwnerId).Document(session.Id).SetAsync(data, cancellationToken: cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string ownerId, string sessionId, CancellationToken cancellationToken = default)
    {
        var doc = Sessions(ownerId).Document(sessionId);
        var snapshot = await doc.GetSnapshotAsync(cancellationToken);
        if (!snapshot.Exists)
        {
            return false;
        }

        await doc.DeleteAsync(cancellationToken: cancellationToken);
        return true;
    }

    private static RefinementSession FromSnapshot(DocumentSnapshot snapshot) =>
        JsonSerializer.Deserialize<RefinementSession>(snapshot.GetValue<string>("payload"), SessionJson.Options)
        ?? throw new InvalidOperationException($"Session document {snapshot.Id} has no payload.");
}
