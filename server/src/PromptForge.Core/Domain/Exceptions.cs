namespace PromptForge.Core.Domain;

/// <summary>Base type for errors the API maps to a client-facing problem response.</summary>
public abstract class PromptForgeException(string message, string code, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>Stable machine-readable code returned to clients, for example <c>clarification_required</c>.</summary>
    public string Code { get; } = code;

    /// <summary>Extra lines for the client, such as the ids of invalid answers.</summary>
    public IReadOnlyList<string> Details { get; init; } = [];
}

/// <summary>No session with this id exists for the caller (also used for other users' sessions, so ids cannot be probed).</summary>
/// <param name="id">The id that was requested.</param>
public sealed class SessionNotFoundException(string id)
    : PromptForgeException($"Session '{id}' was not found.", "session_not_found");

/// <summary>The request itself is invalid: empty or oversized prompt, unknown or duplicate answers.</summary>
public sealed class PromptValidationException : PromptForgeException
{
    /// <summary>Creates the exception with a message and optional detail lines.</summary>
    public PromptValidationException(string message, IReadOnlyList<string>? details = null)
        : base(message, "validation_failed")
    {
        Details = details ?? [];
    }
}

/// <summary>Thrown when a rewrite is requested before the clarification threshold is met.</summary>
public sealed class ClarificationRequiredException(string message, IReadOnlyList<string> unresolved)
    : PromptForgeException(message, "clarification_required")
{
    /// <summary>Everything still unclear, shown to the user.</summary>
    public IReadOnlyList<string> Unresolved { get; } = unresolved;
}

/// <summary>Thrown when strict mode receives answers that are missing, blank or declined.</summary>
public sealed class ClarificationIncompleteException(IReadOnlyList<string> missingQuestionIds)
    : PromptForgeException(
        "Strict mode requires an explicit answer to every question.",
        "clarification_incomplete")
{
    /// <summary>Ids of the questions without an explicit answer.</summary>
    public IReadOnlyList<string> MissingQuestionIds { get; } = missingQuestionIds;
}

/// <summary>Thrown when proceeding would rely on material assumptions the user has not approved.</summary>
public sealed class AssumptionApprovalRequiredException(IReadOnlyList<string> assumptions)
    : PromptForgeException(
        "Proceeding requires assumptions that would materially affect the result. Approve them or answer the open questions.",
        "assumption_approval_required")
{
    /// <summary>The assumptions that need approval.</summary>
    public IReadOnlyList<string> Assumptions { get; } = assumptions;
}

/// <summary>Thrown when an external-source decision is still pending.</summary>
public sealed class ExternalPermissionRequiredException(string reason)
    : PromptForgeException(
        "This prompt depends on up-to-date external information. Grant or deny permission to use external sources first.",
        "external_permission_required")
{
    /// <summary>Why current external information is needed.</summary>
    public string Reason { get; } = reason;
}

/// <summary>The language model declined to process the prompt.</summary>
public sealed class PromptRefusedException(string message)
    : PromptForgeException(message, "prompt_refused");

/// <summary>The language model provider failed or returned unusable output.</summary>
public sealed class IntelligenceUnavailableException(string message, Exception? inner = null)
    : PromptForgeException(message, "intelligence_unavailable", inner);
