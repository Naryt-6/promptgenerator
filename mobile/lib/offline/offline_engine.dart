// On-device port of the server's rule-based engine
// (server/src/PromptForge.Core/Offline/OfflinePromptIntelligence.cs).
//
// It looks for signals of each prompt dimension (objective, role, audience, inputs, constraints,
// format, success criteria, media parameters) and asks a question for every one that is missing.
// It is far less capable than the Gemini engine on the server, but it works with no network at all,
// so the mobile app can still diagnose and restructure prompts when offline.

import 'prompt_linter.dart';

/// Engine name recorded on rewrites produced on the device.
const offlineEngineName = 'on-device-heuristic';

RegExp _re(String pattern) =>
    RegExp(pattern, caseSensitive: false, unicode: true);

class _Probe {
  const _Probe(
    this.dimension,
    this.signal,
    this.question,
    this.rationale,
    this.suggestions, {
    required this.required,
  });

  final String dimension;
  final RegExp signal;
  final String question;
  final String rationale;
  final List<String> suggestions;
  final bool required;
}

final _probes = <_Probe>[
  _Probe(
    'objective',
    _re(
      r'\b(write|create|generate|draft|summari[sz]e|explain|list|design|build|translate|analy[sz]e|compare|rewrite|produce|make|plan|outline|classify|extract|answer|review|refactor|fix|implement|compose|describe)\b',
    ),
    'What exact outcome do you want the model to produce?',
    'Without a concrete deliverable the model has to guess what success looks like.',
    const [],
    required: true,
  ),
  _Probe(
    'role',
    _re(
      r'\b(you are|act as|acting as|as an? (expert|senior|professional|\w+ (engineer|writer|teacher|analyst|designer|developer|editor|lawyer|doctor|marketer)))\b',
    ),
    'What role or expertise should the model adopt?',
    'A defined role sets vocabulary, depth and the standard the output is held to.',
    const [
      'Subject-matter expert',
      'Senior software engineer',
      'Copywriter',
      'Teacher',
    ],
    required: false,
  ),
  _Probe(
    'context',
    _re(
      r'\b(audience|for (beginners|experts|developers|students|children|kids|executives|customers|readers|users|engineers|managers|my team|a \w+)|readers?|context|background|used (in|for))\b',
    ),
    'Who is the output for, and in what situation will it be used?',
    'Audience and context determine tone, terminology and level of detail.',
    const ['Beginners', 'Domain experts', 'Executives', 'General public'],
    required: true,
  ),
  _Probe(
    'inputs',
    _re(
      r'(\bbased on\b|\bgiven\b|\bfrom (the|this|my)\b|\busing (the|this|my)\b|\battached\b|\bbelow\b|\bfollowing (text|data|code)\b|```|\binput\b|\bgeneral knowledge\b|\bnone\b)',
    ),
    'What source material, data or examples will the model be given?',
    'If the model must work from specific material, the prompt has to include or describe it.',
    const [
      'None - general knowledge only',
      'Text I will paste',
      'A file or dataset',
    ],
    required: false,
  ),
  _Probe(
    'constraints',
    _re(
      r"\b(must|must not|do not|don't|avoid|only|never|always|without|no more than|at least|at most|limit|exclude|include|tone|style)\b",
    ),
    'What must the output include or avoid (scope, tone, rules)?',
    'Unstated constraints are the most common cause of off-target output.',
    const [],
    required: true,
  ),
  _Probe(
    'outputFormat',
    _re(
      r'\b(list|bullet|table|json|yaml|csv|markdown|paragraphs?|essay|outline|code block|format|sections?|headings?|\d+\s*(words?|sentences?|items?|lines?|seconds?)|aspect ratio|resolution)\b',
    ),
    'What format and length should the output have?',
    'Format and length decide how the output can be used without rework.',
    const ['Bullet list', 'Short paragraphs', 'Table', 'JSON', 'Code block'],
    required: true,
  ),
  _Probe(
    'successCriteria',
    _re(
      r'\b(success|criteria|should (be able|allow|let)|so that|in order to|measured|accurate|correct(ness)?|passes?|evaluate|judge|quality bar|acceptance)\b',
    ),
    'How will you judge whether the output is correct or good enough?',
    'Explicit success criteria let the model self-check before answering.',
    const [],
    required: false,
  ),
];

final _mediaParam = _re(
  r'\b(style|photorealistic|illustration|cinematic|lighting|aspect ratio|\d+:\d+|resolution|\d+\s?x\s?\d+|\d+\s*(seconds?|secs?|fps)|voice|tempo|bpm|genre|camera|shot|palette)\b',
);
final _image = _re(
  r'\b(image|picture|photo|illustration|logo|poster|drawing|painting|render|icon|wallpaper)\b',
);
final _video = _re(r'\b(video|clip|animation|footage|trailer|scene|film)\b');
final _audio = _re(
  r'\b(audio|song|music|melody|voice ?over|podcast|sound effect|jingle|narration)\b',
);
final _code = _re(
  r'\b(code|function|class|script|api|bug|refactor|python|c#|java(script)?|typescript|sql|flutter|dart|algorithm|unit tests?)\b',
);

const _mediaQuestion =
    'What style, composition, resolution/aspect ratio or duration should the media have?';

/// The same dimension weights as the server's ConfidenceCalculator.
const dimensionWeights = {
  'objective': 20,
  'constraints': 15,
  'outputFormat': 15,
  'successCriteria': 15,
  'role': 10,
  'context': 10,
  'inputs': 10,
  'modalityParameters': 5,
};

/// One answered (or declined) question from an earlier round.
class AnsweredQuestion {
  /// Creates a history entry.
  const AnsweredQuestion(this.question, this.answer, {required this.declined});

  /// The question text exactly as it was asked.
  final String question;

  /// The user's answer, or null when declined.
  final String? answer;

  /// True when the user skipped or declined the question.
  final bool declined;
}

/// Weighted score (0-100) of how completely the dimensions are specified.
/// A dimension that was not reported counts as missing, never as satisfied.
int rubricScore(List<Json> dimensions) {
  var earned = 0.0;
  var possible = 0.0;
  dimensionWeights.forEach((dimension, weight) {
    final status =
        dimensions.firstWhere(
              (d) => d['dimension'] == dimension,
              orElse: () => const {'status': 'missing'},
            )['status']
            as String;
    if (status == 'notApplicable') return;
    possible += weight;
    earned +=
        weight *
        switch (status) {
          'clear' => 1.0,
          'partial' => 0.5,
          _ => 0.0,
        };
  });
  // Math.Round(..., AwayFromZero) for positive values is floor(x + 0.5).
  return possible == 0 ? 0 : (earned / possible * 100 + 0.5).floor();
}

/// Diagnoses [prompt] given earlier answers, returning a PromptAnalysis-shaped map.
Json analyzePrompt({
  required String prompt,
  required Json options,
  required List<Json> lint,
  required List<AnsweredQuestion> history,
}) {
  final corpus =
      '$prompt\n${history.where((h) => !h.declined).map((h) => h.answer ?? '').join('\n')}';
  final answered = history
      .where((h) => !h.declined)
      .map((h) => h.question)
      .toSet();
  final asked = history.map((h) => h.question).toSet();
  final requested = options['targetModality'] as String? ?? 'unknown';
  final modality = requested != 'unknown' ? requested : _detectModality(corpus);

  final dimensions = <Json>[];
  final questions = <Json>[];

  for (final probe in _probes) {
    final clear =
        answered.contains(probe.question) || probe.signal.hasMatch(corpus);
    dimensions.add({
      'dimension': probe.dimension,
      'status': clear ? 'clear' : 'missing',
      'note': clear ? 'Stated in the prompt or answers.' : 'Not stated.',
    });
    if (!clear && !asked.contains(probe.question)) {
      questions.add({
        'id': '',
        'question': probe.question,
        'rationale': probe.rationale,
        'suggestedAnswers': probe.suggestions,
        'required': probe.required,
        'dimension': probe.dimension,
      });
    }
  }

  final media =
      modality == 'image' || modality == 'audio' || modality == 'video';
  final mediaClear = _mediaParam.hasMatch(corpus);
  dimensions.add({
    'dimension': 'modalityParameters',
    'status': !media
        ? 'notApplicable'
        : mediaClear
        ? 'clear'
        : 'missing',
    'note': media
        ? 'Style, composition, duration or resolution.'
        : 'Not a media-generation prompt.',
  });
  if (media && !mediaClear && !asked.contains(_mediaQuestion)) {
    questions.add({
      'id': '',
      'question': _mediaQuestion,
      'rationale': 'Generative media models default to generic choices when these are missing.',
      'suggestedAnswers': const [
        'Photorealistic, 16:9',
        'Flat illustration, 1:1',
        '15-second clip',
      ],
      'required': true,
      'dimension': 'modalityParameters',
    });
  }

  final lintPenalty = lint.where((l) => l['severity'] == 'high').length * 5;
  final rubric = rubricScore(dimensions);
  final timeSensitive = lint.any((l) => l['ruleId'] == 'PF011');

  return {
    'title': _truncate(_firstSentence(prompt), 60),
    'intentSummary':
        'The user wants: ${_truncate(_firstSentence(prompt), 160)}',
    'detectedModality': modality,
    'dimensions': dimensions,
    'issues': [
      for (final l in lint)
        {
          'category': switch (l['ruleId']) {
            'PF002' || 'PF003' || 'PF009' => 'ambiguity',
            'PF006' || 'PF012' => 'misinterpretationRisk',
            'PF010' => 'conflictingRequirements',
            'PF011' => 'externalDependency',
            _ => 'missingConstraint',
          },
          'severity': l['severity'],
          'description': l['message'],
          'excerpt': l['excerpt'],
        },
    ],
    'questions': questions,
    'confidence': (rubric - lintPenalty + (questions.isEmpty ? 5 : 0)).clamp(
      0,
      100,
    ),
    'requiresExternalInformation': timeSensitive,
    'externalInformationReason': timeSensitive
        ? 'The prompt refers to current or recent information.'
        : null,
    'proposedAssumptions': [
      for (final q in questions.where((q) => q['required'] == true))
        {
          'statement':
              'Leave "${_pascal(q['dimension'] as String)}" to the executing model\'s judgement.',
          'material':
              q['dimension'] == 'objective' || q['dimension'] == 'outputFormat',
        },
    ],
    'unresolvable': [
      for (final h in history.where((h) => h.declined))
        'Declined: ${h.question}',
    ],
  };
}

/// Builds a structured rewrite from the original prompt and the clarified answers.
Json rewritePrompt({
  required String prompt,
  required Json options,
  required Json analysis,
  required List<AnsweredQuestion> history,
  required List<String> unresolved,
  required List<Json> approvedAssumptions,
}) {
  final answers = history.where((h) => !h.declined).toList();
  String? answerFor(String dimension) {
    for (final a in answers) {
      if (_probes.any(
        (p) => p.dimension == dimension && p.question == a.question,
      )) {
        return a.answer;
      }
    }
    return null;
  }

  final role = answerFor('role') ?? 'Expert in the subject of the task';
  final details = answers
      .where((a) => (a.answer ?? '').trim().isNotEmpty)
      .toList();
  final b = StringBuffer()
    ..writeln('Role: ${_trimEndDots(role.trim())}.')
    ..writeln()
    ..writeln('Task:')
    ..writeln(prompt.trim())
    ..writeln();
  if (details.isNotEmpty) {
    b.writeln('Requirements:');
    for (final a in details) {
      b.writeln('- ${_label(a.question)}: ${a.answer!.trim()}');
    }
    b.writeln();
  }
  b
    ..writeln('Output:')
    ..writeln(
      '- Format: ${answerFor('outputFormat') ?? 'the structure best suited to the task, with headings where they aid scanning'}.',
    )
    ..writeln(
      '- Length: ${options['lengthPreference'] ?? 'concise but complete'}.',
    )
    ..writeln(
      '- If any requirement cannot be met, say which one and why instead of guessing.',
    );

  final main = b.toString().trimRight();
  final modality = analysis['detectedModality'] as String?;
  final variants = <Json>[
    {
      'target': 'text',
      'label': 'Text-only LLM',
      'prompt': main,
      'notes': 'Use as-is with any chat model.',
    },
    {
      'target': 'multimodal',
      'label': 'Multimodal LLM',
      'prompt':
          '$main\n\nAttached media: describe each attachment and state how it relates to the task before answering.',
      'notes': 'Attach images, audio or video after the text.',
    },
    if (modality == 'image' || modality == 'audio' || modality == 'video')
      {
        'target': modality,
        'label': 'Generative media model',
        'prompt': [
          prompt.trim(),
          ...details.map((d) => d.answer!.trim()),
        ].join(', '),
        'notes': 'Media generators work best with comma-separated descriptors rather than instructions.',
      },
  ];

  return {
    'rewrittenPrompt': main,
    'variants': variants,
    'rationale': 'The rewrite states the model\'s role, restates the task, lists every clarified requirement, and fixes the output format and length so the model does not have to guess them.',
    'assumptions': [
      for (final a in approvedAssumptions)
        {
          'statement': a['statement'],
          'material': a['material'],
          'approvedByUser': true,
        },
    ],
    'suggestions': const [
      {
        'category': 'increaseSpecificity',
        'suggestion': 'Add one example of the output you consider ideal.',
      },
      {
        'category': 'outputValidation',
        'suggestion': 'Ask the model to check its answer against the requirements list before replying.',
      },
      {
        'category': 'modelAdaptation',
        'suggestion': 'This result came from the on-device engine. Re-run it online for model-quality analysis and rewriting.',
      },
    ],
    'unresolvedItems': unresolved,
    'sources': const <Json>[],
  };
}

String _detectModality(String text) {
  if (_image.hasMatch(text)) return 'image';
  if (_video.hasMatch(text)) return 'video';
  if (_audio.hasMatch(text)) return 'audio';
  if (_code.hasMatch(text)) return 'code';
  return 'text';
}

String _label(String question) {
  if (question.startsWith('What role')) return 'Role';
  if (question.startsWith('Who is the output')) return 'Audience and context';
  if (question.startsWith('What source')) return 'Inputs';
  if (question.startsWith('What must')) return 'Constraints';
  if (question.startsWith('What format')) return 'Format and length';
  if (question.startsWith('How will you judge')) return 'Success criteria';
  if (question.startsWith('What exact outcome')) return 'Objective';
  return question.replaceAll(RegExp(r'\?+$'), '');
}

String _firstSentence(String text) {
  final line = text.trim().replaceAll(RegExp(r'\r\n|\r|\n'), ' ');
  final end = line.indexOf(RegExp(r'[.?!]'));
  return end > 0 ? line.substring(0, end) : line;
}

String _truncate(String text, int max) =>
    text.length <= max ? text : '${text.substring(0, max - 3).trimRight()}...';

String _trimEndDots(String text) => text.replaceAll(RegExp(r'\.+$'), '');

/// camelCase dimension id to the PascalCase name the server uses in messages.
String _pascal(String id) => id[0].toUpperCase() + id.substring(1);
