import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:promptforge/models/models.dart';
import 'package:promptforge/services/api_client.dart';

import 'fixtures.dart';

void main() {
  test('sends the bearer token and parses the created session', () async {
    late http.Request captured;
    final client = ApiClient(
      baseUrlOf: () => 'https://api.example.com/',
      token: () async => 'token-1',
      httpClient: MockClient((request) async {
        captured = request;
        return http.Response(jsonEncode(sessionJson()), 201);
      }),
    );

    final session = await client.createSession(
      'Write about our launch',
      const RefinementOptions(strictMode: true),
    );

    expect(captured.url.toString(), 'https://api.example.com/api/v1/sessions');
    expect(captured.headers['Authorization'], 'Bearer token-1');
    final body = jsonDecode(captured.body) as Map<String, dynamic>;
    expect(body['prompt'], 'Write about our launch');
    expect((body['options'] as Map)['strictMode'], isTrue);
    expect(session.id, 'abc123');
  });

  test('omits the Authorization header in developer mode', () async {
    late http.Request captured;
    final client = ApiClient(
      baseUrlOf: () => 'http://localhost:5080',
      token: () async => null,
      httpClient: MockClient((request) async {
        captured = request;
        return http.Response('[]', 200);
      }),
    );

    expect(await client.listSessions(), isEmpty);
    expect(captured.headers.containsKey('Authorization'), isFalse);
  });

  test('turns problem responses into ApiException with details', () async {
    final client = ApiClient(
      baseUrlOf: () => 'http://localhost:5080',
      token: () async => null,
      httpClient: MockClient(
        (_) async => http.Response(
          jsonEncode({
            'title': 'Clarification required',
            'detail': 'Confidence is 60%.',
            'code': 'clarification_required',
            'unresolved': ['Unanswered: Who is the audience?'],
          }),
          409,
        ),
      ),
    );

    final error = await client
        .rewrite('abc123')
        .then<ApiException?>(
          (_) => null,
          onError: (Object e) => e as ApiException,
        );

    expect(error, isNotNull);
    expect(error!.status, 409);
    expect(error.code, 'clarification_required');
    expect(error.items, ['Unanswered: Who is the audience?']);
  });

  test('only sends the external-sources decision when given', () async {
    final bodies = <Map<String, dynamic>>[];
    final client = ApiClient(
      baseUrlOf: () => 'http://localhost:5080',
      token: () async => null,
      httpClient: MockClient((request) async {
        bodies.add(jsonDecode(request.body) as Map<String, dynamic>);
        return http.Response(jsonEncode(sessionJson()), 200);
      }),
    );

    await client.submitAnswers('abc123', const [
      ClarificationAnswer(questionId: 'r1q1', answer: 'Developers'),
    ]);
    await client.submitAnswers('abc123', const [], allowExternalSources: true);

    expect(bodies[0].containsKey('allowExternalSources'), isFalse);
    expect(bodies[1]['allowExternalSources'], isTrue);
  });
}
