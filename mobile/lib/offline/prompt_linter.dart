// On-device port of the server's PromptLinter (server/src/PromptForge.Core/Analysis/PromptLinter.cs).
//
// Fast, deterministic checks that need no network and no model. The rules, ids, messages and
// ordering match the C# version; test/offline/parity_test.dart runs the shared fixtures in
// shared/lint-fixtures.json against this file, and the C# tests run the same fixtures, so the
// two implementations cannot drift apart unnoticed.

/// JSON-shaped map, as used by the API and the local store.
typedef Json = Map<String, dynamic>;

/// Maximum prompt length accepted by the app (same limit as the server).
const maxPromptLength = 20000;

RegExp _re(String pattern) =>
    RegExp(pattern, caseSensitive: false, unicode: true);

final _word = RegExp(r"\b[\p{L}\p{N}'-]+\b", unicode: true);
final _vagueQuantifier = _re(
  r'\b(some|a few|several|many|various|a lot of|lots of|a bunch of|etc\.?|and so on|stuff|things)\b',
);
final _subjectiveQuality = _re(
  r'\b(good|nice|great|better|best|interesting|engaging|high[- ]quality|professional|modern|clean|amazing|awesome|cool|catchy|compelling|appropriate)\b',
);
final _outputFormat = _re(
  r'\b(list|bullet|table|json|yaml|xml|csv|markdown|html|paragraph|essay|outline|code block|function|class|script|format|template|headings?|sections?|aspect ratio|resolution|\d+\s?x\s?\d+|fps|png|jpe?g|mp3|wav|mp4|schema|step[- ]by[- ]step|numbered)\b',
);
final _lengthSpec = _re(
  r'\b\d+\s*(-|to)?\s*\d*\s*(words?|sentences?|paragraphs?|pages?|characters?|chars|tokens?|lines?|items?|bullets?|points?|examples?|seconds?|secs?|minutes?|mins?|slides?|steps?|px|pixels?)\b',
);
final _lengthWord = _re(
  r'\b(one|two|three|four|five|six|seven|eight|nine|ten|single)\s+(words?|sentences?|paragraphs?|pages?|lines?|items?|bullets?|points?|examples?|slides?|steps?)\b',
);
final _danglingStart = _re(
  r'^\s*(it|this|that|these|those|they|the above|the following|same as before|as discussed)\b',
);
final _verbThenReference = _re(
  r'^\s*(please\s+)?\w+\s+(it|this|these|those|the above)\b(?!\s+(is|are|was|were)\b)',
);
final _introducedBlock = RegExp(r':\s*\n\s*\S');
final _roleOrAudience = _re(
  r'\b(you are|act as|acting as|as an? \w+|role|persona|audience|for (beginners|experts|developers|students|children|kids|executives|customers|readers|users|engineers|managers)|readers?|target users?)\b',
);
final _hedge = _re(
  r'\b(maybe|perhaps|if possible|try to|kind of|sort of|somewhat|might want to|could you possibly)\b',
);
final _briefWord = _re(r'\b(brief|short|concise|succinct|one[- ]liner)\b');
final _detailedWord = _re(
  r'\b(detailed|comprehensive|in[- ]depth|exhaustive|thorough)\b',
);
final _timeSensitive = _re(
  r"\b(latest|current(ly)?|today'?s?|recent(ly)?|this (year|month|week)|right now|up[- ]to[- ]date|newest|trending)\b",
);
final _placeholder = _re(
  r'(\[[^\]\n]{0,40}\]|\{\{?[^}\n]{0,40}\}?\}|<insert[^>\n]*>|\bTODO\b|\bTBD\b|\bXXX\b)',
);

const _severityRank = {'low': 0, 'medium': 1, 'high': 2};

/// Counts words the same way the server does (letters, digits, apostrophes, hyphens).
int wordCount(String text) => _word.allMatches(text).length;

/// Runs every rule and returns findings, most severe first, then by position in the prompt.
List<Json> lintPrompt(String prompt) {
  if (prompt.trim().isEmpty) return [];

  final findings = <Json>[
    ..._tooShort(prompt),
    ..._matchAll(
      prompt,
      _vagueQuantifier,
      'PF002',
      'medium',
      (m) => '"$m" is a vague quantity. State an exact number or range.',
    ),
    ..._matchAll(
      prompt,
      _subjectiveQuality,
      'PF003',
      'medium',
      (m) => '"$m" is subjective. Define what it means in measurable terms.',
    ),
    ..._noOutputFormat(prompt),
    ..._noLength(prompt),
    ..._danglingReference(prompt),
    ..._manyQuestions(prompt),
    ..._noRoleOrAudience(prompt),
    ..._matchAll(
      prompt,
      _hedge,
      'PF009',
      'low',
      (m) =>
          '"$m" makes the instruction optional. State it as a requirement or remove it.',
    ),
    ..._conflictingLength(prompt),
    ..._matchAll(
      prompt,
      _timeSensitive,
      'PF011',
      'medium',
      (m) =>
          '"$m" depends on current information the model may not have. Give a date or the source data.',
    ).take(1),
    ..._matchAll(
      prompt,
      _placeholder,
      'PF012',
      'high',
      (m) => 'Unfilled placeholder "$m".',
    ),
  ];

  // Dart's List.sort is not stable, so the original index is the final tie-breaker
  // (the C# version uses LINQ's stable OrderBy).
  final indexed = findings.asMap().entries.toList()
    ..sort((a, b) {
      final bySeverity = _severityRank[b.value['severity']]!.compareTo(
        _severityRank[a.value['severity']]!,
      );
      if (bySeverity != 0) return bySeverity;
      final aStart = a.value['start'] as int? ?? 1 << 31;
      final bStart = b.value['start'] as int? ?? 1 << 31;
      if (aStart != bStart) return aStart.compareTo(bStart);
      return a.key.compareTo(b.key);
    });
  return indexed.map((e) => e.value).toList();
}

/// A 0-100 surface-quality indicator for display. It never gates a rewrite.
int clarityScore(List<Json> findings) {
  var penalty = 0;
  for (final f in findings) {
    penalty += switch (f['severity']) {
      'high' => 15,
      'medium' => 7,
      _ => 3,
    };
  }
  return (100 - penalty).clamp(0, 100);
}

Json _finding(
  String ruleId,
  String severity,
  String message, {
  String? excerpt,
  int? start,
  int? length,
}) => {
  'ruleId': ruleId,
  'severity': severity,
  'message': message,
  'excerpt': excerpt,
  'start': start,
  'length': length,
};

Iterable<Json> _tooShort(String prompt) sync* {
  final words = wordCount(prompt);
  if (words < 8) {
    yield _finding(
      'PF001',
      'high',
      'The prompt has $words word(s). Short prompts force the model to guess the goal, audience and format.',
    );
  }
}

Iterable<Json> _noOutputFormat(String prompt) sync* {
  if (!_outputFormat.hasMatch(prompt)) {
    yield _finding(
      'PF004',
      'medium',
      'No output format is specified (for example: bullet list, table, JSON, a code block, or an aspect ratio for images).',
    );
  }
}

Iterable<Json> _noLength(String prompt) sync* {
  if (!_lengthSpec.hasMatch(prompt) && !_lengthWord.hasMatch(prompt)) {
    yield _finding(
      'PF005',
      'low',
      'No length or size is given (for example: "under 200 words", "5 items", "15 seconds").',
    );
  }
}

Iterable<Json> _danglingReference(String prompt) sync* {
  // Only flag when the prompt does not appear to include the material
  // (a long body, a code block or a colon-introduced section).
  final includesMaterial =
      wordCount(prompt) > 60 ||
      prompt.contains('```') ||
      _introducedBlock.hasMatch(prompt);
  if (includesMaterial) return;

  final match =
      _danglingStart.firstMatch(prompt) ??
      _verbThenReference.firstMatch(prompt);
  if (match != null) {
    final text = match[0]!;
    yield _finding(
      'PF006',
      'high',
      'The prompt opens with "${text.trim()}", which refers to something the model cannot see. Include the material itself.',
      excerpt: text.trim(),
      start: match.start,
      length: text.length,
    );
  }
}

Iterable<Json> _manyQuestions(String prompt) sync* {
  final count = '?'.allMatches(prompt).length;
  if (count > 2) {
    yield _finding(
      'PF007',
      'low',
      'The prompt asks $count questions. Say whether all must be answered, and in what order or structure.',
    );
  }
}

Iterable<Json> _noRoleOrAudience(String prompt) sync* {
  if (!_roleOrAudience.hasMatch(prompt)) {
    yield _finding(
      'PF008',
      'low',
      'No role for the model or audience for the output is stated.',
    );
  }
}

Iterable<Json> _conflictingLength(String prompt) sync* {
  final brief = _briefWord.firstMatch(prompt);
  final detailed = _detailedWord.firstMatch(prompt);
  if (brief != null && detailed != null) {
    yield _finding(
      'PF010',
      'high',
      '"${brief[0]}" and "${detailed[0]}" pull in opposite directions. Decide which matters more, or give a word count.',
      excerpt: '${brief[0]} / ${detailed[0]}',
    );
  }
}

/// One finding per distinct (case-insensitive) match of [regex].
Iterable<Json> _matchAll(
  String prompt,
  RegExp regex,
  String ruleId,
  String severity,
  String Function(String match) message,
) sync* {
  final seen = <String>{};
  for (final m in regex.allMatches(prompt)) {
    final text = m[0]!;
    if (seen.add(text.toLowerCase())) {
      yield _finding(
        ruleId,
        severity,
        message(text),
        excerpt: text,
        start: m.start,
        length: text.length,
      );
    }
  }
}
