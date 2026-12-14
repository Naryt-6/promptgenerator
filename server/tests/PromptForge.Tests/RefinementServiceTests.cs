using PromptForge.Core.Domain;
using PromptForge.Core.Services;

namespace PromptForge.Tests;

public class RefinementServiceTests
{
    private const string Owner = "user-1";
    private const string Prompt = "Write a blog post about our product launch for developers.";

    [Fact]
    public async Task Start_WithConfidentAnalysis_IsReadyToRewrite()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Confident());

        var session = await f.Service.StartAsync(Owner, Prompt, null);

        Assert.Equal(SessionStatus.ReadyToRewrite, session.Status);
        Assert.True(session.CurrentRound!.Confidence.MeetsThreshold);
        Assert.Equal("Confident", session.Title);
        Assert.NotEmpty(session.Lint);
    }

    [Fact]
    public async Task Start_AssignsRoundScopedQuestionIds()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear(questions: 3));

        var session = await f.Service.StartAsync(Owner, Prompt, null);

        Assert.Equal(["r1q1", "r1q2", "r1q3"], session.OpenQuestions.Select(q => q.Id));
        Assert.Equal(SessionStatus.AwaitingClarification, session.Status);
    }

    [Fact]
    public async Task Start_CapsQuestionsPerRound()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear(questions: 12));

        var session = await f.Service.StartAsync(Owner, Prompt, null);

        Assert.Equal(RefinementService.MaxQuestionsPerRound, session.OpenQuestions.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Start_RejectsEmptyPrompt(string prompt)
    {
        var f = new ServiceFixture();
        await Assert.ThrowsAsync<PromptValidationException>(() => f.Service.StartAsync(Owner, prompt, null));
    }

    [Fact]
    public async Task Rewrite_BeforeThreshold_IsRefused()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        var ex = await Assert.ThrowsAsync<ClarificationRequiredException>(
            () => f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest()));

        Assert.Contains(ex.Unresolved, u => u.Contains("Question 1?", StringComparison.Ordinal));
        Assert.Empty(f.Intelligence.RewriteCalls);
    }

    [Fact]
    public async Task Answers_TriggerReanalysis_WithHistory()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear(questions: 2)).Then(Analyses.Confident());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        session = await f.Service.SubmitAnswersAsync(Owner, session.Id,
        [
            new ClarificationAnswer { QuestionId = "r1q1", Answer = "A bullet list" },
            new ClarificationAnswer { QuestionId = "r1q2", Answer = "Developers" },
        ], null);

        Assert.Equal(SessionStatus.ReadyToRewrite, session.Status);
        Assert.Equal(2, session.Rounds.Count);
        var history = f.Intelligence.AnalysisCalls[1].History;
        Assert.Equal(2, history.Count);
        Assert.Equal("A bullet list", history[0].Answer);
        Assert.False(history[0].Declined);
    }

    [Fact]
    public async Task SkippedQuestions_AreRecordedAsDeclined()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear(questions: 2)).Then(Analyses.Confident());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        session = await f.Service.SubmitAnswersAsync(Owner, session.Id,
            [new ClarificationAnswer { QuestionId = "r1q1", Answer = "Yes" }], null);

        var answers = session.Rounds[0].Answers;
        Assert.True(answers.Single(a => a.QuestionId == "r1q2").Declined);
        Assert.True(f.Intelligence.AnalysisCalls[1].History.Single(h => h.QuestionId == "r1q2").Declined);
    }

    [Fact]
    public async Task AnswersToUnknownQuestions_AreRejected()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        await Assert.ThrowsAsync<PromptValidationException>(() => f.Service.SubmitAnswersAsync(Owner, session.Id,
            [new ClarificationAnswer { QuestionId = "r9q9", Answer = "x" }], null));
    }

    [Fact]
    public async Task OversizedAnswers_AreRejected()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear());
        var session = await f.Service.StartAsync(Owner, Prompt, null);
        var id = session.OpenQuestions[0].Id;

        var ex = await Assert.ThrowsAsync<PromptValidationException>(() => f.Service.SubmitAnswersAsync(Owner, session.Id,
            [new ClarificationAnswer { QuestionId = id, Answer = new string('x', RefinementService.MaxAnswerLength + 1) }], null));
        Assert.Contains(id, ex.Details);
    }

    [Fact]
    public async Task StrictMode_RejectsIncompleteAnswers()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear(questions: 2, required: false));
        var session = await f.Service.StartAsync(Owner, Prompt, new RefinementOptions { StrictMode = true });

        Assert.All(session.OpenQuestions, q => Assert.True(q.Required));

        var ex = await Assert.ThrowsAsync<ClarificationIncompleteException>(() => f.Service.SubmitAnswersAsync(Owner, session.Id,
        [
            new ClarificationAnswer { QuestionId = "r1q1", Answer = "Yes" },
            new ClarificationAnswer { QuestionId = "r1q2", Answer = "  " },
        ], null));
        Assert.Equal(["r1q2"], ex.MissingQuestionIds);
    }

    [Fact]
    public async Task StrictMode_NeverAllowsForcedRewrite()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear());
        var session = await f.Service.StartAsync(Owner, Prompt, new RefinementOptions { StrictMode = true });

        await Assert.ThrowsAsync<ClarificationRequiredException>(() =>
            f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest { Force = true, AcceptAssumptions = true }));
        Assert.False(SessionActions.For(session).CanProceedWithGaps);
    }

    [Fact]
    public async Task StrictMode_DropsProposedAssumptions()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear(materialAssumption: true));

        var session = await f.Service.StartAsync(Owner, Prompt, new RefinementOptions { StrictMode = true });

        Assert.Empty(session.LatestAnalysis!.ProposedAssumptions);
    }

    [Fact]
    public async Task ForcedRewrite_WithMaterialAssumptions_RequiresApproval()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear(materialAssumption: true));
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        var ex = await Assert.ThrowsAsync<AssumptionApprovalRequiredException>(() =>
            f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest { Force = true }));
        Assert.Equal(["Output is a bullet list."], ex.Assumptions);

        session = await f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest { Force = true, AcceptAssumptions = true });

        Assert.Equal(SessionStatus.Completed, session.Status);
        var assumption = Assert.Single(session.Rewrite!.Assumptions);
        Assert.True(assumption.ApprovedByUser);
        Assert.Contains(session.Rewrite.UnresolvedItems, u => u.StartsWith("Unanswered:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ForcedRewrite_WithOnlyMinorAssumptions_DisclosesGaps()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        session = await f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest { Force = true });

        Assert.Equal(SessionStatus.Completed, session.Status);
        Assert.Contains(session.Rewrite!.UnresolvedItems, u => u.Contains("Question 1?", StringComparison.Ordinal));
        Assert.Contains(session.Rewrite.UnresolvedItems, u => u.StartsWith("Not specified (OutputFormat)", StringComparison.Ordinal));
        Assert.Equal("scripted", session.Rewrite.Engine);
    }

    [Fact]
    public async Task ExternalInformation_RequiresPermission_BeforeRewrite()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Confident() with
        {
            RequiresExternalInformation = true,
            ExternalInformationReason = "Needs current versions.",
        });
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        Assert.Equal(ExternalSourcePermission.Pending, session.ExternalSourcePermission);
        Assert.True(SessionActions.For(session).NeedsExternalSourceDecision);
        await Assert.ThrowsAsync<ExternalPermissionRequiredException>(() =>
            f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest()));

        session = await f.Service.SubmitAnswersAsync(Owner, session.Id, [], allowExternalSources: true);
        session = await f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest());

        Assert.Equal(1, f.Intelligence.ResearchCalls);
        Assert.Equal("https://example.com/docs", Assert.Single(session.Rewrite!.Sources).Url);
    }

    [Fact]
    public async Task ExternalInformation_Denied_IsDisclosed_AndNoResearchRuns()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Confident() with { RequiresExternalInformation = true });
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        session = await f.Service.SubmitAnswersAsync(Owner, session.Id, [], allowExternalSources: false);
        session = await f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest());

        Assert.Equal(0, f.Intelligence.ResearchCalls);
        Assert.True(f.Intelligence.RewriteCalls[0].ExternalSourcesDenied);
        Assert.Contains(session.Rewrite!.UnresolvedItems, u => u.Contains("permission denied", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExternalInformation_PreApproved_SkipsPrompt()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Confident() with { RequiresExternalInformation = true });

        var session = await f.Service.StartAsync(Owner, Prompt, new RefinementOptions { AllowExternalSources = true });

        Assert.Equal(ExternalSourcePermission.Granted, session.ExternalSourcePermission);
        Assert.True(SessionActions.For(session).CanRewrite);
    }

    [Fact]
    public async Task Sessions_AreScopedToTheirOwner()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Confident());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        await Assert.ThrowsAsync<SessionNotFoundException>(() => f.Service.GetAsync("someone-else", session.Id));
        Assert.Empty(await f.Service.ListAsync("someone-else"));
        Assert.Single(await f.Service.ListAsync(Owner));
    }

    [Fact]
    public async Task AllDeclined_ClosesRound_WithoutReanalysis()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Unclear());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        session = await f.Service.SubmitAnswersAsync(Owner, session.Id,
        [
            new ClarificationAnswer { QuestionId = "r1q1", Declined = true },
            new ClarificationAnswer { QuestionId = "r1q2", Declined = true },
        ], null);

        Assert.Single(f.Intelligence.AnalysisCalls);
        Assert.Empty(session.OpenQuestions);
        Assert.Equal(SessionStatus.AwaitingClarification, session.Status);
        var actions = SessionActions.For(session);
        Assert.True(actions.CanProceedWithGaps);
        Assert.False(actions.CanAnswer);
    }

    [Fact]
    public async Task Delete_RemovesSession()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Confident());
        var session = await f.Service.StartAsync(Owner, Prompt, null);

        await f.Service.DeleteAsync(Owner, session.Id);

        await Assert.ThrowsAsync<SessionNotFoundException>(() => f.Service.DeleteAsync(Owner, session.Id));
    }

    [Fact]
    public async Task VariantsAreOmitted_WhenNotRequested()
    {
        var f = new ServiceFixture();
        f.Intelligence.Then(Analyses.Confident());
        var session = await f.Service.StartAsync(Owner, Prompt, new RefinementOptions { IncludeModelVariants = false });

        session = await f.Service.RewriteAsync(Owner, session.Id, new RewriteRequest());

        Assert.Empty(session.Rewrite!.Variants);
    }
}
