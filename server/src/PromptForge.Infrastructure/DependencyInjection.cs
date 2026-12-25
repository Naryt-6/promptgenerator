using Google.Apis.Auth.OAuth2;
using Google.Cloud.Firestore;
using Google.Cloud.Firestore.V1;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Offline;
using PromptForge.Core.Persistence;
using PromptForge.Core.Services;
using PromptForge.Infrastructure.Gemini;
using PromptForge.Infrastructure.Intelligence;
using PromptForge.Infrastructure.Firestore;

namespace PromptForge.Infrastructure;

/// <summary>Firebase project settings (section <c>Firebase</c>). None of these values are secrets.</summary>
public sealed class FirebaseOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Firebase";

    /// <summary>Firebase / Google Cloud project id. Empty means Firebase is not configured.</summary>
    public string? ProjectId { get; set; }

    /// <summary>Use Firestore for persistence (otherwise sessions are kept in memory).</summary>
    public bool UseFirestore { get; set; } = true;

    /// <summary>Public web-app config used by the browser sign-in page (not secrets).</summary>
    public string? WebApiKey { get; set; }

    /// <summary>Firebase Auth domain; defaults to {projectId}.firebaseapp.com.</summary>
    public string? AuthDomain { get; set; }

    /// <summary>
    /// The auth domain to use: <see cref="AuthDomain"/> when set, otherwise {projectId}.firebaseapp.com, or
    /// null when Firebase is not configured. An empty setting counts as unset (appsettings.json ships one),
    /// because the browser sign-in SDK rejects an empty domain with auth/auth-domain-config-required.
    /// </summary>
    public string? ResolvedAuthDomain =>
        !string.IsNullOrWhiteSpace(AuthDomain) ? AuthDomain.Trim()
        : string.IsNullOrWhiteSpace(ProjectId) ? null
        : $"{ProjectId.Trim()}.firebaseapp.com";

    /// <summary>Firebase web app id, used by the browser sign-in page.</summary>
    public string? AppId { get; set; }

    /// <summary>
    /// Contents of a service-account key (JSON) that may read and write Firestore. Needed only when the
    /// server runs outside Google Cloud (for example on Render); on Cloud Run leave it empty and the
    /// service's own identity is used. This is a secret: set it as a secret environment variable
    /// (Firebase__ServiceAccountJson), never in a committed file.
    /// </summary>
    public string? ServiceAccountJson { get; set; }
}

/// <summary>
/// Where sessions are stored when Firestore is not in use. With <see cref="FilePath"/> set, sessions are
/// written to that folder on disk (survives restarts, works with no internet). Left empty, they are kept
/// in memory and lost when the process stops, which suits tests and quick demos.
/// </summary>
public sealed class StorageOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Storage";

    /// <summary>Folder for the file store. Relative paths are resolved against the working directory.</summary>
    public string? FilePath { get; set; }
}

/// <summary>Describes which engine and store were selected at startup, for logging and the health endpoint.</summary>
public sealed record PromptForgeRuntimeInfo(string Engine, string Store, bool FirebaseAuth);

/// <summary>Registers PromptForge's services with the host.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Parses <see cref="FirebaseOptions.ServiceAccountJson"/> strictly as a service-account key, so no other
    /// credential type can be smuggled in. A malformed value stops startup with a plain message that names the
    /// setting but never echoes its contents, since it is a secret.
    /// </summary>
    private static Google.Apis.Auth.OAuth2.GoogleCredential ServiceAccountCredentialFrom(string json)
    {
        try
        {
            return CredentialFactory.FromJson<ServiceAccountCredential>(json)
                .ToGoogleCredential()
                .CreateScoped(FirestoreClient.DefaultScopes);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
        {
            throw new InvalidOperationException(
                "Firebase__ServiceAccountJson is not a valid service-account key. Paste the whole downloaded JSON file, " +
                "from the first '{' to the last '}', with nothing added or cut off. Hint: " + DescribeKeyProblem(json));
        }
    }

    /// <summary>
    /// Says what looks wrong with a pasted key without revealing any of it: only its length and its shape
    /// (first/last character class, curly quotes, missing fields) are reported.
    /// </summary>
    internal static string DescribeKeyProblem(string json)
    {
        var text = json.Trim();
        var found = $"(found {text.Length} characters";
        if (text.Contains('\u201C') || text.Contains('\u201D'))
        {
            return found + ") it contains curly quotes (\u201C \u201D) instead of straight quotes (\"). A phone keyboard " +
                   "or notes app changed them; copy the file's text from a plain text viewer instead.";
        }
        if (!text.StartsWith('{'))
        {
            return found + ") it does not start with '{'. This box may hold a different value, such as an API key.";
        }
        if (!text.EndsWith('}'))
        {
            return found + ") it does not end with '}', so the end was probably cut off.";
        }
        if (!text.Contains("\"private_key\"", StringComparison.Ordinal) || !text.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal))
        {
            return found + ") it has no private key in it. Download a new JSON key and paste all of it.";
        }
        if (!text.Contains("\"client_email\"", StringComparison.Ordinal))
        {
            return found + ") it has no client_email field, so part of the file is missing.";
        }
        if (text.Length < 1500)
        {
            return found + ") a real key file is about 2,300 characters, so part of it is missing.";
        }
        return found + ") its shape looks right, so a character inside it was probably changed or lost while copying. " +
               "Paste it again from the original file.";
    }

    /// <summary>
    /// Registers PromptForge services. With no Gemini key the rule-based engine is used; with no
    /// Firebase project id sessions are stored on disk or in memory. Both fall-backs suit local development.
    /// </summary>
    public static IServiceCollection AddPromptForge(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<GeminiOptions>(configuration.GetSection(GeminiOptions.SectionName));
        services.Configure<FirebaseOptions>(configuration.GetSection(FirebaseOptions.SectionName));

        var gemini = configuration.GetSection(GeminiOptions.SectionName).Get<GeminiOptions>() ?? new GeminiOptions();
        var firebase = configuration.GetSection(FirebaseOptions.SectionName).Get<FirebaseOptions>() ?? new FirebaseOptions();

        // GEMINI_API_KEY (environment variable or Secret Manager) is the usual way to supply the key.
        var apiKey = string.IsNullOrWhiteSpace(gemini.ApiKey) ? configuration["GEMINI_API_KEY"] : gemini.ApiKey;

        string engine;
        services.AddSingleton<OfflinePromptIntelligence>();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            services.AddSingleton<IPromptIntelligence>(sp => sp.GetRequiredService<OfflinePromptIntelligence>());
            engine = "offline-heuristic";
        }
        else
        {
            services.PostConfigure<GeminiOptions>(o => o.ApiKey = apiKey);
            services.AddHttpClient(GeminiPromptIntelligence.HttpClientName, c =>
            {
                // GeminiPromptIntelligence applies its own (configurable) timeout per call.
                c.Timeout = Timeout.InfiniteTimeSpan;
            });
            services.AddSingleton<GeminiPromptIntelligence>();
            if (gemini.FallBackToRuleBased)
            {
                services.AddSingleton<IPromptIntelligence>(sp => new FallbackPromptIntelligence(
                    sp.GetRequiredService<GeminiPromptIntelligence>(),
                    sp.GetRequiredService<OfflinePromptIntelligence>(),
                    sp.GetRequiredService<ILogger<FallbackPromptIntelligence>>()));
            }
            else
            {
                services.AddSingleton<IPromptIntelligence>(sp => sp.GetRequiredService<GeminiPromptIntelligence>());
            }

            engine = gemini.Model;
        }

        var hasFirebase = !string.IsNullOrWhiteSpace(firebase.ProjectId);
        string store;
        if (hasFirebase && firebase.UseFirestore)
        {
            services.AddSingleton(_ => new FirestoreDbBuilder
            {
                ProjectId = firebase.ProjectId,
                // Null means Google's default credentials (the Cloud Run service identity, or gcloud locally).
                // The JSON is parsed strictly as a service-account key, so no other credential type can be smuggled in.
                GoogleCredential = string.IsNullOrWhiteSpace(firebase.ServiceAccountJson)
                    ? null
                    : ServiceAccountCredentialFrom(firebase.ServiceAccountJson),
                // Honour FIRESTORE_EMULATOR_HOST for local development with the Firebase emulator.
                EmulatorDetection = Google.Api.Gax.EmulatorDetection.EmulatorOrProduction,
            }.Build());
            services.AddSingleton<ISessionRepository, FirestoreSessionRepository>();
            store = "firestore";
        }
        else if (configuration.GetSection(StorageOptions.SectionName).Get<StorageOptions>()?.FilePath is { Length: > 0 } path)
        {
            services.AddSingleton<ISessionRepository>(new FileSessionRepository(path));
            store = "file";
        }
        else
        {
            services.AddSingleton<ISessionRepository, InMemorySessionRepository>();
            store = "in-memory";
        }

        services.AddSingleton(new PromptForgeRuntimeInfo(engine, store, hasFirebase));
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<RefinementService>();
        return services;
    }
}
