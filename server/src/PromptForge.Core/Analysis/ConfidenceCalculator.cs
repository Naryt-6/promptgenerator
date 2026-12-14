using PromptForge.Core.Domain;

namespace PromptForge.Core.Analysis;

/// <summary>
/// Turns an analysis into an effective confidence score.
/// A model's self-reported confidence is not trusted on its own: the effective score is the lower of
/// (a) the model's confidence and (b) a weighted rubric over the prompt dimensions, and it is capped
/// below the threshold while any required question is open.
/// </summary>
public static class ConfidenceCalculator
{
    /// <summary>How much each dimension contributes to the rubric (sums to 100).</summary>
    public static readonly IReadOnlyDictionary<PromptDimension, int> Weights = new Dictionary<PromptDimension, int>
    {
        [PromptDimension.Objective] = 20,
        [PromptDimension.Constraints] = 15,
        [PromptDimension.OutputFormat] = 15,
        [PromptDimension.SuccessCriteria] = 15,
        [PromptDimension.Role] = 10,
        [PromptDimension.Context] = 10,
        [PromptDimension.Inputs] = 10,
        [PromptDimension.ModalityParameters] = 5,
    };

    /// <summary>Weighted 0-100 score of how completely the dimensions are specified.</summary>
    public static int RubricScore(IReadOnlyList<DimensionAssessment> dimensions)
    {
        double earned = 0;
        double possible = 0;

        foreach (var (dimension, weight) in Weights)
        {
            // A dimension the analyser did not report is treated as missing, never as satisfied.
            var status = dimensions.FirstOrDefault(d => d.Dimension == dimension)?.Status ?? DimensionStatus.Missing;
            if (status == DimensionStatus.NotApplicable)
            {
                continue;
            }

            possible += weight;
            earned += weight * status switch
            {
                DimensionStatus.Clear => 1.0,
                DimensionStatus.Partial => 0.5,
                _ => 0.0,
            };
        }

        return possible == 0 ? 0 : (int)Math.Round(earned / possible * 100, MidpointRounding.AwayFromZero);
    }

    /// <summary>Computes the effective confidence for an analysis under the session's options.</summary>
    public static ConfidenceReport Evaluate(PromptAnalysis analysis, RefinementOptions options)
    {
        var threshold = options.Normalised().ConfidenceThreshold;
        var model = Math.Clamp(analysis.Confidence, 0, 100);
        var rubric = RubricScore(analysis.Dimensions);
        var openRequired = analysis.Questions.Count(q => q.Required);

        var effective = Math.Min(model, rubric);
        if (openRequired > 0)
        {
            effective = Math.Min(effective, threshold - 1);
        }

        if (options.StrictMode && analysis.Questions.Count > 0)
        {
            effective = Math.Min(effective, threshold - 1);
        }

        return new ConfidenceReport
        {
            ModelConfidence = model,
            RubricScore = rubric,
            Effective = Math.Max(effective, 0),
            Threshold = threshold,
            OpenQuestions = analysis.Questions.Count,
            OpenRequiredQuestions = openRequired,
            MeetsThreshold = effective >= threshold,
        };
    }
}
