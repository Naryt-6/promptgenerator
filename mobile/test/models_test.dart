import 'package:flutter_test/flutter_test.dart';
import 'package:promptforge/models/models.dart';

import 'fixtures.dart';

void main() {
  test('parses a session awaiting clarification', () {
    final s = RefinementSession.fromJson(sessionJson());

    expect(s.status, SessionStatus.awaitingClarification);
    expect(s.options.targetModality, TargetModality.text);
    expect(s.lint.single.severity, Severity.high);
    expect(s.currentRound!.confidence.effective, 60);
    expect(
      s.currentRound!.analysis.dimensions[1].status,
      DimensionStatus.notApplicable,
    );
    expect(s.openQuestions.single.suggestedAnswers, [
      'Developers',
      'Executives',
    ]);
    expect(s.actions.canAnswer, isTrue);
    expect(s.rewrite, isNull);
  });

  test('parses a completed session with a rewrite', () {
    final s = RefinementSession.fromJson(
      sessionJson(status: 'completed', withRewrite: true),
    );

    expect(s.status, SessionStatus.completed);
    expect(s.rewrite!.variants.single.label, 'Text-only LLM');
    expect(s.rewrite!.assumptions.single.approvedByUser, isTrue);
    expect(s.rewrite!.suggestions.single.category, 'outputValidation');
  });

  test('unknown enum values fall back safely', () {
    expect(
      SessionStatus.parse('somethingNew'),
      SessionStatus.awaitingClarification,
    );
    expect(TargetModality.parse(null), TargetModality.unknown);
  });

  test('options serialise without an empty length preference', () {
    final json = const RefinementOptions(
      strictMode: true,
      lengthPreference: '  ',
    ).toJson();
    expect(json['strictMode'], isTrue);
    expect(json.containsKey('lengthPreference'), isFalse);
  });

  test('humanize turns camelCase into sentence case', () {
    expect(humanize('outputFormat'), 'Output format');
    expect(humanize('missingConstraint'), 'Missing constraint');
  });
}
