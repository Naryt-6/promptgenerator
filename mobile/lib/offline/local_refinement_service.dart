// On-device version of the refinement workflow, used when the server cannot be reached
// (or when the user chooses offline mode). It mirrors the server's RefinementService
// (server/src/PromptForge.Core/Services/RefinementService.cs): the same confidence gate,
// the same strict-mode rules, the same disclosure of declined questions, the same error codes.
//
// Sessions are kept as JSON maps in the same shape the API returns, so the screens render
// local and server sessions with identical code.

import 'dart:convert';
import 'dart:math';

import 'package:shared_preferences/shared_preferences.dart';

import '../models/models.dart';
import '../services/api_client.dart';
import '../services/refinement_backend.dart';
import 'offline_engine.dart';
import 'prompt_linter.dart';

/// Ids of sessions created on the device start with this prefix, so they are never sent to the server.
const localSessionPrefix = 'local-';

/// Same limits as the server.
const maxClarificationRounds = 6;

/// Maximum questions asked in one round (same as the server).
const maxQuestionsPerRound = 8;

/// Longest accepted answer, in characters (same as the server).
const maxAnswerLength = 4000;

/// Keeps on-device sessions in SharedPreferences (app-private storage on every platform).
class LocalSessionStore {
  /// Creates a store for one account. Each account's sessions live under their own key,
  /// so a second person signing in on the same device does not see the first person's prompts.
  LocalSessionStore(this._prefs, String accountId)
    : _key = 'pf.local.sessions.$accountId';

  final SharedPreferences _prefs;
  final String _key;

  /// Older sessions beyond this count are dropped to bound storage use.
  static const maxSessions = 100;

  Map<String, Json> _readAll() {
    final raw = _prefs.getString(_key);
    if (raw == null) return {};
    try {
      return (jsonDecode(raw) as Map<String, dynamic>).map(
        (k, v) => MapEntry(k, v as Json),
      );
    } on FormatException {
      return {};
    }
  }

  Future<void> _writeAll(Map<String, Json> sessions) async {
    if (sessions.length > maxSessions) {
      final sorted = sessions.values.toList()
        ..sort(
          (a, b) =>
              (b['updatedAt'] as String).compareTo(a['updatedAt'] as String),
        );
      sessions = {for (final s in sorted.take(maxSessions)) s['id']: s};
    }
    await _prefs.setString(_key, jsonEncode(sessions));
  }

  /// Returns the session or null.
  Json? get(String id) => _readAll()[id];

  /// All sessions, most recently updated first.
  List<Json> list() => _readAll().values.toList()
    ..sort(
      (a, b) => (b['updatedAt'] as String).compareTo(a['updatedAt'] as String),
    );

  /// Inserts or replaces a session.
  Future<void> save(Json session) async {
    final all = _readAll()..[session['id'] as String] = session;
    await _writeAll(all);
  }

  /// Removes a session; returns false when it did not exist.
  Future<bool> delete(String id) async {
    final all = _readAll();
    if (all.remove(id) == null) return false;
    await _writeAll(all);
    return true;
  }

  /// Deletes every on-device session for this account.
  Future<void> clear() => _prefs.remove(_key);
}

/// Runs the whole refinement workflow on the device.
class LocalRefinementService implements RefinementBackend {
  /// Creates the service. [clock] is injectable for tests.
  LocalRefinementService(this._store, {DateTime Function()? clock})
    : _clock = clock ?? DateTime.now;

  final LocalSessionStore _store;
  final DateTime Function() _clock;
  final _random = Random.secure();

  @override
  bool get isLocal => true;

  /// Deletes every on-device session for the current account.
  Future<void> clearAll() => _store.clear();

  String _now() => _clock().toUtc().toIso8601String();

  @override
  Future<LintResult> lint(String prompt) async {
    final findings = lintPrompt(_clip(prompt));
    return LintResult.fromJson({
      'findings': findings,
      'clarityScore': clarityScore(findings),
      'wordCount': wordCount(prompt),
    });
  }

  @override
  Future<List<SessionSummary>> listSessions({int limit = 50}) async => _store
      .list()
      .take(limit)
      .map(
        (s) => SessionSummary.fromJson({
          'id': s['id'],
          'title': s['title'],
          'status': s['status'],
          'strictMode': (s['options'] as Json)['strictMode'] ?? false,
          'confidence': _currentRound(s)?['confidence']?['effective'],
          'createdAt': s['createdAt'],
          'updatedAt': s['updatedAt'],
        }),
      )
      .toList();

  @override
  Future<RefinementSession> getSession(String id) async =>
      RefinementSession.fromJson(_view(_load(id)));

  @override
  Future<RefinementSession> createSession(
    String prompt,
    RefinementOptions options,
  ) async {
    if (prompt.trim().isEmpty) {
      throw _validation('Enter a prompt to analyse.');
    }
    if (prompt.length > maxPromptLength) {
      throw _validation('The prompt is longer than 20,000 characters.');
    }

    final opts = _normalise(options.toJson());
    final now = _now();
    final session = <String, dynamic>{
      'id': '$localSessionPrefix${_newId()}',
      'title': '',
      'originalPrompt': prompt.trim(),
      'options': opts,
      'status': 'awaitingClarification',
      'externalSourcePermission': 'notRequired',
      'lint': lintPrompt(prompt),
      'rounds': <Json>[],
      'rewrite': null,
      'createdAt': now,
      'updatedAt': now,
    };
    _analyse(session);
    final title = (_latestAnalysis(session)?['title'] as String?)?.trim();
    final raw = (title == null || title.isEmpty)
        ? session['originalPrompt'] as String
        : title;
    session['title'] = raw.length <= 80
        ? raw
        : '${raw.substring(0, 77).trimRight()}...';
    await _store.save(session);
    return RefinementSession.fromJson(_view(session));
  }

  @override
  Future<RefinementSession> submitAnswers(
    String id,
    List<ClarificationAnswer> answers, {
    bool? allowExternalSources,
  }) async {
    final session = _load(id);
    final round = _currentRound(session);
    if (round == null) {
      throw _validation('The session has no analysis to answer.');
    }
    if (session['status'] == 'completed') {
      throw _validation(
        'The session already has a rewrite. Start a new session to refine further.',
      );
    }

    final questions = round['answeredAt'] == null
        ? _list(round['analysis']['questions'])
        : <Json>[];
    final known = questions.map((q) => q['id']).toSet();
    final unknown = answers
        .where((a) => !known.contains(a.questionId))
        .map((a) => a.questionId)
        .toList();
    if (unknown.isNotEmpty) {
      throw _validation(
        'Answers refer to questions that are not open in this round.',
        unknown,
      );
    }
    final ids = answers.map((a) => a.questionId).toList();
    if (ids.toSet().length != ids.length) {
      throw _validation('Each question can be answered once per round.');
    }
    final tooLong = answers
        .where((a) => (a.answer?.length ?? 0) > maxAnswerLength)
        .map((a) => a.questionId)
        .toList();
    if (tooLong.isNotEmpty) {
      throw _validation('Answers must be at most 4,000 characters.', tooLong);
    }

    bool isExplicit(ClarificationAnswer a) =>
        !a.declined && (a.answer ?? '').trim().isNotEmpty;

    final strict = session['options']['strictMode'] == true;
    if (strict) {
      final missing = questions
          .where(
            (q) =>
                !answers.any((a) => a.questionId == q['id'] && isExplicit(a)),
          )
          .map((q) => q['id'] as String)
          .toList();
      if (missing.isNotEmpty) {
        throw ApiException(
          status: 400,
          title: 'Answers incomplete',
          detail: 'Strict mode requires an explicit answer to every question.',
          code: 'clarification_incomplete',
          items: missing,
        );
      }
    }

    // On the device external sources can never be used, so any decision resolves to "denied".
    if (allowExternalSources != null &&
        session['externalSourcePermission'] == 'pending') {
      session['externalSourcePermission'] = 'denied';
    }

    final hasNewInformation = answers.any(isExplicit);
    if (questions.isNotEmpty) {
      // Questions the user skipped are recorded as declined so they are disclosed, never guessed.
      round['answers'] = [
        for (final q in questions)
          () {
            final a = answers.where((a) => a.questionId == q['id']).firstOrNull;
            return a == null
                ? {'questionId': q['id'], 'answer': null, 'declined': true}
                : {
                    'questionId': a.questionId,
                    'answer': a.answer?.trim(),
                    'declined': a.declined,
                  };
          }(),
      ];
      round['answeredAt'] = _now();
    }

    if (hasNewInformation &&
        _list(session['rounds']).length < maxClarificationRounds) {
      _analyse(session);
    } else {
      // Nothing new to analyse: close the round without raising confidence.
      final analysis = Json.of(round['analysis'] as Json)
        ..['questions'] = <Json>[];
      final confidence = _evaluate(analysis, session['options'] as Json);
      final meets =
          confidence['meetsThreshold'] == true &&
          _declinedQuestions(session).isEmpty;
      session['status'] = meets ? 'readyToRewrite' : 'awaitingClarification';
    }

    session['updatedAt'] = _now();
    await _store.save(session);
    return RefinementSession.fromJson(_view(session));
  }

  @override
  Future<RefinementSession> rewrite(
    String id, {
    bool force = false,
    bool acceptAssumptions = false,
  }) async {
    final session = _load(id);
    final analysis = _latestAnalysis(session);
    if (analysis == null) {
      throw _validation('The session has not been analysed.');
    }

    final unresolved = _collectUnresolved(session);
    final strict = session['options']['strictMode'] == true;
    final awaiting = session['status'] == 'awaitingClarification';
    final approved = <Json>[];

    if (awaiting) {
      if (strict) {
        throw ApiException(
          status: 409,
          title: 'Clarification required',
          detail: 'Strict mode: the prompt cannot be rewritten until every question is answered explicitly.',
          code: 'clarification_required',
          items: unresolved,
        );
      }
      if (!force) {
        final c = _currentRound(session)!['confidence'] as Json;
        throw ApiException(
          status: 409,
          title: 'Clarification required',
          detail:
              'Confidence is ${c['effective']}% (threshold ${session['options']['confidenceThreshold']}%). '
              'Answer the open questions, or proceed explicitly with the gaps disclosed.',
          code: 'clarification_required',
          items: unresolved,
        );
      }
    }

    if (!strict) {
      final proposed = _list(analysis['proposedAssumptions']);
      final material = proposed.where((a) => a['material'] == true).toList();
      if (material.isNotEmpty && awaiting && !acceptAssumptions) {
        throw ApiException(
          status: 409,
          title: 'Assumption approval required',
          detail: 'Proceeding requires assumptions that would materially affect the result. Approve them or answer the open questions.',
          code: 'assumption_approval_required',
          items: material.map((a) => a['statement'] as String).toList(),
        );
      }
      if (awaiting || acceptAssumptions) approved.addAll(proposed);
    }

    final result = rewritePrompt(
      prompt: session['originalPrompt'] as String,
      options: session['options'] as Json,
      analysis: analysis,
      history: _history(session),
      unresolved: unresolved,
      approvedAssumptions: approved,
    );

    final disclosed = <String>[...unresolved];
    if (analysis['requiresExternalInformation'] == true) {
      disclosed.add(
        'Created offline: external sources could not be consulted, so time-sensitive facts were not verified.',
      );
    }

    session['rewrite'] = {
      ...result,
      'variants': session['options']['includeModelVariants'] == false
          ? <Json>[]
          : result['variants'],
      'unresolvedItems': disclosed,
      'engine': offlineEngineName,
      'generatedAt': _now(),
    };
    session['status'] = 'completed';
    session['updatedAt'] = _now();
    await _store.save(session);
    return RefinementSession.fromJson(_view(session));
  }

  @override
  Future<void> deleteSession(String id) async {
    if (!await _store.delete(id)) throw _notFound(id);
  }

  // ---- Workflow internals (same rules as RefinementService.cs) ----

  void _analyse(Json session) {
    final rounds = _list(session['rounds']);
    final number = rounds.length + 1;
    final options = session['options'] as Json;
    final raw = analyzePrompt(
      prompt: session['originalPrompt'] as String,
      options: options,
      lint: _list(session['lint']),
      history: _history(session),
    );

    // Round-scoped question ids; strict mode makes every question required and drops assumptions.
    final strict = options['strictMode'] == true;
    final questions = _list(raw['questions'])
        .take(maxQuestionsPerRound)
        .toList();
    for (var i = 0; i < questions.length; i++) {
      questions[i] = {
        ...questions[i],
        'id': 'r${number}q${i + 1}',
        'required': strict || questions[i]['required'] == true,
      };
    }
    final analysis = {
      ...raw,
      'questions': questions,
      if (strict) 'proposedAssumptions': <Json>[],
    };
    final confidence = _evaluate(analysis, options);

    rounds.add({
      'number': number,
      'analysis': analysis,
      'confidence': confidence,
      'answers': <Json>[],
      'analysedAt': _now(),
      'answeredAt': null,
    });
    session['rounds'] = rounds;

    // External sources are unavailable offline: record the gap instead of asking for permission
    // to use something that cannot be used.
    if (analysis['requiresExternalInformation'] == true &&
        session['externalSourcePermission'] == 'notRequired') {
      session['externalSourcePermission'] = 'denied';
    }

    session['status'] = confidence['meetsThreshold'] == true
        ? 'readyToRewrite'
        : 'awaitingClarification';
  }

  /// The confidence gate: min(model, rubric), capped below the threshold while questions are open.
  Json _evaluate(Json analysis, Json options) {
    final threshold = (options['confidenceThreshold'] as int? ?? 95).clamp(
      70,
      100,
    );
    final model = (analysis['confidence'] as int? ?? 0).clamp(0, 100);
    final rubric = rubricScore(_list(analysis['dimensions']));
    final questions = _list(analysis['questions']);
    final openRequired = questions.where((q) => q['required'] == true).length;

    var effective = min(model, rubric);
    if (openRequired > 0) effective = min(effective, threshold - 1);
    if (options['strictMode'] == true && questions.isNotEmpty) {
      effective = min(effective, threshold - 1);
    }

    return {
      'modelConfidence': model,
      'rubricScore': rubric,
      'effective': max(effective, 0),
      'threshold': threshold,
      'openQuestions': questions.length,
      'openRequiredQuestions': openRequired,
      'meetsThreshold': effective >= threshold,
    };
  }

  List<AnsweredQuestion> _history(Json session) => [
    for (final r in _list(
      session['rounds'],
    ).where((r) => r['answeredAt'] != null))
      for (final q in _list(r['analysis']['questions']))
        () {
          final a = _list(r['answers'])
              .where((a) => a['questionId'] == q['id'])
              .firstOrNull;
          final explicit =
              a != null &&
              a['declined'] != true &&
              (a['answer'] as String? ?? '').trim().isNotEmpty;
          return AnsweredQuestion(
            q['question'] as String,
            a?['answer'] as String?,
            declined: !explicit,
          );
        }(),
  ];

  List<Json> _openQuestions(Json session) {
    final round = _currentRound(session);
    return round != null && round['answeredAt'] == null
        ? _list(round['analysis']['questions'])
        : [];
  }

  List<Json> _declinedQuestions(Json session) => [
    for (final r in _list(
      session['rounds'],
    ).where((r) => r['answeredAt'] != null))
      for (final q in _list(r['analysis']['questions']))
        if (!_list(r['answers']).any(
          (a) =>
              a['questionId'] == q['id'] &&
              a['declined'] != true &&
              (a['answer'] as String? ?? '').trim().isNotEmpty,
        ))
          q,
  ];

  List<String> _collectUnresolved(Json session) {
    final analysis = _latestAnalysis(session);
    final items = <String>[
      for (final q in _openQuestions(session)) 'Unanswered: ${q['question']}',
      for (final q in _declinedQuestions(session)) 'Declined: ${q['question']}',
      ...(analysis?['unresolvable'] as List<dynamic>? ?? const [])
          .cast<String>(),
      for (final d in _list(analysis?['dimensions']))
        if (d['status'] == 'missing')
          'Not specified (${d['dimension'][0].toUpperCase()}${(d['dimension'] as String).substring(1)}): ${d['note']}',
    ];
    final seen = <String>{};
    return items.where((i) => seen.add(i.toLowerCase())).toList();
  }

  /// The API's SessionView shape: the aggregate plus derived fields.
  Json _view(Json session) => {
    ...session,
    'clarityScore': clarityScore(_list(session['lint'])),
    'currentRound': _currentRound(session),
    'openQuestions': _openQuestions(session),
    'actions': _actions(session),
  };

  /// Port of SessionActions.For: what the user may do next.
  Json _actions(Json session) {
    final analysis = _latestAnalysis(session);
    final pendingExternal = session['externalSourcePermission'] == 'pending';
    final open = _openQuestions(session);
    final completed = session['status'] == 'completed';
    final ready = session['status'] == 'readyToRewrite';
    final strict = session['options']['strictMode'] == true;
    final material = [
      for (final a in _list(analysis?['proposedAssumptions']))
        if (a['material'] == true) a['statement'] as String,
    ];
    final canProceed =
        !strict && !ready && !completed && !pendingExternal && analysis != null;

    String? blocker;
    if (pendingExternal) {
      blocker = 'Decide whether up-to-date external sources may be used.';
    } else if (!ready && !completed) {
      final c = _currentRound(session)?['confidence'] as Json?;
      blocker = strict
          ? 'Strict mode: answer every question explicitly before the prompt can be rewritten.'
          : open.isNotEmpty
          ? 'Confidence is ${c?['effective']}% (threshold ${c?['threshold']}%). Answer the open questions.'
          : 'Confidence is ${c?['effective']}% (threshold ${c?['threshold']}%) and some questions were declined. You can proceed with the gaps disclosed.';
    }

    return {
      'canAnswer': !completed && open.isNotEmpty,
      'canRewrite': (ready || completed) && !pendingExternal,
      'canProceedWithGaps': canProceed,
      'needsExternalSourceDecision': pendingExternal,
      'requiresAssumptionApproval': canProceed && material.isNotEmpty,
      'materialAssumptions': canProceed ? material : <String>[],
      'blocker': blocker,
    };
  }

  // ---- Helpers ----

  Json _load(String id) => _store.get(id) ?? (throw _notFound(id));

  Json? _currentRound(Json session) {
    final rounds = _list(session['rounds']);
    return rounds.isEmpty ? null : rounds.last;
  }

  Json? _latestAnalysis(Json session) =>
      _currentRound(session)?['analysis'] as Json?;

  Json _normalise(Json options) => {
    ...options,
    'confidenceThreshold': (options['confidenceThreshold'] as int? ?? 95).clamp(
      70,
      100,
    ),
    'lengthPreference':
        (options['lengthPreference'] as String?)?.trim().isEmpty ?? true
        ? null
        : (options['lengthPreference'] as String).trim(),
  };

  String _newId() => List.generate(
    16,
    (_) => _random.nextInt(256).toRadixString(16).padLeft(2, '0'),
  ).join();

  static String _clip(String s) =>
      s.length > maxPromptLength ? s.substring(0, maxPromptLength) : s;

  static List<Json> _list(Object? value) =>
      (value as List<dynamic>? ?? const []).cast<Json>().toList();

  static ApiException _validation(String detail, [List<String>? items]) =>
      ApiException(
        status: 400,
        title: 'Invalid prompt',
        detail: detail,
        code: 'validation_failed',
        items: items ?? const [],
      );

  static ApiException _notFound(String id) => ApiException(
    status: 404,
    title: 'Session not found',
    detail: "Session '$id' was not found.",
    code: 'session_not_found',
  );
}
