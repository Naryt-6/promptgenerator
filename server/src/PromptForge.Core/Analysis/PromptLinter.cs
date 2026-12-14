using System.Text.RegularExpressions;
using PromptForge.Core.Domain;

namespace PromptForge.Core.Analysis;

/// <summary>
/// Fast, deterministic prompt checks that run before any model call.
/// Findings are shown to the user immediately and passed to the analyser as hints.
/// </summary>
public static partial class PromptLinter
{
    /// <summary>Longest prompt accepted, in characters.</summary>
    public const int MaxPromptLength = 20_000;

    private sealed record Rule(string Id, Severity Severity, Func<string, IEnumerable<LintFinding>> Check);

    private static readonly Rule[] Rules =
    [
        new("PF001", Severity.High, CheckTooShort),
        new("PF002", Severity.Medium, p => MatchAll(p, VagueQuantifier(), "PF002", Severity.Medium,
            m => $"\"{m}\" is a vague quantity. State an exact number or range.")),
        new("PF003", Severity.Medium, p => MatchAll(p, SubjectiveQuality(), "PF003", Severity.Medium,
            m => $"\"{m}\" is subjective. Define what it means in measurable terms.")),
        new("PF004", Severity.Medium, CheckNoOutputFormat),
        new("PF005", Severity.Low, CheckNoLength),
        new("PF006", Severity.High, CheckDanglingReference),
        new("PF007", Severity.Low, CheckManyQuestions),
        new("PF008", Severity.Low, CheckNoRoleOrAudience),
        new("PF009", Severity.Low, p => MatchAll(p, Hedge(), "PF009", Severity.Low,
            m => $"\"{m}\" makes the instruction optional. State it as a requirement or remove it.")),
        new("PF010", Severity.High, CheckConflictingLength),
        new("PF011", Severity.Medium, p => MatchAll(p, TimeSensitive(), "PF011", Severity.Medium,
            m => $"\"{m}\" depends on current information the model may not have. Give a date or the source data.").Take(1)),
        new("PF012", Severity.High, p => MatchAll(p, Placeholder(), "PF012", Severity.High,
            m => $"Unfilled placeholder \"{m}\".")),
    ];

    /// <summary>Runs every rule and returns findings, most severe first, then by position.</summary>
    public static IReadOnlyList<LintFinding> Lint(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return [];
        }

        return Rules.SelectMany(r => r.Check(prompt))
                    .OrderByDescending(f => f.Severity)
                    .ThenBy(f => f.Start ?? int.MaxValue)
                    .ToList();
    }

    /// <summary>A 0-100 surface-quality indicator for display. It never gates a rewrite.</summary>
    public static int ClarityScore(IReadOnlyList<LintFinding> findings)
    {
        var penalty = findings.Sum(f => f.Severity switch
        {
            Severity.High => 15,
            Severity.Medium => 7,
            _ => 3,
        });
        return Math.Clamp(100 - penalty, 0, 100);
    }

    /// <summary>Counts words (letters, digits, apostrophes and hyphens).</summary>
    public static int WordCount(string text) => WordRegex().Count(text);

    private static IEnumerable<LintFinding> CheckTooShort(string prompt)
    {
        var words = WordCount(prompt);
        if (words < 8)
        {
            yield return new LintFinding
            {
                RuleId = "PF001",
                Severity = Severity.High,
                Message = $"The prompt has {words} word(s). Short prompts force the model to guess the goal, audience and format.",
            };
        }
    }

    private static IEnumerable<LintFinding> CheckNoOutputFormat(string prompt)
    {
        if (!OutputFormat().IsMatch(prompt))
        {
            yield return new LintFinding
            {
                RuleId = "PF004",
                Severity = Severity.Medium,
                Message = "No output format is specified (for example: bullet list, table, JSON, a code block, or an aspect ratio for images).",
            };
        }
    }

    private static IEnumerable<LintFinding> CheckNoLength(string prompt)
    {
        if (!LengthSpec().IsMatch(prompt) && !LengthWord().IsMatch(prompt))
        {
            yield return new LintFinding
            {
                RuleId = "PF005",
                Severity = Severity.Low,
                Message = "No length or size is given (for example: \"under 200 words\", \"5 items\", \"15 seconds\").",
            };
        }
    }

    private static IEnumerable<LintFinding> CheckDanglingReference(string prompt)
    {
        // Only flag when the prompt does not appear to include the material (a long body, a code block or a colon-introduced section).
        var includesMaterial = WordCount(prompt) > 60 || prompt.Contains("```", StringComparison.Ordinal) || IntroducedBlock().IsMatch(prompt);
        var match = DanglingStart().Match(prompt);
        if (!match.Success && !includesMaterial)
        {
            match = VerbThenReference().Match(prompt);
        }

        if (match.Success && !includesMaterial)
        {
            yield return new LintFinding
            {
                RuleId = "PF006",
                Severity = Severity.High,
                Message = $"The prompt opens with \"{match.Value.Trim()}\", which refers to something the model cannot see. Include the material itself.",
                Excerpt = match.Value.Trim(),
                Start = match.Index,
                Length = match.Length,
            };
        }
    }

    private static IEnumerable<LintFinding> CheckManyQuestions(string prompt)
    {
        var count = prompt.Count(c => c == '?');
        if (count > 2)
        {
            yield return new LintFinding
            {
                RuleId = "PF007",
                Severity = Severity.Low,
                Message = $"The prompt asks {count} questions. Say whether all must be answered, and in what order or structure.",
            };
        }
    }

    private static IEnumerable<LintFinding> CheckNoRoleOrAudience(string prompt)
    {
        if (!RoleOrAudience().IsMatch(prompt))
        {
            yield return new LintFinding
            {
                RuleId = "PF008",
                Severity = Severity.Low,
                Message = "No role for the model or audience for the output is stated.",
            };
        }
    }

    private static IEnumerable<LintFinding> CheckConflictingLength(string prompt)
    {
        var brief = BriefWord().Match(prompt);
        var detailed = DetailedWord().Match(prompt);
        if (brief.Success && detailed.Success)
        {
            yield return new LintFinding
            {
                RuleId = "PF010",
                Severity = Severity.High,
                Message = $"\"{brief.Value}\" and \"{detailed.Value}\" pull in opposite directions. Decide which matters more, or give a word count.",
                Excerpt = $"{brief.Value} / {detailed.Value}",
            };
        }
    }

    private static IEnumerable<LintFinding> MatchAll(
        string prompt, Regex regex, string ruleId, Severity severity, Func<string, string> message)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in regex.Matches(prompt))
        {
            if (seen.Add(m.Value))
            {
                yield return new LintFinding
                {
                    RuleId = ruleId,
                    Severity = severity,
                    Message = message(m.Value),
                    Excerpt = m.Value,
                    Start = m.Index,
                    Length = m.Length,
                };
            }
        }
    }

    [GeneratedRegex(@"\b[\p{L}\p{N}'-]+\b")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"\b(some|a few|several|many|various|a lot of|lots of|a bunch of|etc\.?|and so on|stuff|things)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VagueQuantifier();

    [GeneratedRegex(@"\b(good|nice|great|better|best|interesting|engaging|high[- ]quality|professional|modern|clean|amazing|awesome|cool|catchy|compelling|appropriate)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SubjectiveQuality();

    [GeneratedRegex(@"\b(list|bullet|table|json|yaml|xml|csv|markdown|html|paragraph|essay|outline|code block|function|class|script|format|template|headings?|sections?|aspect ratio|resolution|\d+\s?x\s?\d+|fps|png|jpe?g|mp3|wav|mp4|schema|step[- ]by[- ]step|numbered)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OutputFormat();

    [GeneratedRegex(@"\b\d+\s*(-|to)?\s*\d*\s*(words?|sentences?|paragraphs?|pages?|characters?|chars|tokens?|lines?|items?|bullets?|points?|examples?|seconds?|secs?|minutes?|mins?|slides?|steps?|px|pixels?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LengthSpec();

    [GeneratedRegex(@"\b(one|two|three|four|five|six|seven|eight|nine|ten|single)\s+(words?|sentences?|paragraphs?|pages?|lines?|items?|bullets?|points?|examples?|slides?|steps?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LengthWord();

    [GeneratedRegex(@"^\s*(it|this|that|these|those|they|the above|the following|same as before|as discussed)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DanglingStart();

    [GeneratedRegex(@"^\s*(please\s+)?\w+\s+(it|this|these|those|the above)\b(?!\s+(is|are|was|were)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex VerbThenReference();

    [GeneratedRegex(@":\s*\n\s*\S")]
    private static partial Regex IntroducedBlock();

    [GeneratedRegex(@"\b(you are|act as|acting as|as an? \w+|role|persona|audience|for (beginners|experts|developers|students|children|kids|executives|customers|readers|users|engineers|managers)|readers?|target users?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoleOrAudience();

    [GeneratedRegex(@"\b(maybe|perhaps|if possible|try to|kind of|sort of|somewhat|might want to|could you possibly)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Hedge();

    [GeneratedRegex(@"\b(brief|short|concise|succinct|one[- ]liner)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BriefWord();

    [GeneratedRegex(@"\b(detailed|comprehensive|in[- ]depth|exhaustive|thorough)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DetailedWord();

    [GeneratedRegex(@"\b(latest|current(ly)?|today'?s?|recent(ly)?|this (year|month|week)|right now|up[- ]to[- ]date|newest|trending)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TimeSensitive();

    [GeneratedRegex(@"(\[[^\]\n]{0,40}\]|\{\{?[^}\n]{0,40}\}?\}|<insert[^>\n]*>|\bTODO\b|\bTBD\b|\bXXX\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();
}
