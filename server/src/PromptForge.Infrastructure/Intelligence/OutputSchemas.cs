using System.Text.Json;

namespace PromptForge.Infrastructure.Intelligence;

/// <summary>
/// JSON schemas for structured output. The model API constrains the response to these
/// schemas, so the result always parses into the domain records.
/// </summary>
internal static class OutputSchemas
{
    private const string Modality = """["text","code","multimodal","image","audio","video","unknown"]""";

    public static readonly Dictionary<string, JsonElement> Analysis = Parse($$"""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["title","intent_summary","detected_modality","dimensions","issues","questions","confidence",
                       "requires_external_information","external_information_reason","proposed_assumptions","unresolvable"],
          "properties": {
            "title": { "type": "string" },
            "intent_summary": { "type": "string" },
            "detected_modality": { "type": "string", "enum": {{Modality}} },
            "dimensions": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["dimension","status","note"],
                "properties": {
                  "dimension": { "type": "string", "enum": ["objective","role","context","inputs","constraints","output_format","success_criteria","modality_parameters"] },
                  "status": { "type": "string", "enum": ["clear","partial","missing","not_applicable"] },
                  "note": { "type": "string" }
                }
              }
            },
            "issues": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["category","severity","description","excerpt"],
                "properties": {
                  "category": { "type": "string", "enum": ["ambiguity","missing_constraint","undefined_term","conflicting_requirements","misinterpretation_risk","scope_too_broad","external_dependency"] },
                  "severity": { "type": "string", "enum": ["low","medium","high"] },
                  "description": { "type": "string" },
                  "excerpt": { "type": "string" }
                }
              }
            },
            "questions": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["question","rationale","suggested_answers","required","dimension"],
                "properties": {
                  "question": { "type": "string" },
                  "rationale": { "type": "string" },
                  "suggested_answers": { "type": "array", "items": { "type": "string" } },
                  "required": { "type": "boolean" },
                  "dimension": { "type": "string", "enum": ["objective","role","context","inputs","constraints","output_format","success_criteria","modality_parameters"] }
                }
              }
            },
            "confidence": { "type": "integer" },
            "requires_external_information": { "type": "boolean" },
            "external_information_reason": { "type": "string" },
            "proposed_assumptions": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["statement","material"],
                "properties": {
                  "statement": { "type": "string" },
                  "material": { "type": "boolean" }
                }
              }
            },
            "unresolvable": { "type": "array", "items": { "type": "string" } }
          }
        }
        """);

    public static readonly Dictionary<string, JsonElement> Rewrite = Parse($$"""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["rewritten_prompt","variants","rationale","assumptions","suggestions","unresolved_items"],
          "properties": {
            "rewritten_prompt": { "type": "string" },
            "variants": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["target","label","prompt","notes"],
                "properties": {
                  "target": { "type": "string", "enum": {{Modality}} },
                  "label": { "type": "string" },
                  "prompt": { "type": "string" },
                  "notes": { "type": "string" }
                }
              }
            },
            "rationale": { "type": "string" },
            "assumptions": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["statement","material"],
                "properties": {
                  "statement": { "type": "string" },
                  "material": { "type": "boolean" }
                }
              }
            },
            "suggestions": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["category","suggestion"],
                "properties": {
                  "category": { "type": "string", "enum": ["tighten_constraints","increase_specificity","output_validation","model_adaptation","other"] },
                  "suggestion": { "type": "string" }
                }
              }
            },
            "unresolved_items": { "type": "array", "items": { "type": "string" } }
          }
        }
        """);

    private static Dictionary<string, JsonElement> Parse(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
}
