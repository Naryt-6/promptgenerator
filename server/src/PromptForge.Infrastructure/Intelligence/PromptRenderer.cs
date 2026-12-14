using System.Globalization;
using System.Net;
using System.Text;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;

namespace PromptForge.Infrastructure.Intelligence;

/// <summary>Renders the per-request user turn for each stage. Pure functions, unit-tested.</summary>
internal static class PromptRenderer
{
    public static string RenderAnalysis(AnalysisContext ctx)
    {
        var sb = new StringBuilder();
        AppendOptions(sb, ctx.Options);
        sb.Append(CultureInfo.InvariantCulture, $"<round>{ctx.RoundNumber}</round>\n\n");
        AppendPrompt(sb, ctx.OriginalPrompt);

        sb.Append("<lint_findings>\n");
        if (ctx.Lint.Count == 0)
        {
            sb.Append("none\n");
        }

        foreach (var f in ctx.Lint)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- [{f.RuleId}, {f.Severity}] {f.Message}\n");
        }

        sb.Append("</lint_findings>\n\n");
        AppendHistory(sb, ctx.History);
        sb.Append("Analyse the prompt under review.");
        return sb.ToString();
    }

    public static string RenderRewrite(RewriteContext ctx)
    {
        var sb = new StringBuilder();
        AppendOptions(sb, ctx.Options);
        AppendPrompt(sb, ctx.OriginalPrompt);
        AppendHistory(sb, ctx.History);

        var a = ctx.Analysis;
        sb.Append("<latest_analysis>\n");
        sb.Append(CultureInfo.InvariantCulture, $"intent: {a.IntentSummary}\n");
        sb.Append(CultureInfo.InvariantCulture, $"detected_modality: {a.DetectedModality.ToString().ToLowerInvariant()}\n");
        foreach (var d in a.Dimensions)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- {d.Dimension}: {d.Status} - {d.Note}\n");
        }

        foreach (var i in a.Issues)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- issue ({i.Category}, {i.Severity}): {i.Description}\n");
        }

        sb.Append("</latest_analysis>\n\n");

        AppendList(sb, "unresolved_items", ctx.UnresolvedItems);
        AppendList(sb, "approved_assumptions", ctx.ApprovedAssumptions
            .Select(x => x.Material ? $"{x.Statement} (material, approved by the user)" : x.Statement)
            .ToList());

        if (ctx.Research is { } r)
        {
            sb.Append("<research_brief>\n").Append(r.Summary.Trim()).Append('\n');
            foreach (var s in r.Sources)
            {
                sb.Append(CultureInfo.InvariantCulture, $"source: {s.Title} - {s.Url}\n");
            }

            sb.Append("</research_brief>\n\n");
        }
        else if (ctx.ExternalSourcesDenied)
        {
            sb.Append("<external_sources>denied by the user</external_sources>\n\n");
        }

        sb.Append("Write the rewritten prompt.");
        return sb.ToString();
    }

    public static string RenderResearch(ResearchContext ctx)
    {
        var sb = new StringBuilder();
        AppendPrompt(sb, ctx.OriginalPrompt);
        AppendHistory(sb, ctx.History);
        sb.Append(CultureInfo.InvariantCulture,
            $"<why_current_information_is_needed>{Escape(ctx.Analysis.ExternalInformationReason ?? "")}</why_current_information_is_needed>\n\n");
        sb.Append("Gather the facts needed.");
        return sb.ToString();
    }

    private static void AppendOptions(StringBuilder sb, RefinementOptions o)
    {
        sb.Append("<options>\n");
        sb.Append(CultureInfo.InvariantCulture, $"strict_mode: {o.StrictMode.ToString().ToLowerInvariant()}\n");
        sb.Append(CultureInfo.InvariantCulture, $"confidence_threshold: {o.ConfidenceThreshold}\n");
        sb.Append(CultureInfo.InvariantCulture, $"target_modality: {o.TargetModality.ToString().ToLowerInvariant()}\n");
        sb.Append(CultureInfo.InvariantCulture, $"include_variants: {o.IncludeModelVariants.ToString().ToLowerInvariant()}\n");
        sb.Append(CultureInfo.InvariantCulture, $"length_preference: {Escape(o.LengthPreference ?? "concise but complete")}\n");
        sb.Append("</options>\n\n");
    }

    private static void AppendPrompt(StringBuilder sb, string prompt) =>
        sb.Append("<prompt_under_review>\n").Append(Escape(prompt)).Append("\n</prompt_under_review>\n\n");

    private static void AppendHistory(StringBuilder sb, IReadOnlyList<AnsweredQuestion> history)
    {
        sb.Append("<clarification_history>\n");
        if (history.Count == 0)
        {
            sb.Append("none\n");
        }

        foreach (var h in history)
        {
            var answer = h.Declined ? "[declined - do not assume an answer]" : Escape(h.Answer ?? "");
            sb.Append(CultureInfo.InvariantCulture, $"<qa id=\"{h.QuestionId}\">\nQ: {Escape(h.Question)}\nA: {answer}\n</qa>\n");
        }

        sb.Append("</clarification_history>\n\n");
    }

    private static void AppendList(StringBuilder sb, string tag, IReadOnlyList<string> items)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<{tag}>\n");
        if (items.Count == 0)
        {
            sb.Append("none\n");
        }

        foreach (var item in items)
        {
            sb.Append("- ").Append(Escape(item)).Append('\n');
        }

        sb.Append(CultureInfo.InvariantCulture, $"</{tag}>\n\n");
    }

    /// <summary>Escapes angle brackets so user text cannot close or forge the structural tags.</summary>
    internal static string Escape(string text) => WebUtility.HtmlEncode(text)
        .Replace("&quot;", "\"", StringComparison.Ordinal)
        .Replace("&#39;", "'", StringComparison.Ordinal);
}
