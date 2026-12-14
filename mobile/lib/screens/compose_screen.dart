import 'dart:async';

import 'package:material_ui/material_ui.dart';
import 'package:provider/provider.dart';

import '../models/models.dart';
import '../services/api_client.dart';
import '../services/refinement_backend.dart';
import '../widgets/common.dart';
import 'session_screen.dart';

/// Enter a prompt, see instant lint feedback, choose options and start the analysis.
class ComposeScreen extends StatefulWidget {
  /// Creates the screen.
  const ComposeScreen({super.key});

  @override
  State<ComposeScreen> createState() => _ComposeScreenState();
}

class _ComposeScreenState extends State<ComposeScreen> {
  final _prompt = TextEditingController();
  final _length = TextEditingController();
  Timer? _debounce;
  LintResult? _lint;
  bool _strict = false;
  bool _external = false;
  bool _variants = true;
  TargetModality _target = TargetModality.unknown;
  double _threshold = 95;
  bool _busy = false;
  ApiException? _error;

  @override
  void dispose() {
    _debounce?.cancel();
    _prompt.dispose();
    _length.dispose();
    super.dispose();
  }

  void _onChanged(String text) {
    setState(() {});
    _debounce?.cancel();
    _debounce = Timer(const Duration(milliseconds: 500), () async {
      if (text.trim().isEmpty) {
        setState(() => _lint = null);
        return;
      }
      try {
        final result = await context.read<SessionRouter>().lint(text);
        if (mounted && _prompt.text == text) setState(() => _lint = result);
      } on ApiException {
        // Lint is a convenience; ignore failures here and surface them on submit.
      }
    });
  }

  Future<void> _start() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final session = await context.read<SessionRouter>().createSession(
        _prompt.text,
        RefinementOptions(
          strictMode: _strict,
          allowExternalSources: _external,
          includeModelVariants: _variants,
          targetModality: _target,
          confidenceThreshold: _threshold.round(),
          lengthPreference: _length.text,
        ),
      );
      if (!mounted) return;
      await Navigator.of(context).pushReplacement(
        MaterialPageRoute<void>(
          builder: (_) =>
              SessionScreen(sessionId: session.id, initial: session),
        ),
      );
    } on ApiException catch (e) {
      setState(() => _error = e);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: AppBar(title: const Text('New prompt')),
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.all(16),
          children: [
            TextField(
              controller: _prompt,
              onChanged: _onChanged,
              minLines: 6,
              maxLines: 14,
              maxLength: 20000,
              style: const TextStyle(fontFamily: 'monospace', fontSize: 14),
              decoration: const InputDecoration(
                labelText: 'Your prompt',
                alignLabelWithHint: true,
                hintText: 'e.g. Write a blog post about our new product launch',
              ),
            ),
            if (_lint != null) ...[
              Row(
                children: [
                  Text(
                    'Instant checks',
                    style: Theme.of(context).textTheme.titleSmall,
                  ),
                  const Spacer(),
                  Tag('${_lint!.clarityScore}/100'),
                ],
              ),
              const SizedBox(height: 8),
              LintList(findings: _lint!.findings),
            ],
            const SizedBox(height: 8),
            ExpansionTile(
              title: const Text('Options'),
              tilePadding: EdgeInsets.zero,
              childrenPadding: const EdgeInsets.only(bottom: 8),
              children: [
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  title: const Text('Strict mode'),
                  subtitle: const Text(
                    'Every question must be answered; nothing is inferred.',
                  ),
                  value: _strict,
                  onChanged: (v) => setState(() => _strict = v),
                ),
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  title: const Text('Allow external sources'),
                  subtitle: const Text(
                    'Pre-approve web search when the prompt depends on current facts.',
                  ),
                  value: _external,
                  onChanged: (v) => setState(() => _external = v),
                ),
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  title: const Text('Model-specific variants'),
                  subtitle: const Text(
                    'Also produce text, multimodal and media-model versions.',
                  ),
                  value: _variants,
                  onChanged: (v) => setState(() => _variants = v),
                ),
                const SizedBox(height: 8),
                DropdownButtonFormField<TargetModality>(
                  initialValue: _target,
                  decoration: const InputDecoration(labelText: 'Target system'),
                  items: [
                    for (final m in TargetModality.values)
                      DropdownMenuItem(value: m, child: Text(m.label)),
                  ],
                  onChanged: (v) =>
                      setState(() => _target = v ?? TargetModality.unknown),
                ),
                const SizedBox(height: 12),
                Text('Confidence threshold: ${_threshold.round()}%'),
                Slider(
                  value: _threshold,
                  min: 70,
                  max: 100,
                  divisions: 30,
                  label: '${_threshold.round()}%',
                  onChanged: (v) => setState(() => _threshold = v),
                ),
                TextField(
                  controller: _length,
                  maxLength: 120,
                  decoration: const InputDecoration(
                    labelText: 'Length of the rewritten prompt',
                    hintText: 'Concise but complete',
                  ),
                ),
              ],
            ),
            if (_error != null)
              ErrorBanner(
                error: _error!,
                onDismiss: () => setState(() => _error = null),
              ),
            const SizedBox(height: 12),
            FilledButton.icon(
              onPressed: _busy || _prompt.text.trim().isEmpty ? null : _start,
              icon: _busy
                  ? SizedBox.square(
                      dimension: 18,
                      child: CircularProgressIndicator(
                        strokeWidth: 2,
                        color: scheme.onPrimary,
                      ),
                    )
                  : const Icon(Icons.search),
              label: Text(_busy ? 'Analysing…' : 'Analyse prompt'),
            ),
          ],
        ),
      ),
    );
  }
}
