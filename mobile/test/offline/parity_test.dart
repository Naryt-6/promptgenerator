// Runs shared/engine-fixtures.json against the Dart port of the rule engine. The C# test suite
// asserts the same file, so the on-device engine and the server's offline engine stay identical.

import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:promptforge/offline/offline_engine.dart';
import 'package:promptforge/offline/prompt_linter.dart';

void main() {
  final file = File('../shared/engine-fixtures.json');
  final cases =
      (jsonDecode(file.readAsStringSync()) as Map<String, dynamic>)['cases']
          as List<dynamic>;

  for (final raw in cases) {
    final item = raw as Map<String, dynamic>;
    final prompt = item['prompt'] as String;
    final expected = item['expected'] as Map<String, dynamic>;

    test('parity: "${prompt.split('\n').first}"', () {
      final lint = lintPrompt(prompt);
      final analysis = analyzePrompt(
        prompt: prompt,
        options: const {'targetModality': 'unknown'},
        lint: lint,
        history: const [],
      );

      final actual = {
        'ruleIds': [for (final f in lint) f['ruleId']],
        'clarityScore': clarityScore(lint),
        'wordCount': wordCount(prompt),
        'detectedModality': analysis['detectedModality'],
        'questionDimensions': [
          for (final q in analysis['questions'] as List<Json>) q['dimension'],
        ],
        'rubricScore': rubricScore(analysis['dimensions'] as List<Json>),
        'confidence': analysis['confidence'],
      };
      expect(actual, expected);
    });
  }
}
