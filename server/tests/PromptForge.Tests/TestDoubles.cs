using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;
using PromptForge.Core.Persistence;
using PromptForge.Core.Services;

namespace PromptForge.Tests;

/// <summary>A scripted engine: each analysis call returns the next queued analysis.</summary>
public sealed class ScriptedIntelligence : IPromptIntelligence
{
    private readonly Queue<PromptAnalysis> _analyses = new();

    public string EngineName => "scripted";
    public List<AnalysisContext> AnalysisCalls { get; } = [];
    public List<RewriteContext> RewriteCalls { get; } = [];
    public int ResearchCalls { get; private set; }

    public ScriptedIntelligence Then(PromptAnalysis analysis)
    {
        _analyses.Enqueue(analysis);
        return this;
    }

    public Task<PromptAnalysis> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken = default)
    {
        AnalysisCalls.Add(context);
        return Task.FromResult(_analyses.Count > 1 ? _analyses.Dequeue() : _analyses.Peek());
    }

    public Task<ResearchBrief> ResearchAsync(ResearchContext context, CancellationToken cancellationToken = default)
    {
        ResearchCalls++;
        return Task.FromResult(new ResearchBrief
        {
            Summary = "Facts.",
            Sources = [new SourceReference { Title = "Docs", Url = "https://example.com/docs" }],
        });
    }

    public Task<PromptRewrite> RewriteAsync(RewriteContext context, CancellationToken cancellationToken = default)
    {
        RewriteCalls.Add(context);
        return Task.FromResult(new PromptRewrite
        {
            RewrittenPrompt = "You are an expert. Do the task.",
            Variants = [new PromptVariant { Target = TargetModality.Text, Label = "Text", Prompt = "..." }],
            Rationale = "Clearer.",
            Assumptions = context.ApprovedAssumptions.Select(a => new DisclosedAssumption { Statement = a.Statement, Material = a.Material }).ToList(),
        });
    }
}

public static class Analyses
{
    public static IReadOnlyList<DimensionAssessment> AllClear() =>
        Enum.GetValues<PromptDimension>()
            .Select(d => new DimensionAssessment { Dimension = d, Status = DimensionStatus.Clear, Note = "" })
            .ToList();

    public static PromptAnalysis Confident() => new()
    {
        Title = "Confident",
        IntentSummary = "Clear intent.",
        DetectedModality = TargetModality.Text,
        Dimensions = AllClear(),
        Confidence = 98,
    };

    public static PromptAnalysis Unclear(int questions = 2, bool required = true, bool materialAssumption = false) => new()
    {
        Title = "Unclear",
        IntentSummary = "Unclear intent.",
        DetectedModality = TargetModality.Text,
        Dimensions = AllClear()
            .Select(d => d.Dimension == PromptDimension.OutputFormat ? d with { Status = DimensionStatus.Missing } : d)
            .ToList(),
        Confidence = 60,
        Questions = Enumerable.Range(1, questions).Select(i => new ClarifyingQuestion
        {
            Id = $"model-id-{i}",
            Question = $"Question {i}?",
            Rationale = "Because.",
            Required = required,
        }).ToList(),
        ProposedAssumptions = materialAssumption
            ? [new ProposedAssumption { Statement = "Output is a bullet list.", Material = true }]
            : [new ProposedAssumption { Statement = "Tone is neutral.", Material = false }],
    };
}

public sealed class ServiceFixture
{
    public ScriptedIntelligence Intelligence { get; } = new();
    public InMemorySessionRepository Repository { get; } = new();
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));

    public RefinementService Service => new(Intelligence, Repository, Clock, NullLogger<RefinementService>.Instance);
}
