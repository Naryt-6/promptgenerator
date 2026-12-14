import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;

import '../models/models.dart';
import 'refinement_backend.dart';

/// An error returned by the API as an RFC 9457 problem response.
class ApiException implements Exception {
  /// Creates an error.
  ApiException({
    required this.status,
    required this.title,
    required this.detail,
    this.code,
    this.items = const [],
  });

  /// HTTP status code; 0 when no response was received.
  final int status;

  /// Short summary.
  final String title;

  /// Explanation for the user.
  final String detail;

  /// Stable machine-readable code, e.g. `clarification_required`.
  final String? code;

  /// Extra lines to show: unresolved items, missing question ids, or assumptions.
  final List<String> items;

  /// Parses an RFC 9457 problem response.
  factory ApiException.fromResponse(http.Response r) {
    try {
      final j = jsonDecode(r.body) as Map<String, dynamic>;
      final items = <String>[
        for (final key in [
          'unresolved',
          'assumptions',
          'details',
          'missingQuestionIds',
        ])
          ...((j[key] as List<dynamic>? ?? const []).map((e) => e.toString())),
      ];
      return ApiException(
        status: r.statusCode,
        title: j['title'] as String? ?? 'Request failed',
        detail: j['detail'] as String? ?? '',
        code: j['code'] as String?,
        items: items,
      );
    } on FormatException {
      return ApiException(
        status: r.statusCode,
        title: 'Request failed',
        detail: 'HTTP ${r.statusCode}',
      );
    }
  }

  /// True when the server could not be reached at all (no connection, DNS failure, refused).
  /// Timeouts are deliberately excluded: the server may still be working on the request.
  bool get isNetworkError => code == networkUnreachable;

  /// Code used for connection failures.
  static const networkUnreachable = 'network_unreachable';

  @override
  String toString() => detail.isEmpty ? title : '$title: $detail';
}

/// Returns the current Firebase ID token, or null when signed out or in developer mode.
typedef TokenProvider = Future<String?> Function();

/// Thin client for the PromptForge REST API (/api/v1).
class ApiClient implements RefinementBackend {
  /// Creates the client. [baseUrl] is read on every request, so a Settings change applies at once.
  ApiClient({
    required this.baseUrlOf,
    required this.token,
    http.Client? httpClient,
  }) : _http = httpClient ?? http.Client();

  /// Supplies the API address; called on every request.
  final String Function() baseUrlOf;

  /// The API address currently in use.
  String get baseUrl => baseUrlOf();

  @override
  bool get isLocal => false;

  /// Whether [url] may carry the user's sign-in token. HTTPS is required, except for
  /// loopback and Android-emulator addresses used during development.
  static bool isAllowedBaseUrl(String url) {
    final uri = Uri.tryParse(url);
    if (uri == null || !uri.hasAuthority) return false;
    if (uri.scheme == 'https') return true;
    const devHosts = {'localhost', '127.0.0.1', '10.0.2.2', '[::1]', '::1'};
    return uri.scheme == 'http' && devHosts.contains(uri.host);
  }

  /// Supplies the bearer token for each request.
  final TokenProvider token;
  final http.Client _http;

  /// Model calls can take a while at high effort; give them room.
  static const _modelTimeout = Duration(minutes: 5);
  static const _defaultTimeout = Duration(seconds: 30);

  Uri _uri(String path, [Map<String, String>? query]) {
    final base = baseUrl.endsWith('/')
        ? baseUrl.substring(0, baseUrl.length - 1)
        : baseUrl;
    return Uri.parse('$base/api/v1$path').replace(queryParameters: query);
  }

  Future<Map<String, String>> _headers() async {
    final t = await token();
    return {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      if (t != null) 'Authorization': 'Bearer $t',
    };
  }

  Future<dynamic> _send(
    String method,
    String path, {
    Object? body,
    Duration? timeout,
    Map<String, String>? query,
  }) async {
    // Never send a sign-in token over plain HTTP to a remote host.
    if (!isAllowedBaseUrl(baseUrl)) {
      throw ApiException(
        status: 0,
        title: 'Insecure server address',
        detail: 'The API address must start with https://.',
        code: 'insecure_url',
      );
    }
    final request = http.Request(method, _uri(path, query))
      ..headers.addAll(await _headers());
    if (body != null) request.body = jsonEncode(body);

    final http.Response response;
    try {
      response = await http.Response.fromStream(await _http.send(request))
          .timeout(timeout ?? _defaultTimeout);
    } on TimeoutException {
      throw ApiException(
        status: 0,
        title: 'Timed out',
        detail: 'The server took too long to respond.',
        code: 'timeout',
      );
    } on http.ClientException catch (e) {
      throw ApiException(
        status: 0,
        title: 'Cannot reach the server',
        detail: '${e.message}. Check your connection.',
        code: ApiException.networkUnreachable,
      );
    }

    if (response.statusCode >= 400) throw ApiException.fromResponse(response);
    return response.body.isEmpty ? null : jsonDecode(response.body);
  }

  /// Checks the server is up and reports its engine and storage.
  Future<Map<String, dynamic>> health() async =>
      await _send('GET', '/health') as Map<String, dynamic>;

  @override
  Future<LintResult> lint(String prompt) async => LintResult.fromJson(
    await _send('POST', '/lint', body: {'prompt': prompt})
        as Map<String, dynamic>,
  );

  @override
  Future<List<SessionSummary>> listSessions({int limit = 50}) async {
    final list = await _send(
      'GET',
      '/sessions',
      query: {'limit': '$limit'},
    ) as List<dynamic>;
    return list
        .map((e) => SessionSummary.fromJson(e as Map<String, dynamic>))
        .toList();
  }

  @override
  Future<RefinementSession> getSession(String id) async =>
      RefinementSession.fromJson(
        await _send('GET', '/sessions/$id') as Map<String, dynamic>,
      );

  @override
  Future<RefinementSession> createSession(
    String prompt,
    RefinementOptions options,
  ) async => RefinementSession.fromJson(
    await _send(
      'POST',
      '/sessions',
      body: {'prompt': prompt, 'options': options.toJson()},
      timeout: _modelTimeout,
    ) as Map<String, dynamic>,
  );

  @override
  Future<RefinementSession> submitAnswers(
    String id,
    List<ClarificationAnswer> answers, {
    bool? allowExternalSources,
  }) async => RefinementSession.fromJson(
    await _send(
      'POST',
      '/sessions/$id/answers',
      body: {
        'answers': answers.map((a) => a.toJson()).toList(),
        'allowExternalSources': ?allowExternalSources,
      },
      timeout: _modelTimeout,
    ) as Map<String, dynamic>,
  );

  @override
  Future<RefinementSession> rewrite(
    String id, {
    bool force = false,
    bool acceptAssumptions = false,
  }) async => RefinementSession.fromJson(
    await _send(
      'POST',
      '/sessions/$id/rewrite',
      body: {'force': force, 'acceptAssumptions': acceptAssumptions},
      timeout: _modelTimeout,
    ) as Map<String, dynamic>,
  );

  @override
  Future<void> deleteSession(String id) => _send('DELETE', '/sessions/$id');
}
