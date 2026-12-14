import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import '../models/models.dart';
import '../services/api_client.dart';
import '../theme.dart';

/// Circular confidence indicator with the effective score.
class ConfidenceRing extends StatelessWidget {
  /// Creates the ring.
  const ConfidenceRing({super.key, required this.report, this.size = 64});

  /// The confidence to show.
  final ConfidenceReport report;

  /// Diameter in logical pixels.
  final double size;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final colour = report.meetsThreshold ? scheme.ok : scheme.warn;
    return Semantics(
      label:
          'Confidence ${report.effective} percent, threshold ${report.threshold} percent',
      child: SizedBox.square(
        dimension: size,
        child: Stack(
          alignment: Alignment.center,
          children: [
            SizedBox.expand(
              child: CircularProgressIndicator(
                value: report.effective / 100,
                strokeWidth: 6,
                color: colour,
                backgroundColor: scheme.surfaceContainerHighest,
              ),
            ),
            Text(
              '${report.effective}%',
              style: Theme.of(context).textTheme.titleSmall,
            ),
          ],
        ),
      ),
    );
  }
}

/// Coloured chip for a session status.
class StatusChip extends StatelessWidget {
  /// Creates the chip.
  const StatusChip({super.key, required this.status});

  /// The status to show.
  final SessionStatus status;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final colour = status == SessionStatus.awaitingClarification
        ? scheme.warn
        : scheme.ok;
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
      decoration: BoxDecoration(
        color: colour.withValues(alpha: 0.12),
        borderRadius: BorderRadius.circular(999),
      ),
      child: Text(
        status.label,
        style: TextStyle(
          color: colour,
          fontSize: 12,
          fontWeight: FontWeight.w600,
        ),
      ),
    );
  }
}

/// Small rounded label.
class Tag extends StatelessWidget {
  /// Creates a tag.
  const Tag(this.text, {super.key, this.colour});

  /// Label text.
  final String text;

  /// Optional accent colour.
  final Color? colour;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final c = colour ?? scheme.onSurfaceVariant;
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
      decoration: BoxDecoration(
        border: Border.all(color: c.withValues(alpha: 0.4)),
        borderRadius: BorderRadius.circular(999),
      ),
      child: Text(
        text,
        style: TextStyle(color: c, fontSize: 12, fontWeight: FontWeight.w600),
      ),
    );
  }
}

/// The accent colour for a severity.
Color severityColour(BuildContext context, Severity s) {
  final scheme = Theme.of(context).colorScheme;
  return switch (s) {
    Severity.high => scheme.error,
    Severity.medium => scheme.warn,
    Severity.low => scheme.outline,
  };
}

/// A list item with a coloured severity bar on the left.
class SeverityTile extends StatelessWidget {
  /// Creates the tile.
  const SeverityTile({super.key, required this.severity, required this.child});

  /// Decides the bar colour.
  final Severity severity;

  /// Tile content.
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return Container(
      margin: const EdgeInsets.only(bottom: 8),
      padding: const EdgeInsets.fromLTRB(12, 8, 12, 8),
      decoration: BoxDecoration(
        color: Theme.of(context).colorScheme.surfaceContainerHighest
            .withValues(alpha: 0.5),
        borderRadius: BorderRadius.circular(8),
        border: Border(
          left: BorderSide(color: severityColour(context, severity), width: 3),
        ),
      ),
      child: child,
    );
  }
}

/// The linter's findings as severity tiles.
class LintList extends StatelessWidget {
  /// Creates the list.
  const LintList({super.key, required this.findings});

  /// Findings to show.
  final List<LintFinding> findings;

  @override
  Widget build(BuildContext context) {
    if (findings.isEmpty) {
      return Text(
        'No issues detected.',
        style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant),
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        for (final f in findings)
          SeverityTile(
            severity: f.severity,
            child: Text.rich(
              TextSpan(
                children: [
                  TextSpan(
                    text: '${f.ruleId}  ',
                    style: const TextStyle(
                      fontFamily: 'monospace',
                      fontSize: 11,
                    ),
                  ),
                  TextSpan(text: f.message),
                ],
              ),
            ),
          ),
      ],
    );
  }
}

/// Titled card used for each section of a session.
class SectionCard extends StatelessWidget {
  /// Creates the card.
  const SectionCard({
    super.key,
    required this.title,
    required this.child,
    this.trailing,
    this.colour,
  });

  /// Section title.
  final String title;

  /// Section content.
  final Widget child;

  /// Optional widget at the end of the title row.
  final Widget? trailing;

  /// Optional accent colour.
  final Color? colour;

  @override
  Widget build(BuildContext context) {
    return Card(
      color: colour,
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    title,
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                ),
                ?trailing,
              ],
            ),
            const SizedBox(height: 10),
            child,
          ],
        ),
      ),
    );
  }
}

/// Shows an API error with its detail lines.
class ErrorBanner extends StatelessWidget {
  /// Creates the banner.
  const ErrorBanner({super.key, required this.error, this.onDismiss});

  /// The error to show.
  final ApiException error;

  /// Called when the user dismisses the banner.
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Card(
      color: scheme.errorContainer,
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    error.title,
                    style: TextStyle(
                      fontWeight: FontWeight.bold,
                      color: scheme.onErrorContainer,
                    ),
                  ),
                ),
                if (onDismiss != null)
                  IconButton(
                    icon: const Icon(Icons.close),
                    onPressed: onDismiss,
                    color: scheme.onErrorContainer,
                    tooltip: 'Dismiss',
                  ),
              ],
            ),
            if (error.detail.isNotEmpty)
              Text(
                error.detail,
                style: TextStyle(color: scheme.onErrorContainer),
              ),
            for (final item in error.items)
              Text('• $item', style: TextStyle(color: scheme.onErrorContainer)),
          ],
        ),
      ),
    );
  }
}

/// Monospace block with a copy action.
class PromptBlock extends StatelessWidget {
  /// Creates the block.
  const PromptBlock({super.key, required this.text, this.highlight = false});

  /// Text to show.
  final String text;

  /// Uses the accent background.
  final bool highlight;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: scheme.surfaceContainerHighest.withValues(alpha: 0.5),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(
          color: highlight ? scheme.primary : scheme.outlineVariant,
        ),
      ),
      child: SelectableText(
        text,
        style: const TextStyle(
          fontFamily: 'monospace',
          fontSize: 13,
          height: 1.4,
        ),
      ),
    );
  }
}

/// Copies [text] and confirms with a snackbar.
Future<void> copyToClipboard(BuildContext context, String text) async {
  await Clipboard.setData(ClipboardData(text: text));
  if (context.mounted) {
    ScaffoldMessenger.of(context)
        .showSnackBar(const SnackBar(content: Text('Copied to clipboard')));
  }
}

/// A neutral banner explaining that something is running offline or from a saved copy.
class OfflineNotice extends StatelessWidget {
  /// Creates the notice with [message].
  const OfflineNotice(this.message, {super.key});

  /// The text to show.
  final String message;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Card(
      color: scheme.secondaryContainer,
      margin: const EdgeInsets.only(bottom: 12),
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Icon(Icons.cloud_off_outlined, color: scheme.onSecondaryContainer),
            const SizedBox(width: 12),
            Expanded(
              child: Text(
                message,
                style: TextStyle(color: scheme.onSecondaryContainer),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
