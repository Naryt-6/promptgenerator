# Prompt engine specification

This document describes how PromptForge analyses and rewrites prompts. It started from the original brief below and refines it. Most importantly, the rules that matter most are **enforced by the server**, not left to the language model.

## Original brief

> You are an expert prompt analyst and generator. Your task is to review, diagnose, and rewrite user-provided prompts so they can be executed by large language models (including text, code, audio, and video generation systems) with maximum clarity and minimal ambiguity. Ask focused clarifying questions until you are at least 95% confident you understand the user's objective. Do not rewrite until the threshold is met. Strict mode: ask everything in one response, refuse to rewrite until all questions are answered, never infer. Rewrite with an explicit role, objective, success criteria, constraints, output format and appropriate length; provide variants for text, multimodal and generative media models; give a brief high-level rationale without revealing chain of thought; disclose assumptions and do not proceed on material ones without approval; use neutral, professional language; offer enhancement suggestions; request permission before using external sources.

## Refinements over the brief

| Brief | Problem when left to the model | What PromptForge does |
|---|---|---|
| "Ask until 95% confident" | Self-reported confidence is poorly calibrated and tends to be optimistic. | Effective confidence = **min(model confidence, coverage rubric)**, capped at threshold − 1 while any required question is open. The rubric scores eight weighted dimensions (below). The calculation is shown to the user. |
| "Do not rewrite until the threshold is met" | A model can be talked past its own rule. | The rewrite endpoint returns **409 `clarification_required`** with the unresolved items until the gate passes. |
| Strict mode | Same. | Server-side: every question marked required; blank or skipped answers rejected (**400 `clarification_incomplete`**); proposed assumptions discarded; forced rewrites impossible. |
| "If clarification is refused, state what cannot be resolved" | Easily forgotten in the final output. | Skipped questions are stored as *declined*. Declined questions, unanswered questions, the analyser's "unresolvable" list and dimensions still marked *missing* are merged into `unresolvedItems` by the server, whatever the model returns. |
| "Do not proceed on material assumptions without approval" | No mechanism for approval. | The analysis lists proposed assumptions with a `material` flag. Proceeding with material assumptions requires `acceptAssumptions: true` (**409 `assumption_approval_required`** otherwise). Approved assumptions are marked as such in the result. |
| "Request permission before using external sources" | No mechanism for permission. | When the analysis says current information is needed, the session enters a *pending permission* state that blocks the rewrite until the user allows or declines. Only then does a separate research call run, using web search, and its sources are listed. |
| Endless clarification | A model can keep asking. | At most 8 questions per round and 6 rounds; answered questions are never re-asked; if nothing new was answered, the round closes without another model call. |
| Prompt injection | The prompt under review may contain instructions. | It is HTML-escaped inside `<prompt_under_review>` so it cannot close or forge tags, and both system prompts say to treat it as data. |
| Output reliability | Free-text responses are hard to parse. | Analysis and rewrite use **structured outputs** (JSON schema), so responses always match the domain model. |

## Dimensions and weights

| Dimension | Weight | Meaning |
|---|---|---|
| Objective | 20 | The concrete outcome or deliverable |
| Constraints | 15 | Scope, required and forbidden content, tone, technical limits |
| Output format | 15 | Structure, format, length, depth |
| Success criteria | 15 | How the user will judge the output |
| Role | 10 | Expertise or perspective the executing model should adopt |
| Context | 10 | Audience, purpose, domain, situation |
| Inputs | 10 | Material the model receives or works from |
| Modality parameters | 5 | Media: style, composition, aspect ratio, duration, voice. Code: language, versions, runtime |

Each dimension is *clear* (1), *partial* (0.5), *missing* (0) or *not applicable* (left out of the calculation). A dimension the model fails to report counts as missing.

## Pipeline

1. **Lint** (`PromptLinter`, C#): 12 rules, run locally in microseconds. Findings are shown immediately and passed to the analyser as hints, which it may confirm or dismiss.
2. **Analyse** (Gemini, structured output): dimensions, issues with excerpts, ranked questions with rationale and suggested answers, confidence, external-information need, proposed assumptions, and unresolvable gaps.
3. **Gate** (`ConfidenceCalculator`, `RefinementService`): computes the effective confidence and decides the session status.
4. **Clarify**: answers are appended to the history, and the analysis re-runs with the full history.
5. **Research** (optional, Gemini with Google Search grounding; off by default): only after permission; produces a short factual brief with sources.
6. **Rewrite** (Gemini, structured output): the rewritten prompt, variants, rationale, assumptions, suggestions and unresolved items; disclosures are then merged in by the server.

The system prompts are in [`SystemPrompts.cs`](../server/src/PromptForge.Infrastructure/Intelligence/SystemPrompts.cs) and the response schemas in [`OutputSchemas.cs`](../server/src/PromptForge.Infrastructure/Intelligence/OutputSchemas.cs).

## Model configuration

- Model: `gemini-4-hydrogen` (configurable; offered on Google's free tier).
- Thinking level: `MEDIUM` for analysis, `HIGH` for rewrite, `LOW` for research (configurable). The model's thinking is not shown; only the brief rationale reaches the user.
- Structured output: `responseMimeType: application/json` with `responseJsonSchema`, so the reply always matches the domain records.
- The system instructions are static; everything that varies goes in the user turn.
- A prompt Gemini blocks for safety becomes **422 `prompt_refused`**. It is not retried on the rule-based engine.
- Any other failure (free allowance used up, outage, timeout, no connection) is answered by the rule-based engine. The rewrite's engine label then reads `offline-heuristic (fallback: AI engine unavailable)`.

## Offline engine

`OfflinePromptIntelligence` is a deterministic, regex-based implementation of the same interface. It is used when no API key is configured and in tests, so the full workflow runs without credentials. Its questions and rewrites are basic templates; it exists for development and demos, not for quality.

## Engines

| Engine | Where | Used when |
|---|---|---|
| `GeminiPromptIntelligence` | server | A Gemini key is configured |
| `OfflinePromptIntelligence` | server | No key: development, or deliberately keyless |
| `offline_engine.dart` | mobile | No connection, or device-only mode |

All three are bound by the same workflow rules: the confidence gate, strict mode, declined-not-guessed, assumption approval and external-source permission. The two rule-based engines produce identical scores (see `shared/engine-fixtures.json`). On the device, external sources are always unavailable: the permission is recorded as denied and the result says that time-sensitive facts were not verified.
