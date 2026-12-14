// Decides, per call, whether the server or the on-device engine handles a request, and keeps a
// private cache of server data so history stays readable without a connection.

import 'dart:convert';

import 'package:shared_preferences/shared_preferences.dart';

import '../models/models.dart';
import '../offline/local_refinement_service.dart';
import 'api_client.dart';

/// Operations both the REST API client and the on-device service support.
abstract interface class RefinementBackend {
  /// True for the on-device implementation.
  bool get isLocal;

  /// Instant rule-based checks (no model call).
  Future<LintResult> lint(String prompt);

  /// The account's sessions, most recent first.
  Future<List<SessionSummary>> listSessions({int limit = 50});

  /// One session with everything the screens need.
  Future<RefinementSession> getSession(String id);

  /// Lints and analyses a new prompt.
  Future<RefinementSession> createSession(
    String prompt,
    RefinementOptions options,
  );

  /// Records answers for the current round and re-analyses.
  Future<RefinementSession> submitAnswers(
    String id,
    List<ClarificationAnswer> answers, {
    bool? allowExternalSources,
  });

  /// Produces the rewritten prompt once the gate allows it.
  Future<RefinementSession> rewrite(
    String id, {
    bool force = false,
    bool acceptAssumptions = false,
  });

  /// Deletes a session.
  Future<void> deleteSession(String id);
}

/// How the app chooses between the server and the device.
enum ConnectionMode {
  /// Use the server; fall back to the device when the server cannot be reached.
  auto,

  /// Server only. Calls fail when offline.
  online,

  /// Device only. Nothing is sent to the server.
  offline,
}

/// Saved copies of server data, per account, for read-only use while offline.
class RemoteCache {
  /// Creates the cache for one account.
  RemoteCache(this._prefs, String accountId)
    : _listKey = 'pf.cache.list.$accountId',
      _sessionsKey = 'pf.cache.sessions.$accountId';

  final SharedPreferences _prefs;
  final String _listKey;
  final String _sessionsKey;

  /// Only the most recently opened sessions are kept.
  static const maxSessions = 30;

  /// Stores the latest history list.
  Future<void> saveList(List<Map<String, dynamic>> items) =>
      _prefs.setString(_listKey, jsonEncode(items));

  /// The last history list fetched from the server, or an empty list.
  List<SessionSummary> list() {
    final raw = _prefs.getString(_listKey);
    if (raw == null) return [];
    return (jsonDecode(raw) as List<dynamic>)
        .map((e) => SessionSummary.fromJson(e as Map<String, dynamic>))
        .toList();
  }

  /// Stores a session's raw JSON.
  Future<void> saveSession(Map<String, dynamic> json) async {
    final all = _sessions()..remove(json['id']);
    all[json['id'] as String] = json;
    while (all.length > maxSessions) {
      all.remove(all.keys.first);
    }
    await _prefs.setString(_sessionsKey, jsonEncode(all));
  }

  /// The saved copy of a session, if any.
  RefinementSession? session(String id) {
    final json = _sessions()[id];
    return json == null ? null : RefinementSession.fromJson(json);
  }

  /// Forgets a deleted session.
  Future<void> removeSession(String id) async {
    final all = _sessions()..remove(id);
    await _prefs.setString(_sessionsKey, jsonEncode(all));
  }

  Map<String, Map<String, dynamic>> _sessions() {
    final raw = _prefs.getString(_sessionsKey);
    if (raw == null) return {};
    return (jsonDecode(raw) as Map<String, dynamic>).map(
      (k, v) => MapEntry(k, v as Map<String, dynamic>),
    );
  }

  /// Deletes every cached item for this account (used on sign-out).
  Future<void> clear() async {
    await _prefs.remove(_listKey);
    await _prefs.remove(_sessionsKey);
  }
}

/// The single entry point the screens use. Routes each call to the server or the device.
class SessionRouter {
  /// Creates the router.
  SessionRouter({
    required this.remote,
    required this.local,
    required this.cache,
    required this.mode,
  });

  /// The REST API client.
  final ApiClient remote;

  /// The on-device workflow.
  final LocalRefinementService local;

  /// Saved server data.
  final RemoteCache cache;

  /// The current connection mode (read on every call, so Settings changes apply at once).
  final ConnectionMode Function() mode;

  /// True after a call found the server unreachable; cleared by the next successful server call.
  bool serverUnreachable = false;

  /// Whether a session lives on the device.
  static bool isLocalId(String id) => id.startsWith(localSessionPrefix);

  RefinementBackend _for(String id) => isLocalId(id) ? local : remote;

  /// Lint always runs on the device: it is identical to the server's, instant, and the prompt
  /// is not sent anywhere while the user is still typing it.
  Future<LintResult> lint(String prompt) => local.lint(prompt);

  /// New sessions go to the server unless offline mode is on or (in auto mode) it is unreachable.
  Future<RefinementSession> createSession(
    String prompt,
    RefinementOptions options,
  ) async {
    if (mode() == ConnectionMode.offline) {
      return local.createSession(prompt, options);
    }
    try {
      final session = await _remote(
        () => remote.createSession(prompt, options),
      );
      return session;
    } on ApiException catch (e) {
      if (e.isNetworkError && mode() == ConnectionMode.auto) {
        return local.createSession(prompt, options);
      }
      rethrow;
    }
  }

  /// Device sessions plus server sessions (live, or the cached list when offline).
  Future<List<SessionSummary>> listSessions() async {
    final localItems = await local.listSessions();
    var remoteItems = <SessionSummary>[];
    if (mode() != ConnectionMode.offline) {
      try {
        remoteItems = await _remote(remote.listSessions);
        await cache.saveList(remoteItems.map((s) => s.toJson()).toList());
      } on ApiException catch (e) {
        if (!e.isNetworkError) rethrow;
        remoteItems = cache.list();
      }
    }
    return [...localItems, ...remoteItems]
      ..sort((a, b) => b.updatedAt.compareTo(a.updatedAt));
  }

  /// Opens a session; for server sessions, falls back to the saved copy when offline.
  Future<RefinementSession> getSession(String id) async {
    if (isLocalId(id)) return local.getSession(id);
    try {
      final session = await _remote(() => remote.getSession(id));
      await cache.saveSession(session.raw);
      return session;
    } on ApiException catch (e) {
      final saved = e.isNetworkError ? cache.session(id) : null;
      if (saved == null) rethrow;
      return saved;
    }
  }

  /// Answers questions on whichever side owns the session.
  Future<RefinementSession> submitAnswers(
    String id,
    List<ClarificationAnswer> answers, {
    bool? allowExternalSources,
  }) => _cached(
    id,
    () => _for(id)
        .submitAnswers(id, answers, allowExternalSources: allowExternalSources),
  );

  /// Rewrites on whichever side owns the session.
  Future<RefinementSession> rewrite(
    String id, {
    bool force = false,
    bool acceptAssumptions = false,
  }) => _cached(
    id,
    () =>
        _for(id)
            .rewrite(id, force: force, acceptAssumptions: acceptAssumptions),
  );

  /// Deletes on whichever side owns the session.
  Future<void> deleteSession(String id) async {
    await _for(id).deleteSession(id);
    if (!isLocalId(id)) await cache.removeSession(id);
  }

  /// Deletes on-device sessions and saved server copies for the current account.
  Future<void> clearDeviceData() async {
    await local.clearAll();
    await cache.clear();
  }

  /// Link to a server session in the web app (same host as the API), for opening it on a computer.
  Uri? webLink(String id) => isLocalId(id)
      ? null
      : Uri.parse(remote.baseUrl).replace(path: '/s/$id', query: null);

  Future<RefinementSession> _cached(
    String id,
    Future<RefinementSession> Function() call,
  ) async {
    if (isLocalId(id)) return call();
    final session = await _remote(call);
    await cache.saveSession(session.raw);
    return session;
  }

  /// Tracks reachability around every server call.
  Future<T> _remote<T>(Future<T> Function() call) async {
    try {
      final result = await call();
      serverUnreachable = false;
      return result;
    } on ApiException catch (e) {
      if (e.isNetworkError) serverUnreachable = true;
      rethrow;
    }
  }
}
