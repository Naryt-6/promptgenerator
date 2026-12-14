import 'package:flutter/foundation.dart';

import '../models/models.dart';
import '../services/api_client.dart';
import '../services/refinement_backend.dart';

/// Draft answer for one clarifying question.
class AnswerDraft {
  /// Answer text typed or picked so far.
  String text = '';

  /// Whether the user chose not to answer.
  bool declined = false;
}

/// State for one refinement session screen.
class SessionController extends ChangeNotifier {
  /// Creates the controller, optionally with an already-loaded session.
  SessionController(this._api, {RefinementSession? initial})
    : _session = initial {
    if (initial != null) _resetDrafts();
  }

  final SessionRouter _api;
  RefinementSession? _session;
  bool _busy = false;
  ApiException? _error;

  /// Draft answers keyed by question id.
  final Map<String, AnswerDraft> drafts = {};

  /// Whether the user ticked "approve assumptions".
  bool acceptAssumptions = false;

  /// The session, once loaded.
  RefinementSession? get session => _session;

  /// Whether a request is in progress.
  bool get busy => _busy;

  /// The last error, if any.
  ApiException? get error => _error;

  /// Loads a session by id.
  Future<void> load(String id) => _run(() => _api.getSession(id));

  /// Sends the drafts; blank answers are sent as declined.
  Future<void> submitAnswers() {
    final answers = drafts.entries
        .map(
          (e) => ClarificationAnswer(
            questionId: e.key,
            answer: e.value.declined ? null : e.value.text.trim(),
            declined: e.value.declined || e.value.text.trim().isEmpty,
          ),
        )
        .toList();
    return _run(() => _api.submitAnswers(_session!.id, answers));
  }

  /// Records the user's decision on web research.
  Future<void> decideExternalSources(bool allow) => _run(
    () =>
        _api.submitAnswers(_session!.id, const [], allowExternalSources: allow),
  );

  /// Requests the rewrite; [force] proceeds below the threshold with gaps disclosed.
  Future<void> rewrite({bool force = false}) => _run(
    () => _api.rewrite(
      _session!.id,
      force: force,
      acceptAssumptions: acceptAssumptions,
    ),
  );

  /// Updates a draft answer.
  void setAnswer(String questionId, String text) {
    drafts[questionId]?.text = text;
    notifyListeners();
  }

  /// Marks a question as declined or not.
  void setDeclined(String questionId, bool declined) {
    drafts[questionId]?.declined = declined;
    notifyListeners();
  }

  /// Sets whether material assumptions are approved.
  void setAcceptAssumptions(bool value) {
    acceptAssumptions = value;
    notifyListeners();
  }

  /// Clears the error banner.
  void dismissError() {
    _error = null;
    notifyListeners();
  }

  Future<void> _run(Future<RefinementSession> Function() action) async {
    _busy = true;
    _error = null;
    notifyListeners();
    try {
      _session = await action();
      _resetDrafts();
    } on ApiException catch (e) {
      _error = e;
    } finally {
      _busy = false;
      notifyListeners();
    }
  }

  void _resetDrafts() {
    drafts
      ..clear()
      ..addEntries(
        _session!.openQuestions.map((q) => MapEntry(q.id, AnswerDraft())),
      );
    acceptAssumptions = false;
  }
}
