using System.Globalization;
using System.Text;
using PromptForge.Core.Domain;

namespace PromptForge.Web;

/// <summary>Renders a rewrite as a portable Markdown document.</summary>
public static class MarkdownExport
{
    /// <summary>Renders a rewrite (prompt, variants, rationale, disclosures) as a Markdown document.</summary>
    public static string Render(PromptRewrite r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Rewritten prompt").AppendLine().AppendLine("```text").AppendLine(r.RewrittenPrompt).AppendLine("```").AppendLine();

        foreach (var v in r.Variants)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"## Variant: {v.Label}");
            if (!string.IsNullOrWhiteSpace(v.Notes))
            {
                sb.AppendLine().AppendLine(v.Notes);
            }

            sb.AppendLine().AppendLine("```text").AppendLine(v.Prompt).AppendLine("```").AppendLine();
        }

        sb.AppendLine("## Why this is more reliable").AppendLine().AppendLine(r.Rationale).AppendLine();
        Section(sb, "Could not be resolved", r.UnresolvedItems);
        Section(sb, "Assumptions", r.Assumptions.Select(a =>
            a.Statement + (a.Material ? " (material)" : "") + (a.ApprovedByUser ? " (approved)" : "")).ToList());
        Section(sb, "Suggestions", r.Suggestions.Select(s => s.Suggestion).ToList());
        Section(sb, "Sources", r.Sources.Select(s => $"[{s.Title}]({s.Url})").ToList());
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string title, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"## {title}").AppendLine();
        foreach (var item in items)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- {item}");
        }

        sb.AppendLine();
    }
}
