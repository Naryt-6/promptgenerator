/// A session as the server returns it, used by several tests.
Map<String, dynamic> sessionJson({
  String status = 'awaitingClarification',
  bool withRewrite = false,
}) => {
  'id': 'abc123',
  'title': 'Product launch post',
  'status': status,
  'originalPrompt': 'Write about our launch',
  'options': {
    'strictMode': false,
    'confidenceThreshold': 95,
    'targetModality': 'text',
    'allowExternalSources': false,
    'includeModelVariants': true,
    'lengthPreference': null,
  },
  'externalSourcePermission': 'notRequired',
  'lint': [
    {
      'ruleId': 'PF001',
      'severity': 'high',
      'message': 'Too short.',
      'excerpt': null,
      'start': null,
      'length': null,
    },
  ],
  'clarityScore': 85,
  'currentRound': {
    'number': 1,
    'analysis': {
      'title': 'Product launch post',
      'intentSummary': 'A launch announcement.',
      'detectedModality': 'text',
      'dimensions': [
        {
          'dimension': 'outputFormat',
          'status': 'missing',
          'note': 'No format.',
        },
        {
          'dimension': 'modalityParameters',
          'status': 'notApplicable',
          'note': '',
        },
      ],
      'issues': [
        {
          'category': 'missingConstraint',
          'severity': 'medium',
          'description': 'No audience.',
          'excerpt': null,
        },
      ],
      'questions': [
        {
          'id': 'r1q1',
          'question': 'Who is the audience?',
          'rationale': 'Sets tone.',
          'suggestedAnswers': ['Developers', 'Executives'],
          'required': true,
          'dimension': 'context',
        },
      ],
      'confidence': 60,
      'requiresExternalInformation': false,
      'externalInformationReason': null,
      'proposedAssumptions': [],
      'unresolvable': [],
    },
    'confidence': {
      'modelConfidence': 60,
      'rubricScore': 70,
      'effective': 60,
      'threshold': 95,
      'openQuestions': 1,
      'openRequiredQuestions': 1,
      'meetsThreshold': false,
    },
    'answers': [],
    'analysedAt': '2026-01-01T12:00:00+00:00',
    'answeredAt': null,
  },
  'openQuestions': [
    {
      'id': 'r1q1',
      'question': 'Who is the audience?',
      'rationale': 'Sets tone.',
      'suggestedAnswers': ['Developers', 'Executives'],
      'required': true,
      'dimension': 'context',
    },
  ],
  'rounds': [],
  'rewrite': withRewrite
      ? {
          'rewrittenPrompt': 'You are a technical writer.',
          'variants': [
            {
              'target': 'text',
              'label': 'Text-only LLM',
              'prompt': 'Text variant',
              'notes': 'Use as-is.',
            },
          ],
          'rationale': 'States role and format.',
          'assumptions': [
            {
              'statement': 'Readers are developers.',
              'material': true,
              'approvedByUser': true,
            },
          ],
          'suggestions': [
            {'category': 'outputValidation', 'suggestion': 'Add a checklist.'},
          ],
          'unresolvedItems': ['Declined: Tone?'],
          'sources': [],
          'engine': 'gemini-4-hydrogen',
          'generatedAt': '2026-01-01T12:00:00+00:00',
        }
      : null,
  'actions': {
    'canAnswer': !withRewrite,
    'canRewrite': withRewrite,
    'canProceedWithGaps': !withRewrite,
    'needsExternalSourceDecision': false,
    'requiresAssumptionApproval': false,
    'materialAssumptions': [],
    'blocker': withRewrite
        ? null
        : 'Confidence is 60% (threshold 95%). Answer the open questions.',
  },
  'createdAt': '2026-01-01T12:00:00+00:00',
  'updatedAt': '2026-01-01T12:00:00+00:00',
};
