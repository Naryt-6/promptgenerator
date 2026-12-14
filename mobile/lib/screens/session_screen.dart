import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';
import 'package:provider/provider.dart';

import '../models/models.dart';
import '../services/refinement_backend.dart';
import '../state/session_controller.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/rewrite_view.dart';

/// One session: understanding, clarifying questions, permission decisions and the result.
class SessionScreen extends StatefulWidget {
  /// Opens [sessionId]; [initial] avoids a reload when the caller already has the session.
  const SessionScreen({super.key, required this.sessionId, this.initial});

  /// The session to show.
  final String sessionId;

  /// Already-loaded session, if any.
  final RefinementSession? initial;

  @override
  State<SessionScreen> createState() => _SessionScreenState();
}

class _SessionScreenState extends State<SessionScreen> {
  late final SessionController _controller = SessionController(
    context.read<SessionRouter>(),
    initial: widget.initial,
  );

  @override
  void initState() {
    super.initState();
    if (widget.initial == null) _controller.load(widget.sessionId);
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return ChangeNotifierProvider.value(
      value: _controller,
      child: Consumer<SessionController>(
        builder: (context, c, _) {
          final s = c.session;
          final link = s == null
              ? null
              : context.read<SessionRouter>().webLink(s.id);
          return Scaffold(
            appBar: AppBar(
              title: Text(
                s?.title ?? 'Session',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
              ),
              actions: [
                // Same account, same data: a server session can be continued in the web app.
                if (link != null)
                  IconButton(
                    tooltip: 'Copy web app link',
                    icon: const Icon(Icons.link),
                    onPressed: () async {
                      await Clipboard.setData(
                        ClipboardData(text: link.toString()),
                      );
                      if (context.mounted) {
                        ScaffoldMessenger.of(context).showSnackBar(
                          const SnackBar(
                            content: Text(
                              'Link copied. Open it on a computer signed in to the same account.',
                            ),
                          ),
                        );
                      }
                    },
                  ),
              ],
              bottom: c.busy
                  ? const PreferredSize(
                      preferredSize: Size.fromHeight(3),
                      child: LinearProgressIndicator(),
                    )
                  : null,
            ),
            body: s == null
                ? Center(
                    child: c.error != null
                        ? Padding(
                            padding: const EdgeInsets.all(16),
                            child: ErrorBanner(error: c.error!),
                          )
                        : const CircularProgressIndicator(),
                  )
                : _SessionBody(session: s),
          );
        },
      ),
    );
  }
}

class _SessionBody extends StatelessWidget {
  const _SessionBody({required this.session});

  final RefinementSession session;

  @override
  Widget build(BuildContext context) {
    final c = context.watch<SessionController>();
    final round = session.currentRound!;
    final analysis = round.analysis;
    final actions = session.actions;
    final scheme = Theme.of(context).colorScheme;

    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Row(
          children: [
            Expanded(
              child: Wrap(
                spacing: 6,
                runSpacing: 6,
                children: [
                  StatusChip(status: session.status),
                  if (session.options.strictMode)
                    Tag('Strict mode', colour: scheme.warn),
                  Tag('Round ${round.number}'),
                  Tag(analysis.detectedModality.label),
                ],
              ),
            ),
            ConfidenceRing(report: round.confidence),
          ],
        ),
        Padding(
          padding: const EdgeInsets.only(top: 4, bottom: 12),
          child: Text(
            'Model ${round.confidence.modelConfidence}% · coverage ${round.confidence.rubricScore}% · threshold ${round.confidence.threshold}%',
            textAlign: TextAlign.end,
            style: TextStyle(fontSize: 12, color: scheme.onSurfaceVariant),
          ),
        ),
        if (SessionRouter.isLocalId(session.id))
          const OfflineNotice(
            'Analysed on this device with the rule-based engine. It is stored only on this phone and is not synced to your account.',
          ),
        if (c.error != null) ...[
          ErrorBanner(error: c.error!, onDismiss: c.dismissError),
          const SizedBox(height: 12),
        ],
        if (session.rewrite != null)
          RewriteView(rewrite: session.rewrite!)
        else
          Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: 12,
            children: [
              SectionCard(
                title: 'Understanding',
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: 8,
                  children: [
                    Text(analysis.intentSummary),
                    if (actions.blocker != null)
                      Text(
                        actions.blocker!,
                        style: TextStyle(
                          color: scheme.warn,
                          fontWeight: FontWeight.w500,
                        ),
                      ),
                  ],
                ),
              ),
              if (actions.needsExternalSourceDecision)
                _ExternalDecision(reason: analysis.externalInformationReason),
              if (actions.canAnswer) _Questions(session: session),
              _RewriteActions(session: session),
            ],
          ),
        const SizedBox(height: 12),
        ExpansionTile(
          title: const Text('Original prompt'),
          tilePadding: EdgeInsets.zero,
          children: [PromptBlock(text: session.originalPrompt)],
        ),
        if (analysis.issues.isNotEmpty)
          ExpansionTile(
            title: Text('Issues found (${analysis.issues.length})'),
            tilePadding: EdgeInsets.zero,
            children: [
              for (final i in analysis.issues)
                SeverityTile(
                  severity: i.severity,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    spacing: 4,
                    children: [
                      Tag(humanize(i.category)),
                      Text(i.description),
                      if (i.excerpt != null)
                        Text(
                          '“${i.excerpt}”',
                          style: const TextStyle(fontStyle: FontStyle.italic),
                        ),
                    ],
                  ),
                ),
            ],
          ),
        ExpansionTile(
          title: const Text('Coverage'),
          tilePadding: EdgeInsets.zero,
          children: [
            for (final d in analysis.dimensions)
              ListTile(
                dense: true,
                contentPadding: EdgeInsets.zero,
                leading: Icon(
                  Icons.circle,
                  size: 12,
                  color: switch (d.status) {
                    DimensionStatus.clear => scheme.ok,
                    DimensionStatus.partial => scheme.warn,
                    DimensionStatus.missing => scheme.error,
                    DimensionStatus.notApplicable => scheme.outlineVariant,
                  },
                ),
                title: Text(humanize(d.dimension)),
                subtitle: Text(d.note),
                trailing: Text(humanize(d.status.name)),
              ),
          ],
        ),
      ],
    );
  }
}

class _ExternalDecision extends StatelessWidget {
  const _ExternalDecision({this.reason});

  final String? reason;

  @override
  Widget build(BuildContext context) {
    final c = context.read<SessionController>();
    final busy = context.select<SessionController, bool>((c) => c.busy);
    return SectionCard(
      title: 'Permission to use external sources',
      colour: Theme.of(context).colorScheme.primaryContainer
          .withValues(alpha: 0.4),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: 8,
        children: [
          Text(reason ?? 'This prompt depends on up-to-date information.'),
          const Text(
            'If you allow it, PromptForge searches the web for the specific facts the rewrite needs and lists its sources. If you decline, time-sensitive facts are flagged as unverified.',
            style: TextStyle(fontSize: 13),
          ),
          Row(
            spacing: 8,
            children: [
              FilledButton(
                onPressed: busy ? null : () => c.decideExternalSources(true),
                child: const Text('Allow'),
              ),
              OutlinedButton(
                onPressed: busy ? null : () => c.decideExternalSources(false),
                child: const Text('Decline'),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _Questions extends StatelessWidget {
  const _Questions({required this.session});

  final RefinementSession session;

  @override
  Widget build(BuildContext context) {
    final c = context.watch<SessionController>();
    final scheme = Theme.of(context).colorScheme;
    final required = session.openQuestions.where((q) => q.required).length;

    return SectionCard(
      title: 'Clarifying questions',
      trailing: Text(
        '$required required',
        style: TextStyle(color: scheme.onSurfaceVariant, fontSize: 12),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          for (final (index, q) in session.openQuestions.indexed)
            _QuestionField(
              key: ValueKey(q.id),
              number: index + 1,
              question: q,
              draft: c.drafts[q.id]!,
              allowSkip: !session.options.strictMode,
            ),
          FilledButton(
            onPressed: c.busy ? null : c.submitAnswers,
            child: Text(c.busy ? 'Submitting…' : 'Submit answers'),
          ),
        ],
      ),
    );
  }
}

class _QuestionField extends StatefulWidget {
  const _QuestionField({
    super.key,
    required this.number,
    required this.question,
    required this.draft,
    required this.allowSkip,
  });

  final int number;
  final ClarifyingQuestion question;
  final AnswerDraft draft;
  final bool allowSkip;

  @override
  State<_QuestionField> createState() => _QuestionFieldState();
}

class _QuestionFieldState extends State<_QuestionField> {
  late final TextEditingController _text = TextEditingController(
    text: widget.draft.text,
  );

  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = context.read<SessionController>();
    final q = widget.question;
    final declined = widget.draft.declined;
    final scheme = Theme.of(context).colorScheme;

    return Opacity(
      opacity: declined ? 0.55 : 1,
      child: Padding(
        padding: const EdgeInsets.only(bottom: 18),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 6,
          children: [
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Expanded(
                  child: Text(
                    '${widget.number}. ${q.question}',
                    style: const TextStyle(fontWeight: FontWeight.w600),
                  ),
                ),
                if (q.required) Tag('Required', colour: scheme.warn),
              ],
            ),
            Text(
              q.rationale,
              style: TextStyle(fontSize: 13, color: scheme.onSurfaceVariant),
            ),
            if (q.suggestedAnswers.isNotEmpty)
              Wrap(
                spacing: 6,
                runSpacing: 6,
                children: [
                  for (final s in q.suggestedAnswers)
                    ChoiceChip(
                      label: Text(s),
                      selected: _text.text == s,
                      onSelected: declined
                          ? null
                          : (_) {
                              _text.text = s;
                              c.setAnswer(q.id, s);
                            },
                    ),
                ],
              ),
            TextField(
              controller: _text,
              enabled: !declined,
              minLines: 1,
              maxLines: 4,
              decoration: const InputDecoration(
                hintText: 'Your answer',
                isDense: true,
              ),
              onChanged: (v) => c.setAnswer(q.id, v),
            ),
            if (widget.allowSkip)
              CheckboxListTile(
                dense: true,
                contentPadding: EdgeInsets.zero,
                controlAffinity: ListTileControlAffinity.leading,
                value: declined,
                title: const Text('Skip (listed as unresolved)'),
                onChanged: (v) =>
                    setState(() => c.setDeclined(q.id, v ?? false)),
              ),
          ],
        ),
      ),
    );
  }
}

class _RewriteActions extends StatelessWidget {
  const _RewriteActions({required this.session});

  final RefinementSession session;

  @override
  Widget build(BuildContext context) {
    final c = context.watch<SessionController>();
    final a = session.actions;
    final scheme = Theme.of(context).colorScheme;

    if (a.canRewrite) {
      return SectionCard(
        title: 'Rewrite',
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 8,
          children: [
            const Text('The clarification threshold is met.'),
            FilledButton.icon(
              onPressed: c.busy ? null : () => c.rewrite(),
              icon: const Icon(Icons.auto_fix_high),
              label: Text(c.busy ? 'Rewriting…' : 'Generate rewrite'),
            ),
          ],
        ),
      );
    }

    if (a.canProceedWithGaps) {
      return SectionCard(
        title: 'Rewrite',
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 8,
          children: [
            Text(
              'You can proceed now. Every gap will be listed in the result as unresolved; nothing is guessed silently.',
              style: TextStyle(color: scheme.onSurfaceVariant),
            ),
            if (a.requiresAssumptionApproval) ...[
              const Text(
                'Proceeding requires these assumptions, which would materially affect the result:',
                style: TextStyle(fontWeight: FontWeight.w600),
              ),
              for (final m in a.materialAssumptions) Text('• $m'),
              CheckboxListTile(
                contentPadding: EdgeInsets.zero,
                controlAffinity: ListTileControlAffinity.leading,
                value: c.acceptAssumptions,
                title: const Text('I approve these assumptions'),
                onChanged: (v) => c.setAcceptAssumptions(v ?? false),
              ),
            ],
            OutlinedButton(
              onPressed:
                  c.busy ||
                      (a.requiresAssumptionApproval && !c.acceptAssumptions)
                  ? null
                  : () => c.rewrite(force: true),
              child: const Text('Proceed with gaps disclosed'),
            ),
          ],
        ),
      );
    }

    if (session.options.strictMode) {
      return SectionCard(
        title: 'Rewrite',
        child: Text(
          'Strict mode: the rewrite unlocks once every question has an explicit answer.',
          style: TextStyle(color: scheme.onSurfaceVariant),
        ),
      );
    }

    return const SizedBox.shrink();
  }
}
