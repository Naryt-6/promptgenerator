using System.Text.Json;
using System.Text.Json.Serialization;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;

namespace PromptForge.Core.Persistence;

/// <summary>Shared JSON settings for persisting sessions and for the public API.</summary>
public static class SessionJson
{
    /// <summary>Options used to persist sessions.</summary>
    public static readonly JsonSerializerOptions Options = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    /// <summary>Applies the camelCase naming and enum settings to existing options (used for the HTTP pipeline).</summary>
    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        if (!options.Converters.OfType<JsonStringEnumConverter>().Any())
        {
            options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        }

        return options;
    }

    /// <summary>Builds the history-list row for a session.</summary>
    public static SessionSummary ToSummary(RefinementSession s) => new(
        s.Id,
        s.Title,
        s.Status,
        s.Options.StrictMode,
        s.CurrentRound?.Confidence.Effective,
        s.CreatedAt,
        s.UpdatedAt);
}
