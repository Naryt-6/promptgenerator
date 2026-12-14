using PromptForge.Core.Analysis;
using PromptForge.Core.Domain;

namespace PromptForge.Tests;

public class PromptLinterTests
{
    private static IEnumerable<string> Rules(string prompt) => PromptLinter.Lint(prompt).Select(f => f.RuleId);

    [Fact]
    public void ShortPrompt_IsFlagged() => Assert.Contains("PF001", Rules("Write a poem"));

    [Fact]
    public void VagueAndSubjectiveWords_AreFlagged()
    {
        var rules = Rules("Write some good examples of engaging emails for customers, etc.").ToList();
        Assert.Contains("PF002", rules);
        Assert.Contains("PF003", rules);
    }

    [Fact]
    public void DanglingReference_AtStart_IsFlagged() =>
        Assert.Contains("PF006", Rules("Rewrite this so it sounds better and is suitable for a board meeting."));

    [Fact]
    public void Reference_WithMaterialIncluded_IsNotFlagged() =>
        Assert.DoesNotContain("PF006", Rules("Rewrite this email for a board audience:\nHi team, the launch slipped a week."));

    [Fact]
    public void ConflictingLength_IsFlagged() =>
        Assert.Contains("PF010", Rules("Give a brief but comprehensive overview of Kubernetes networking for beginners."));

    [Fact]
    public void TimeSensitiveLanguage_IsFlaggedOnce()
    {
        var findings = PromptLinter.Lint("Summarise the latest news and the current trends in AI regulation in 5 bullet points.");
        Assert.Single(findings, f => f.RuleId == "PF011");
    }

    [Theory]
    [InlineData("Write a cover letter for [JOB TITLE] at {{company}}.")]
    [InlineData("Draft the intro paragraph. TODO: add product name.")]
    public void Placeholders_AreFlagged(string prompt) => Assert.Contains("PF012", Rules(prompt));

    [Fact]
    public void WellSpecifiedPrompt_HasNoHighSeverityFindings()
    {
        const string prompt = """
            You are a senior technical writer. Write a 300-word product announcement for developers
            in Markdown with three sections: summary, key features as a bullet list, and how to get started.
            Do not use marketing superlatives.
            """;
        var findings = PromptLinter.Lint(prompt);
        Assert.DoesNotContain(findings, f => f.Severity == Severity.High);
        Assert.DoesNotContain(findings, f => f.RuleId is "PF004" or "PF005" or "PF008");
    }

    [Fact]
    public void Findings_IncludeExcerptPositions()
    {
        const string prompt = "Please write several paragraphs about the ocean for kids.";
        var finding = PromptLinter.Lint(prompt).First(f => f.RuleId == "PF002");
        Assert.Equal("several", prompt.Substring(finding.Start!.Value, finding.Length!.Value));
    }

    [Fact]
    public void EmptyPrompt_HasNoFindings() => Assert.Empty(PromptLinter.Lint("  "));

    [Fact]
    public void ClarityScore_DecreasesWithSeverity()
    {
        var clean = PromptLinter.ClarityScore([]);
        var high = PromptLinter.ClarityScore([new LintFinding { Severity = Severity.High }]);
        var low = PromptLinter.ClarityScore([new LintFinding { Severity = Severity.Low }]);
        Assert.Equal(100, clean);
        Assert.True(high < low);
    }
}

public class ConfidenceCalculatorTests
{
    private static PromptAnalysis With(int confidence, params (PromptDimension D, DimensionStatus S)[] overrides) => new()
    {
        Confidence = confidence,
        Dimensions = Analyses.AllClear()
            .Select(d => overrides.Any(o => o.D == d.Dimension) ? d with { Status = overrides.First(o => o.D == d.Dimension).S } : d)
            .ToList(),
    };

    [Fact]
    public void AllClear_ScoresFullRubric() =>
        Assert.Equal(100, ConfidenceCalculator.RubricScore(Analyses.AllClear()));

    [Fact]
    public void NotApplicable_IsExcludedFromTheRubric()
    {
        var dims = Analyses.AllClear()
            .Select(d => d.Dimension == PromptDimension.ModalityParameters ? d with { Status = DimensionStatus.NotApplicable } : d)
            .ToList();
        Assert.Equal(100, ConfidenceCalculator.RubricScore(dims));
    }

    [Fact]
    public void UnreportedDimensions_CountAsMissing() =>
        Assert.Equal(0, ConfidenceCalculator.RubricScore([]));

    [Fact]
    public void Effective_IsTheLowerOfModelAndRubric()
    {
        // Objective partial: 100 - 20*0.5 = 90.
        var report = ConfidenceCalculator.Evaluate(
            With(99, (PromptDimension.Objective, DimensionStatus.Partial)), new RefinementOptions());

        Assert.Equal(99, report.ModelConfidence);
        Assert.Equal(90, report.RubricScore);
        Assert.Equal(90, report.Effective);
        Assert.False(report.MeetsThreshold);
    }

    [Fact]
    public void OverconfidentModel_DoesNotPassWithMissingFormat()
    {
        var report = ConfidenceCalculator.Evaluate(
            With(100, (PromptDimension.OutputFormat, DimensionStatus.Missing)), new RefinementOptions());
        Assert.Equal(85, report.Effective);
        Assert.False(report.MeetsThreshold);
    }

    [Fact]
    public void OpenRequiredQuestion_CapsBelowThreshold()
    {
        var analysis = With(100) with { Questions = [new ClarifyingQuestion { Id = "q", Question = "?", Required = true }] };
        var report = ConfidenceCalculator.Evaluate(analysis, new RefinementOptions());
        Assert.Equal(94, report.Effective);
        Assert.False(report.MeetsThreshold);
    }

    [Fact]
    public void OptionalQuestion_DoesNotBlock_OutsideStrictMode()
    {
        var analysis = With(97) with { Questions = [new ClarifyingQuestion { Id = "q", Question = "?", Required = false }] };
        Assert.True(ConfidenceCalculator.Evaluate(analysis, new RefinementOptions()).MeetsThreshold);
        Assert.False(ConfidenceCalculator.Evaluate(analysis, new RefinementOptions { StrictMode = true }).MeetsThreshold);
    }

    [Theory]
    [InlineData(10, 70)]
    [InlineData(150, 100)]
    [InlineData(90, 90)]
    public void Threshold_IsClamped(int requested, int expected) =>
        Assert.Equal(expected, ConfidenceCalculator.Evaluate(With(100), new RefinementOptions { ConfidenceThreshold = requested }).Threshold);
}
