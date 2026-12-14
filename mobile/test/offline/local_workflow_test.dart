// The on-device workflow must enforce the same rules as the server.

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:promptforge/models/models.dart';
import 'package:promptforge/offline/local_refinement_service.dart';
import 'package:promptforge/services/api_client.dart';
import 'package:promptforge/services/refinement_backend.dart';
import 'package:shared_preferences/shared_preferences.dart';

Future<LocalRefinementService> _service([String account = 'a']) async {
  final prefs = await SharedPreferences.getInstance();
  return LocalRefinementService(LocalSessionStore(prefs, account));
}

List<ClarificationAnswer> _answerAll(RefinementSession s) => [
  for (final q in s.openQuestions)
    ClarificationAnswer(
      questionId: q.id,
      answer: 'Developers; a 200-word Markdown post; must mention offline mode; success = clear call to action.',
    ),
];

void main() {
  setUp(() => SharedPreferences.setMockInitialValues({}));

  test('clarify then rewrite, fully on the device', () async {
    final service = await _service();
    var s = await service.createSession(
      'Write about our new app',
      const RefinementOptions(),
    );

    expect(s.id, startsWith(localSessionPrefix));
    expect(s.status, SessionStatus.awaitingClarification);
    expect(s.openQuestions, isNotEmpty);
    expect(s.actions.canRewrite, isFalse);

    // The gate refuses a rewrite below the threshold.
    await expectLater(
      service.rewrite(s.id),
      throwsA(
        isA<ApiException>().having(
          (e) => e.code,
          'code',
          'clarification_required',
        ),
      ),
    );

    s = await service.submitAnswers(s.id, _answerAll(s));
    expect(s.status, SessionStatus.readyToRewrite);

    s = await service.rewrite(s.id);
    expect(s.status, SessionStatus.completed);
    expect(s.rewrite!.rewrittenPrompt, contains('Requirements:'));
    expect(s.rewrite!.engine, 'on-device-heuristic');

    final list = await service.listSessions();
    expect(list.single.id, s.id);
  });

  test('strict mode demands an explicit answer to every question', () async {
    final service = await _service();
    final s = await service.createSession(
      'Write about our new app',
      const RefinementOptions(strictMode: true),
    );

    await expectLater(
      service.submitAnswers(s.id, const []),
      throwsA(
        isA<ApiException>().having(
          (e) => e.code,
          'code',
          'clarification_incomplete',
        ),
      ),
    );
    await expectLater(
      service.rewrite(s.id, force: true),
      throwsA(isA<ApiException>()),
    );
  });

  test('oversized answers are rejected', () async {
    final service = await _service();
    final s = await service.createSession(
      'Write about our new app',
      const RefinementOptions(),
    );
    final id = s.openQuestions.first.id;
    await expectLater(
      service.submitAnswers(s.id, [
        ClarificationAnswer(
          questionId: id,
          answer: 'x' * (maxAnswerLength + 1),
        ),
      ]),
      throwsA(isA<ApiException>().having((e) => e.items, 'items', [id])),
    );
  });

  test('declined questions are disclosed, not guessed', () async {
    final service = await _service();
    var s = await service.createSession(
      'Write about our new app',
      const RefinementOptions(),
    );
    s = await service.submitAnswers(s.id, [
      for (final q in s.openQuestions)
        ClarificationAnswer(questionId: q.id, declined: true),
    ]);
    expect(s.status, SessionStatus.awaitingClarification);
    expect(s.actions.canProceedWithGaps, isTrue);

    s = await service.rewrite(s.id, force: true, acceptAssumptions: true);
    expect(
      s.rewrite!.unresolvedItems.any((i) => i.startsWith('Declined:')),
      isTrue,
    );
  });

  test('accounts on the same device do not see each other', () async {
    final alice = await _service('alice');
    final bob = await _service('bob');
    final s = await alice.createSession(
      'Write a poem about rain for children',
      const RefinementOptions(),
    );

    expect(await bob.listSessions(), isEmpty);
    await expectLater(bob.getSession(s.id), throwsA(isA<ApiException>()));
  });

  test(
    'auto mode falls back to the device when the server is unreachable',
    () async {
      final prefs = await SharedPreferences.getInstance();
      final router = SessionRouter(
        remote: ApiClient(
          baseUrlOf: () => 'https://api.example.com',
          token: () async => null,
          httpClient: MockClient(
            (_) async => throw http.ClientException('offline'),
          ),
        ),
        local: LocalRefinementService(LocalSessionStore(prefs, 'a')),
        cache: RemoteCache(prefs, 'a'),
        mode: () => ConnectionMode.auto,
      );

      final s = await router.createSession(
        'Write about our new app',
        const RefinementOptions(),
      );
      expect(SessionRouter.isLocalId(s.id), isTrue);
      expect(router.serverUnreachable, isTrue);
      expect((await router.listSessions()).single.id, s.id);
    },
  );

  test(
    'server-only mode reports the failure instead of falling back',
    () async {
      final prefs = await SharedPreferences.getInstance();
      final router = SessionRouter(
        remote: ApiClient(
          baseUrlOf: () => 'https://api.example.com',
          token: () async => null,
          httpClient: MockClient(
            (_) async => throw http.ClientException('offline'),
          ),
        ),
        local: LocalRefinementService(LocalSessionStore(prefs, 'a')),
        cache: RemoteCache(prefs, 'a'),
        mode: () => ConnectionMode.online,
      );

      await expectLater(
        router.createSession(
          'Write about our new app',
          const RefinementOptions(),
        ),
        throwsA(
          isA<ApiException>().having(
            (e) => e.isNetworkError,
            'network',
            isTrue,
          ),
        ),
      );
    },
  );

  test('tokens are never sent to a plain-http remote server', () async {
    var called = false;
    final client = ApiClient(
      baseUrlOf: () => 'http://api.example.com',
      token: () async => 'secret',
      httpClient: MockClient((_) async {
        called = true;
        return http.Response('[]', 200);
      }),
    );

    await expectLater(client.listSessions(), throwsA(isA<ApiException>()));
    expect(called, isFalse);
    expect(ApiClient.isAllowedBaseUrl('http://10.0.2.2:5080'), isTrue);
    expect(ApiClient.isAllowedBaseUrl('https://x.run.app'), isTrue);
  });
}
