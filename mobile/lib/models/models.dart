// Data classes mirroring the PromptForge REST API (camelCase JSON, camelCase enum strings).

List<T> _list<T>(Object? raw, T Function(Map<String, dynamic>) parse) =>
    (raw as List<dynamic>? ?? const [])
        .map((e) => parse(e as Map<String, dynamic>))
        .toList(growable: false);

List<String> _strings(Object? raw) => (raw as List<dynamic>? ?? const [])
    .map((e) => e as String)
    .toList(growable: false);

DateTime _date(Object? raw) =>
    DateTime.tryParse(raw as String? ?? '')?.toLocal() ?? DateTime.now();

/// Where a session is in the workflow.
enum SessionStatus {
  /// Questions are open or confidence is below the threshold.
  awaitingClarification('Needs clarification'),

  /// Confident enough to rewrite.
  readyToRewrite('Ready to rewrite'),

  /// The rewrite has been produced.
  completed('Rewritten');

  const SessionStatus(this.label);

  /// Text shown in status chips.
  final String label;

  /// Parses the API's camelCase value; unknown values fall back to [awaitingClarification].
  static SessionStatus parse(Object? raw) => values.firstWhere(
    (v) => v.name == raw,
    orElse: () => awaitingClarification,
  );
}

/// The kind of model the user intends to run the prompt on.
enum TargetModality {
  /// Let the analyser decide.
  unknown('Detect automatically'),

  /// A text-only chat model.
  text('Text LLM'),

  /// A coding model.
  code('Code model'),

  /// A model that accepts text plus images, audio or video.
  multimodal('Multimodal LLM'),

  /// An image generator.
  image('Image generator'),

  /// An audio or music generator.
  audio('Audio generator'),

  /// A video generator.
  video('Video generator');

  const TargetModality(this.label);

  /// Text shown in pickers and tags.
  final String label;

  /// Parses the API's camelCase value; unknown values fall back to [unknown].
  static TargetModality parse(Object? raw) =>
      values.firstWhere((v) => v.name == raw, orElse: () => unknown);
}

/// How much an issue matters.
enum Severity {
  /// Minor; worth fixing.
  low,

  /// Likely to change the result.
  medium,

  /// Will probably make the model guess.
  high;

  /// Parses the API's camelCase value; unknown values fall back to [low].
  static Severity parse(Object? raw) =>
      values.firstWhere((v) => v.name == raw, orElse: () => low);
}

/// How well one prompt dimension is specified.
enum DimensionStatus {
  /// Fully specified.
  clear,

  /// Partly specified.
  partial,

  /// Not specified at all.
  missing,

  /// Does not apply to this prompt.
  notApplicable;

  /// Parses the API's camelCase value; unknown values fall back to [missing].
  static DimensionStatus parse(Object? raw) =>
      values.firstWhere((v) => v.name == raw, orElse: () => missing);
}

/// Turns camelCase identifiers into sentence case: "outputFormat" -> "Output format".
String humanize(String camel) {
  final spaced = camel.replaceAllMapped(
    RegExp('([A-Z])'),
    (m) => ' ${m[1]!.toLowerCase()}',
  );
  return spaced.isEmpty
      ? spaced
      : spaced[0].toUpperCase() + spaced.substring(1);
}

/// Options chosen on the compose screen that control how strictly a prompt is refined.
class RefinementOptions {
  /// Creates options; defaults match the server's.
  const RefinementOptions({
    this.strictMode = false,
    this.confidenceThreshold = 95,
    this.targetModality = TargetModality.unknown,
    this.allowExternalSources = false,
    this.includeModelVariants = true,
    this.lengthPreference,
  });

  /// Every question must be answered explicitly and nothing may be inferred.
  final bool strictMode;

  /// Effective confidence (70-100) required before a rewrite is allowed.
  final int confidenceThreshold;

  /// The model the prompt is for.
  final TargetModality targetModality;

  /// Pre-approves web research when the prompt needs current facts.
  final bool allowExternalSources;

  /// Also produce versions tuned for other kinds of model.
  final bool includeModelVariants;

  /// Free-text length preference for the rewritten prompt.
  final String? lengthPreference;

  /// Parses the API's JSON.
  factory RefinementOptions.fromJson(Map<String, dynamic> j) =>
      RefinementOptions(
        strictMode: j['strictMode'] as bool? ?? false,
        confidenceThreshold: j['confidenceThreshold'] as int? ?? 95,
        targetModality: TargetModality.parse(j['targetModality']),
        allowExternalSources: j['allowExternalSources'] as bool? ?? false,
        includeModelVariants: j['includeModelVariants'] as bool? ?? true,
        lengthPreference: j['lengthPreference'] as String?,
      );

  /// Serialises to the API's JSON.
  Map<String, dynamic> toJson() => {
    'strictMode': strictMode,
    'confidenceThreshold': confidenceThreshold,
    'targetModality': targetModality.name,
    'allowExternalSources': allowExternalSources,
    'includeModelVariants': includeModelVariants,
    if (lengthPreference != null && lengthPreference!.trim().isNotEmpty)
      'lengthPreference': lengthPreference!.trim(),
  };
}

/// One finding from the rule-based linter.
class LintFinding {
  /// Creates a finding.
  const LintFinding({
    required this.ruleId,
    required this.severity,
    required this.message,
    this.excerpt,
  });

  /// Stable rule id, for example PF002.
  final String ruleId;

  /// How much the finding matters.
  final Severity severity;

  /// What is wrong and how to fix it.
  final String message;

  /// The part of the prompt the finding refers to, if any.
  final String? excerpt;

  /// Parses the API's JSON.
  factory LintFinding.fromJson(Map<String, dynamic> j) => LintFinding(
    ruleId: j['ruleId'] as String? ?? '',
    severity: Severity.parse(j['severity']),
    message: j['message'] as String? ?? '',
    excerpt: j['excerpt'] as String?,
  );
}

/// Result of linting a prompt.
class LintResult {
  /// Creates a result.
  const LintResult({
    required this.findings,
    required this.clarityScore,
    required this.wordCount,
  });

  /// Findings, most severe first.
  final List<LintFinding> findings;

  /// 0-100 surface-quality indicator; never gates a rewrite.
  final int clarityScore;

  /// Number of words in the prompt.
  final int wordCount;

  /// Parses the API's JSON.
  factory LintResult.fromJson(Map<String, dynamic> j) => LintResult(
    findings: _list(j['findings'], LintFinding.fromJson),
    clarityScore: j['clarityScore'] as int? ?? 0,
    wordCount: j['wordCount'] as int? ?? 0,
  );
}

/// How completely one dimension (objective, role, format...) is specified.
class DimensionAssessment {
  /// Creates an assessment.
  const DimensionAssessment({
    required this.dimension,
    required this.status,
    required this.note,
  });

  /// The dimension's camelCase id, for example outputFormat.
  final String dimension;

  /// How well it is specified.
  final DimensionStatus status;

  /// Short explanation from the analyser.
  final String note;

  /// Parses the API's JSON.
  factory DimensionAssessment.fromJson(Map<String, dynamic> j) =>
      DimensionAssessment(
        dimension: j['dimension'] as String? ?? '',
        status: DimensionStatus.parse(j['status']),
        note: j['note'] as String? ?? '',
      );
}

/// A problem the analyser found in the prompt.
class PromptIssue {
  /// Creates an issue.
  const PromptIssue({
    required this.category,
    required this.severity,
    required this.description,
    this.excerpt,
  });

  /// Issue category id, for example ambiguity.
  final String category;

  /// How much the issue matters.
  final Severity severity;

  /// Plain-language description.
  final String description;

  /// The quoted part of the prompt, if any.
  final String? excerpt;

  /// Parses the API's JSON.
  factory PromptIssue.fromJson(Map<String, dynamic> j) => PromptIssue(
    category: j['category'] as String? ?? '',
    severity: Severity.parse(j['severity']),
    description: j['description'] as String? ?? '',
    excerpt: j['excerpt'] as String?,
  );
}

/// A question whose answer would change the rewritten prompt.
class ClarifyingQuestion {
  /// Creates a question.
  const ClarifyingQuestion({
    required this.id,
    required this.question,
    required this.rationale,
    required this.suggestedAnswers,
    required this.required,
  });

  /// Round-scoped id, for example r1q2.
  final String id;

  /// The question text.
  final String question;

  /// Why the answer matters.
  final String rationale;

  /// One-tap answers offered in the UI.
  final List<String> suggestedAnswers;

  /// Whether the rewrite is blocked until it is answered.
  final bool required;

  /// Parses the API's JSON.
  factory ClarifyingQuestion.fromJson(Map<String, dynamic> j) =>
      ClarifyingQuestion(
        id: j['id'] as String? ?? '',
        question: j['question'] as String? ?? '',
        rationale: j['rationale'] as String? ?? '',
        suggestedAnswers: _strings(j['suggestedAnswers']),
        required: j['required'] as bool? ?? false,
      );
}

/// The analyser's structured diagnosis of a prompt.
class PromptAnalysis {
  /// Creates an analysis.
  const PromptAnalysis({
    required this.title,
    required this.intentSummary,
    required this.detectedModality,
    required this.dimensions,
    required this.issues,
    required this.questions,
    required this.externalInformationReason,
  });

  /// Short title for history lists.
  final String title;

  /// One-sentence restatement of what the user wants.
  final String intentSummary;

  /// The kind of model the prompt appears to target.
  final TargetModality detectedModality;

  /// Coverage of each prompt dimension.
  final List<DimensionAssessment> dimensions;

  /// Problems found.
  final List<PromptIssue> issues;

  /// Clarifying questions for this round.
  final List<ClarifyingQuestion> questions;

  /// Why current external information is needed, when it is.
  final String? externalInformationReason;

  /// Parses the API's JSON.
  factory PromptAnalysis.fromJson(Map<String, dynamic> j) => PromptAnalysis(
    title: j['title'] as String? ?? '',
    intentSummary: j['intentSummary'] as String? ?? '',
    detectedModality: TargetModality.parse(j['detectedModality']),
    dimensions: _list(j['dimensions'], DimensionAssessment.fromJson),
    issues: _list(j['issues'], PromptIssue.fromJson),
    questions: _list(j['questions'], ClarifyingQuestion.fromJson),
    externalInformationReason: j['externalInformationReason'] as String?,
  );
}

/// How the effective confidence was computed. Shown so the gate is transparent.
class ConfidenceReport {
  /// Creates a report.
  const ConfidenceReport({
    required this.modelConfidence,
    required this.rubricScore,
    required this.effective,
    required this.threshold,
    required this.meetsThreshold,
  });

  /// The analyser's self-reported confidence.
  final int modelConfidence;

  /// Weighted coverage of the prompt dimensions.
  final int rubricScore;

  /// The score the gate uses: the lower of the two, capped while questions are open.
  final int effective;

  /// The score required to rewrite.
  final int threshold;

  /// Whether the effective score reaches the threshold.
  final bool meetsThreshold;

  /// Parses the API's JSON.
  factory ConfidenceReport.fromJson(Map<String, dynamic> j) => ConfidenceReport(
    modelConfidence: j['modelConfidence'] as int? ?? 0,
    rubricScore: j['rubricScore'] as int? ?? 0,
    effective: j['effective'] as int? ?? 0,
    threshold: j['threshold'] as int? ?? 95,
    meetsThreshold: j['meetsThreshold'] as bool? ?? false,
  );
}

/// The user's answer to one clarifying question.
class ClarificationAnswer {
  /// Creates an answer.
  const ClarificationAnswer({
    required this.questionId,
    this.answer,
    this.declined = false,
  });

  /// The question being answered.
  final String questionId;

  /// The answer text; null when declined.
  final String? answer;

  /// The user chose not to answer; recorded as unresolved, never guessed.
  final bool declined;

  /// True when there is a real answer (not declined, not blank).
  bool get isExplicit => !declined && (answer?.trim().isNotEmpty ?? false);

  /// Parses the API's JSON.
  factory ClarificationAnswer.fromJson(Map<String, dynamic> j) =>
      ClarificationAnswer(
        questionId: j['questionId'] as String? ?? '',
        answer: j['answer'] as String?,
        declined: j['declined'] as bool? ?? false,
      );

  /// Serialises to the API's JSON.
  Map<String, dynamic> toJson() => {
    'questionId': questionId,
    'answer': answer,
    'declined': declined,
  };
}

/// One analyse-then-answer cycle.
class ClarificationRound {
  /// Creates a round.
  const ClarificationRound({
    required this.number,
    required this.analysis,
    required this.confidence,
    required this.answers,
    required this.answered,
  });

  /// 1-based round number.
  final int number;

  /// The analysis that produced this round's questions.
  final PromptAnalysis analysis;

  /// Confidence after the analysis.
  final ConfidenceReport confidence;

  /// Answers given in this round.
  final List<ClarificationAnswer> answers;

  /// Whether the round's questions have been answered.
  final bool answered;

  /// Parses the API's JSON.
  factory ClarificationRound.fromJson(Map<String, dynamic> j) =>
      ClarificationRound(
        number: j['number'] as int? ?? 1,
        analysis: PromptAnalysis.fromJson(
          j['analysis'] as Map<String, dynamic>? ?? const {},
        ),
        confidence: ConfidenceReport.fromJson(
          j['confidence'] as Map<String, dynamic>? ?? const {},
        ),
        answers: _list(j['answers'], ClarificationAnswer.fromJson),
        answered: j['answeredAt'] != null,
      );
}

/// A version of the rewrite tuned for one kind of model.
class PromptVariant {
  /// Creates a variant.
  const PromptVariant({
    required this.target,
    required this.label,
    required this.prompt,
    required this.notes,
  });

  /// The kind of model it is for.
  final TargetModality target;

  /// Tab label.
  final String label;

  /// The prompt text.
  final String prompt;

  /// How to use it.
  final String notes;

  /// Parses the API's JSON.
  factory PromptVariant.fromJson(Map<String, dynamic> j) => PromptVariant(
    target: TargetModality.parse(j['target']),
    label: j['label'] as String? ?? '',
    prompt: j['prompt'] as String? ?? '',
    notes: j['notes'] as String? ?? '',
  );
}

/// An assumption the rewrite relies on, disclosed to the user.
class DisclosedAssumption {
  /// Creates an assumption.
  const DisclosedAssumption({
    required this.statement,
    required this.material,
    required this.approvedByUser,
  });

  /// What was assumed.
  final String statement;

  /// Whether it materially affects the result.
  final bool material;

  /// Whether the user approved it.
  final bool approvedByUser;

  /// Parses the API's JSON.
  factory DisclosedAssumption.fromJson(Map<String, dynamic> j) =>
      DisclosedAssumption(
        statement: j['statement'] as String? ?? '',
        material: j['material'] as bool? ?? false,
        approvedByUser: j['approvedByUser'] as bool? ?? false,
      );
}

/// An optional improvement the user can make to the rewritten prompt.
class Suggestion {
  /// Creates a suggestion.
  const Suggestion({required this.category, required this.text});

  /// Suggestion category id.
  final String category;

  /// The suggestion text.
  final String text;

  /// Parses the API's JSON.
  factory Suggestion.fromJson(Map<String, dynamic> j) => Suggestion(
    category: j['category'] as String? ?? 'other',
    text: j['suggestion'] as String? ?? '',
  );
}

/// A web source consulted, with the user's permission, before rewriting.
class SourceReference {
  /// Creates a reference.
  const SourceReference({required this.title, required this.url});

  /// Page title.
  final String title;

  /// Page address.
  final String url;

  /// Parses the API's JSON.
  factory SourceReference.fromJson(Map<String, dynamic> j) => SourceReference(
    title: j['title'] as String? ?? '',
    url: j['url'] as String? ?? '',
  );
}

/// The final output: the rewritten prompt and everything needed to judge it.
class PromptRewrite {
  /// Creates a rewrite.
  const PromptRewrite({
    required this.rewrittenPrompt,
    required this.variants,
    required this.rationale,
    required this.assumptions,
    required this.suggestions,
    required this.unresolvedItems,
    required this.sources,
    required this.engine,
  });

  /// The main rewritten prompt.
  final String rewrittenPrompt;

  /// Versions for other kinds of model.
  final List<PromptVariant> variants;

  /// Brief reasons the rewrite is more reliable (not a chain of thought).
  final String rationale;

  /// Assumptions it relies on.
  final List<DisclosedAssumption> assumptions;

  /// Optional further improvements.
  final List<Suggestion> suggestions;

  /// Gaps that remain, such as declined questions.
  final List<String> unresolvedItems;

  /// Sources consulted.
  final List<SourceReference> sources;

  /// Which engine produced it.
  final String engine;

  /// Parses the API's JSON.
  factory PromptRewrite.fromJson(Map<String, dynamic> j) => PromptRewrite(
    rewrittenPrompt: j['rewrittenPrompt'] as String? ?? '',
    variants: _list(j['variants'], PromptVariant.fromJson),
    rationale: j['rationale'] as String? ?? '',
    assumptions: _list(j['assumptions'], DisclosedAssumption.fromJson),
    suggestions: _list(j['suggestions'], Suggestion.fromJson),
    unresolvedItems: _strings(j['unresolvedItems']),
    sources: _list(j['sources'], SourceReference.fromJson),
    engine: j['engine'] as String? ?? '',
  );
}

/// What the user may do next, computed by the server (or the on-device engine) so every client applies the same rules.
class SessionActions {
  /// Creates the action set.
  const SessionActions({
    required this.canAnswer,
    required this.canRewrite,
    required this.canProceedWithGaps,
    required this.needsExternalSourceDecision,
    required this.requiresAssumptionApproval,
    required this.materialAssumptions,
    this.blocker,
  });

  /// Questions are open and can be answered.
  final bool canAnswer;

  /// The rewrite is allowed.
  final bool canRewrite;

  /// The user may proceed below the threshold with the gaps disclosed (never in strict mode).
  final bool canProceedWithGaps;

  /// The user must decide whether web research may be used.
  final bool needsExternalSourceDecision;

  /// Proceeding needs approval of material assumptions.
  final bool requiresAssumptionApproval;

  /// The assumptions that need approval.
  final List<String> materialAssumptions;

  /// Plain-language statement of what blocks the rewrite, if anything.
  final String? blocker;

  /// Parses the API's JSON.
  factory SessionActions.fromJson(Map<String, dynamic> j) => SessionActions(
    canAnswer: j['canAnswer'] as bool? ?? false,
    canRewrite: j['canRewrite'] as bool? ?? false,
    canProceedWithGaps: j['canProceedWithGaps'] as bool? ?? false,
    needsExternalSourceDecision:
        j['needsExternalSourceDecision'] as bool? ?? false,
    requiresAssumptionApproval:
        j['requiresAssumptionApproval'] as bool? ?? false,
    materialAssumptions: _strings(j['materialAssumptions']),
    blocker: j['blocker'] as String?,
  );
}

/// One prompt's journey from the original text through clarification to a rewrite.
class RefinementSession {
  /// Creates a session.
  const RefinementSession({
    required this.id,
    required this.title,
    required this.status,
    required this.originalPrompt,
    required this.options,
    required this.lint,
    required this.clarityScore,
    required this.currentRound,
    required this.openQuestions,
    required this.rounds,
    required this.rewrite,
    required this.actions,
    required this.updatedAt,
    this.raw = const {},
  });

  /// Session id; on-device sessions start with "local-".
  final String id;

  /// Short title for lists.
  final String title;

  /// Workflow status.
  final SessionStatus status;

  /// The prompt as the user wrote it.
  final String originalPrompt;

  /// Options chosen when the session started.
  final RefinementOptions options;

  /// Linter findings for the original prompt.
  final List<LintFinding> lint;

  /// 0-100 surface-quality indicator.
  final int clarityScore;

  /// The latest round, if any.
  final ClarificationRound? currentRound;

  /// Questions waiting for an answer.
  final List<ClarifyingQuestion> openQuestions;

  /// Every round so far.
  final List<ClarificationRound> rounds;

  /// The result, once produced.
  final PromptRewrite? rewrite;

  /// What the user may do next.
  final SessionActions actions;

  /// When the session last changed.
  final DateTime updatedAt;

  /// The JSON this session was parsed from, kept so it can be cached for offline viewing.
  final Map<String, dynamic> raw;

  /// Parses the API's JSON.
  factory RefinementSession.fromJson(Map<String, dynamic> j) =>
      RefinementSession(
        id: j['id'] as String,
        title: j['title'] as String? ?? '',
        status: SessionStatus.parse(j['status']),
        originalPrompt: j['originalPrompt'] as String? ?? '',
        options: RefinementOptions.fromJson(
          j['options'] as Map<String, dynamic>? ?? const {},
        ),
        lint: _list(j['lint'], LintFinding.fromJson),
        clarityScore: j['clarityScore'] as int? ?? 0,
        currentRound: j['currentRound'] == null
            ? null
            : ClarificationRound.fromJson(
                j['currentRound'] as Map<String, dynamic>,
              ),
        openQuestions: _list(j['openQuestions'], ClarifyingQuestion.fromJson),
        rounds: _list(j['rounds'], ClarificationRound.fromJson),
        rewrite: j['rewrite'] == null
            ? null
            : PromptRewrite.fromJson(j['rewrite'] as Map<String, dynamic>),
        actions: SessionActions.fromJson(
          j['actions'] as Map<String, dynamic>? ?? const {},
        ),
        updatedAt: _date(j['updatedAt']),
        raw: j,
      );
}

/// A row in the history list.
class SessionSummary {
  /// Creates a summary.
  const SessionSummary({
    required this.id,
    required this.title,
    required this.status,
    required this.strictMode,
    required this.confidence,
    required this.updatedAt,
  });

  /// Session id.
  final String id;

  /// Short title.
  final String title;

  /// Workflow status.
  final SessionStatus status;

  /// Whether strict mode is on.
  final bool strictMode;

  /// Latest effective confidence, if analysed.
  final int? confidence;

  /// When the session last changed.
  final DateTime updatedAt;

  /// Parses the API's JSON.
  factory SessionSummary.fromJson(Map<String, dynamic> j) => SessionSummary(
    id: j['id'] as String,
    title: j['title'] as String? ?? '',
    status: SessionStatus.parse(j['status']),
    strictMode: j['strictMode'] as bool? ?? false,
    confidence: j['confidence'] as int?,
    updatedAt: _date(j['updatedAt']),
  );

  /// Serialises the summary (used by the offline history cache).
  Map<String, dynamic> toJson() => {
    'id': id,
    'title': title,
    'status': status.name,
    'strictMode': strictMode,
    'confidence': confidence,
    'updatedAt': updatedAt.toUtc().toIso8601String(),
  };
}
