namespace PromptForge.Core.Domain;

// Enum values are serialised as camelCase strings ("outputFormat", "awaitingClarification") in the
// API, in Firestore and in the model output JSON schemas, so renaming a member is a breaking change.

/// <summary>The kind of generative system the prompt is meant for.</summary>
public enum TargetModality
{
    /// <summary>Not chosen; the analyser detects it from the prompt.</summary>
    Unknown,

    /// <summary>A text-only chat or completion model.</summary>
    Text,

    /// <summary>A model used mainly to write or change code.</summary>
    Code,

    /// <summary>A model that accepts text together with images, audio or video.</summary>
    Multimodal,

    /// <summary>An image generator.</summary>
    Image,

    /// <summary>An audio, music or speech generator.</summary>
    Audio,

    /// <summary>A video generator.</summary>
    Video,
}

/// <summary>The dimensions every prompt is scored against before a rewrite is allowed.</summary>
public enum PromptDimension
{
    /// <summary>The concrete deliverable the model must produce.</summary>
    Objective,

    /// <summary>The role or expertise the model should adopt.</summary>
    Role,

    /// <summary>Who the output is for and where it will be used.</summary>
    Context,

    /// <summary>Source material, data or examples the model works from.</summary>
    Inputs,

    /// <summary>What the output must include or avoid: scope, tone, rules.</summary>
    Constraints,

    /// <summary>The structure and length of the output.</summary>
    OutputFormat,

    /// <summary>How the user will judge whether the output is good enough.</summary>
    SuccessCriteria,

    /// <summary>Style, composition, resolution or duration for media generators.</summary>
    ModalityParameters,
}

/// <summary>How well one <see cref="PromptDimension"/> is specified.</summary>
public enum DimensionStatus
{
    /// <summary>Fully specified; counts 100% towards the rubric.</summary>
    Clear,

    /// <summary>Partly specified; counts 50% towards the rubric.</summary>
    Partial,

    /// <summary>Not specified; counts 0%.</summary>
    Missing,

    /// <summary>Does not apply to this prompt; left out of the rubric entirely.</summary>
    NotApplicable,
}

/// <summary>The kind of problem an analysis issue describes.</summary>
public enum IssueCategory
{
    /// <summary>Wording that can reasonably be read more than one way.</summary>
    Ambiguity,

    /// <summary>A limit or requirement the model would have to guess.</summary>
    MissingConstraint,

    /// <summary>A term, acronym or reference the model may not know.</summary>
    UndefinedTerm,

    /// <summary>Two requirements that cannot both be met.</summary>
    ConflictingRequirements,

    /// <summary>Something likely to be misunderstood, such as a reference to unseen material.</summary>
    MisinterpretationRisk,

    /// <summary>A request too broad to answer well in one response.</summary>
    ScopeTooBroad,

    /// <summary>The prompt depends on current information the model may not have.</summary>
    ExternalDependency,
}

/// <summary>How much an issue or finding matters. Ordered so that a higher value is more severe.</summary>
public enum Severity
{
    /// <summary>Minor; worth fixing.</summary>
    Low,

    /// <summary>Likely to change the result.</summary>
    Medium,

    /// <summary>Will probably make the model guess or go off target.</summary>
    High,
}

/// <summary>Where a session is in the workflow.</summary>
public enum SessionStatus
{
    /// <summary>Open questions remain, or confidence is below the threshold.</summary>
    AwaitingClarification,

    /// <summary>The clarification threshold is met; a rewrite may be generated.</summary>
    ReadyToRewrite,

    /// <summary>A rewrite has been generated.</summary>
    Completed,
}

/// <summary>The user's decision about using external sources (web search) for this prompt.</summary>
public enum ExternalSourcePermission
{
    /// <summary>The prompt does not need current external information.</summary>
    NotRequired,

    /// <summary>It does, and the user has not decided yet. Rewriting is blocked until they do.</summary>
    Pending,

    /// <summary>The user allowed web research.</summary>
    Granted,

    /// <summary>The user declined; time-sensitive facts are flagged as unverified.</summary>
    Denied,
}

/// <summary>The kind of optional improvement an enhancement suggestion offers.</summary>
public enum SuggestionCategory
{
    /// <summary>Add or sharpen limits and rules.</summary>
    TightenConstraints,

    /// <summary>Replace general wording with specifics or examples.</summary>
    IncreaseSpecificity,

    /// <summary>Ask the model to check its own output.</summary>
    OutputValidation,

    /// <summary>Adapt the prompt to a particular model or tool.</summary>
    ModelAdaptation,

    /// <summary>Anything else.</summary>
    Other,
}
