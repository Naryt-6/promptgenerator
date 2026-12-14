namespace PromptForge.Core.Domain;

/// <summary>User-selected options that control how strictly a prompt is refined.</summary>
public sealed record RefinementOptions
{
    /// <summary>The default threshold, from the original brief.</summary>
    public const int DefaultConfidenceThreshold = 95;
    /// <summary>The lowest threshold a user may choose.</summary>
    public const int MinConfidenceThreshold = 70;

    /// <summary>
    /// Strict mode: every question must be answered explicitly, nothing is inferred,
    /// and a rewrite is refused until no open questions remain.
    /// </summary>
    public bool StrictMode { get; init; }

    /// <summary>Confidence (0-100) required before a rewrite is allowed. Defaults to 95.</summary>
    public int ConfidenceThreshold { get; init; } = DefaultConfidenceThreshold;

    /// <summary>The system the user intends to run the prompt on, if known.</summary>
    public TargetModality TargetModality { get; init; } = TargetModality.Unknown;

    /// <summary>Pre-approves use of up-to-date external sources (web search) when the prompt needs them.</summary>
    public bool AllowExternalSources { get; init; }

    /// <summary>Also produce versions optimised for text-only, multimodal and media-generation models.</summary>
    public bool IncludeModelVariants { get; init; } = true;

    /// <summary>Free-text length/depth preference for the rewritten prompt. Default: concise but complete.</summary>
    public string? LengthPreference { get; init; }

    /// <summary>Returns a copy with the threshold clamped to 70-100 and a blank length preference removed.</summary>
    public RefinementOptions Normalised() => this with
    {
        ConfidenceThreshold = Math.Clamp(ConfidenceThreshold, MinConfidenceThreshold, 100),
        LengthPreference = string.IsNullOrWhiteSpace(LengthPreference) ? null : LengthPreference.Trim(),
    };
}

/// <summary>A deterministic finding from the local linter. Runs instantly, without an LLM call.</summary>
public sealed record LintFinding
{
    /// <summary>Stable rule id, PF001 to PF012.</summary>
    public string RuleId { get; init; } = "";
    /// <summary>How much the finding matters.</summary>
    public Severity Severity { get; init; }
    /// <summary>What is wrong and how to fix it.</summary>
    public string Message { get; init; } = "";
    /// <summary>The part of the prompt the finding refers to, if any.</summary>
    public string? Excerpt { get; init; }
    /// <summary>Offset of the excerpt in the prompt, if any.</summary>
    public int? Start { get; init; }
    /// <summary>Length of the excerpt in UTF-16 code units, if any.</summary>
    public int? Length { get; init; }
}

/// <summary>How completely one prompt dimension is specified.</summary>
public sealed record DimensionAssessment
{
    /// <summary>The dimension assessed.</summary>
    public PromptDimension Dimension { get; init; }
    /// <summary>Clear, partial, missing or not applicable.</summary>
    public DimensionStatus Status { get; init; }
    /// <summary>Short explanation, shown to the user and used in disclosures.</summary>
    public string Note { get; init; } = "";
}

/// <summary>A problem found in the prompt.</summary>
public sealed record PromptIssue
{
    /// <summary>What kind of problem it is.</summary>
    public IssueCategory Category { get; init; }
    /// <summary>How much it matters.</summary>
    public Severity Severity { get; init; }
    /// <summary>Plain-language description.</summary>
    public string Description { get; init; } = "";
    /// <summary>The quoted part of the prompt, if any.</summary>
    public string? Excerpt { get; init; }
}

/// <summary>A question whose answer would change the rewritten prompt.</summary>
public sealed record ClarifyingQuestion
{
    /// <summary>Round-scoped id assigned by the service, for example r1q2.</summary>
    public string Id { get; init; } = "";
    /// <summary>The question text.</summary>
    public string Question { get; init; } = "";

    /// <summary>Why the answer changes the rewritten prompt.</summary>
    public string Rationale { get; init; } = "";

    /// <summary>Up to five one-tap answers.</summary>
    public IReadOnlyList<string> SuggestedAnswers { get; init; } = [];
    /// <summary>Whether the rewrite is blocked until it is answered (always true in strict mode).</summary>
    public bool Required { get; init; }
    /// <summary>The prompt dimension the answer fills in, if any.</summary>
    public PromptDimension? Dimension { get; init; }
}

/// <summary>A default the analyser would use if the user proceeds without answering.</summary>
public sealed record ProposedAssumption
{
    /// <summary>What would be assumed.</summary>
    public string Statement { get; init; } = "";

    /// <summary>True when the assumption would materially change the result; such assumptions need user approval.</summary>
    public bool Material { get; init; }
}

/// <summary>The structured diagnosis returned by the analysis stage.</summary>
public sealed record PromptAnalysis
{
    /// <summary>Short title for history lists.</summary>
    public string Title { get; init; } = "";
    /// <summary>One-sentence restatement of what the user wants.</summary>
    public string IntentSummary { get; init; } = "";
    /// <summary>The kind of model the prompt appears to target.</summary>
    public TargetModality DetectedModality { get; init; }
    /// <summary>Coverage of each prompt dimension.</summary>
    public IReadOnlyList<DimensionAssessment> Dimensions { get; init; } = [];
    /// <summary>Problems found in the prompt.</summary>
    public IReadOnlyList<PromptIssue> Issues { get; init; } = [];
    /// <summary>Clarifying questions for this round, most important first.</summary>
    public IReadOnlyList<ClarifyingQuestion> Questions { get; init; } = [];

    /// <summary>The analyser's self-reported confidence (0-100). Not trusted on its own; see <see cref="ConfidenceReport"/>.</summary>
    public int Confidence { get; init; }

    /// <summary>True when the prompt depends on facts newer than the model's knowledge.</summary>
    public bool RequiresExternalInformation { get; init; }
    /// <summary>Why current external information is needed, when it is.</summary>
    public string? ExternalInformationReason { get; init; }
    /// <summary>Defaults the analyser would use if the user proceeds without answering.</summary>
    public IReadOnlyList<ProposedAssumption> ProposedAssumptions { get; init; } = [];

    /// <summary>Gaps that could not be resolved through the answers given (declined or unclear answers).</summary>
    public IReadOnlyList<string> Unresolvable { get; init; } = [];
}

/// <summary>How the effective confidence was computed. Shown to the user so the gate is transparent.</summary>
public sealed record ConfidenceReport
{
    /// <summary>The analyser's self-reported confidence.</summary>
    public int ModelConfidence { get; init; }
    /// <summary>Weighted coverage of the prompt dimensions.</summary>
    public int RubricScore { get; init; }
    /// <summary>The score the gate uses: min(model, rubric), capped below the threshold while required questions are open.</summary>
    public int Effective { get; init; }
    /// <summary>The score required before a rewrite.</summary>
    public int Threshold { get; init; }
    /// <summary>Questions still open in this round.</summary>
    public int OpenQuestions { get; init; }
    /// <summary>Required questions still open in this round.</summary>
    public int OpenRequiredQuestions { get; init; }
    /// <summary>Whether the effective score reaches the threshold.</summary>
    public bool MeetsThreshold { get; init; }
}

/// <summary>The user's answer to one clarifying question.</summary>
public sealed record ClarificationAnswer
{
    /// <summary>The question being answered.</summary>
    public string QuestionId { get; init; } = "";
    /// <summary>The answer text; null when declined.</summary>
    public string? Answer { get; init; }

    /// <summary>The user chose not to answer. Declined answers are recorded as unresolved, never guessed.</summary>
    public bool Declined { get; init; }

    /// <summary>True when there is a real answer: not declined and not blank.</summary>
    public bool IsExplicit => !Declined && !string.IsNullOrWhiteSpace(Answer);
}

/// <summary>One analyse-then-answer cycle.</summary>
public sealed record ClarificationRound
{
    /// <summary>1-based round number.</summary>
    public int Number { get; init; }
    /// <summary>The analysis that produced this round's questions.</summary>
    public PromptAnalysis Analysis { get; init; } = new();
    /// <summary>How confident the gate is after this analysis.</summary>
    public ConfidenceReport Confidence { get; init; } = new();
    /// <summary>One entry per question; skipped questions are recorded as declined.</summary>
    public IReadOnlyList<ClarificationAnswer> Answers { get; init; } = [];
    /// <summary>When the analysis ran.</summary>
    public DateTimeOffset AnalysedAt { get; init; }
    /// <summary>When the user submitted answers; null while the round is open.</summary>
    public DateTimeOffset? AnsweredAt { get; init; }
}

/// <summary>A version of the rewrite tuned for one kind of model.</summary>
public sealed record PromptVariant
{
    /// <summary>The kind of model it is for.</summary>
    public TargetModality Target { get; init; }
    /// <summary>Tab label.</summary>
    public string Label { get; init; } = "";
    /// <summary>The prompt text.</summary>
    public string Prompt { get; init; } = "";
    /// <summary>How to use it.</summary>
    public string Notes { get; init; } = "";
}

/// <summary>An optional improvement the user can make to the rewritten prompt.</summary>
public sealed record EnhancementSuggestion
{
    /// <summary>What kind of improvement it is.</summary>
    public SuggestionCategory Category { get; init; }
    /// <summary>The suggestion text.</summary>
    public string Suggestion { get; init; } = "";
}

/// <summary>An assumption the rewrite relies on, disclosed to the user.</summary>
public sealed record DisclosedAssumption
{
    /// <summary>What was assumed.</summary>
    public string Statement { get; init; } = "";
    /// <summary>Whether it materially affects the result.</summary>
    public bool Material { get; init; }
    /// <summary>Whether the user approved it.</summary>
    public bool ApprovedByUser { get; init; }
}

/// <summary>A web page consulted before rewriting.</summary>
public sealed record SourceReference
{
    /// <summary>Page title.</summary>
    public string Title { get; init; } = "";
    /// <summary>Page address.</summary>
    public string Url { get; init; } = "";
}

/// <summary>Up-to-date facts gathered with the user's permission before rewriting.</summary>
public sealed record ResearchBrief
{
    /// <summary>The facts found, summarised for the rewrite step.</summary>
    public string Summary { get; init; } = "";
    /// <summary>The pages the facts came from.</summary>
    public IReadOnlyList<SourceReference> Sources { get; init; } = [];
}

/// <summary>The final output: the rewritten prompt plus everything the user needs to judge it.</summary>
public sealed record PromptRewrite
{
    /// <summary>The main rewritten prompt.</summary>
    public string RewrittenPrompt { get; init; } = "";
    /// <summary>Versions tuned for other kinds of model.</summary>
    public IReadOnlyList<PromptVariant> Variants { get; init; } = [];

    /// <summary>A brief, high-level explanation of why the rewrite is more reliable. Not a chain of thought.</summary>
    public string Rationale { get; init; } = "";

    /// <summary>Assumptions the rewrite relies on.</summary>
    public IReadOnlyList<DisclosedAssumption> Assumptions { get; init; } = [];
    /// <summary>Optional further improvements.</summary>
    public IReadOnlyList<EnhancementSuggestion> Suggestions { get; init; } = [];
    /// <summary>Gaps that remain, such as declined questions. Merged by the service, not left to the model.</summary>
    public IReadOnlyList<string> UnresolvedItems { get; init; } = [];
    /// <summary>Web sources consulted with the user's permission.</summary>
    public IReadOnlyList<SourceReference> Sources { get; init; } = [];
    /// <summary>Which engine produced it, set by the service.</summary>
    public string Engine { get; init; } = "";
    /// <summary>When it was produced.</summary>
    public DateTimeOffset GeneratedAt { get; init; }
}
