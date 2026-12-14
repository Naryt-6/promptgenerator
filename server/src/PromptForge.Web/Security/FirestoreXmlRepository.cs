using System.Xml.Linq;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace PromptForge.Web.Security;

/// <summary>
/// Keeps ASP.NET Core Data Protection keys in Firestore, so every server instance can read the
/// sign-in cookies and antiforgery tokens issued by every other instance.
/// </summary>
/// <remarks>
/// Without a shared key ring, each Cloud Run instance would generate its own keys at startup and
/// users would be signed out whenever a request reached a different or restarted instance.
/// The keys live at <c>_system/data-protection/keys/{id}</c>. Firestore security rules deny all
/// client access to that path; only the server's service account (which bypasses rules) can read it.
/// </remarks>
public sealed class FirestoreXmlRepository(FirestoreDb db) : IXmlRepository
{
    private CollectionReference Keys => db.Collection("_system").Document("data-protection").Collection("keys");

    /// <inheritdoc />
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        // IXmlRepository is synchronous by design; key reads happen rarely (startup and key rotation).
        var snapshot = Keys.GetSnapshotAsync().GetAwaiter().GetResult();
        return snapshot.Documents
            .Select(d => XElement.Parse(d.GetValue<string>("xml")))
            .ToList();
    }

    /// <inheritdoc />
    public void StoreElement(XElement element, string friendlyName)
    {
        var id = string.IsNullOrWhiteSpace(friendlyName) ? Guid.NewGuid().ToString("N") : friendlyName;
        Keys.Document(id)
            .SetAsync(new Dictionary<string, object> { ["xml"] = element.ToString(SaveOptions.DisableFormatting) })
            .GetAwaiter().GetResult();
    }
}
