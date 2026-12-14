using System.Text.Json;
using System.Text.Json.Nodes;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Analysis;
using PromptForge.Core.Domain;
using PromptForge.Core.Offline;
using PromptForge.Core.Persistence;

namespace PromptForge.Tests;

/// <summary>
/// Keeps the C# rule engine and its Dart port (mobile/lib/offline) in step. Both test suites read
/// shared/engine-fixtures.json and must produce exactly the expected values recorded there.
/// </summary>
/// <remarks>
/// After an intentional rule change, regenerate the expectations from the C# engine with
/// <c>PF_WRITE_FIXTURES=1 dotnet test --filter SharedFixtures</c>, then make the Dart tests pass.
/// </remarks>
public class SharedFixturesTests
{
    private static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "shared", "engine-fixtures.json")))
        {
            dir = dir.Parent;
        }

        return dir is null
            ? throw new FileNotFoundException("shared/engine-fixtures.json not found above the test output folder.")
            : Path.Combine(dir.FullName, "shared", "engine-fixtures.json");
    }

    /// <summary>What the engine produces for one prompt, in the fixture's JSON shape.</summary>
    private static async Task<JsonObject> Compute(string prompt)
    {
        var lint = PromptLinter.Lint(prompt);
        var analysis = await new OfflinePromptIntelligence().AnalyzeAsync(
            new AnalysisContext(prompt, new RefinementOptions(), lint, [], 1));

        string Camel<T>(T value) => JsonSerializer.Serialize(value, SessionJson.Options).Trim('"');

        return new JsonObject
        {
            ["ruleIds"] = new JsonArray(lint.Select(f => (JsonNode)f.RuleId).ToArray()),
            ["clarityScore"] = PromptLinter.ClarityScore(lint),
            ["wordCount"] = PromptLinter.WordCount(prompt),
            ["detectedModality"] = Camel(analysis.DetectedModality),
            ["questionDimensions"] = new JsonArray(analysis.Questions.Select(q => (JsonNode)Camel(q.Dimension)).ToArray()),
            ["rubricScore"] = ConfidenceCalculator.RubricScore(analysis.Dimensions),
            ["confidence"] = analysis.Confidence,
        };
    }

    [Fact]
    public async Task SharedFixtures_MatchTheCSharpEngine()
    {
        var path = FixturePath();
        var root = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        var cases = root["cases"]!.AsArray();
        var write = Environment.GetEnvironmentVariable("PF_WRITE_FIXTURES") == "1";

        foreach (var node in cases)
        {
            var item = node!.AsObject();
            var prompt = item["prompt"]!.GetValue<string>();
            var actual = await Compute(prompt);

            if (write)
            {
                item["expected"] = actual;
            }
            else
            {
                Assert.True(item["expected"] is not null, $"No expectations recorded for: {prompt}");
                Assert.Equal(item["expected"]!.ToJsonString(), actual.ToJsonString());
            }
        }

        if (write)
        {
            await File.WriteAllTextAsync(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }
    }
}
