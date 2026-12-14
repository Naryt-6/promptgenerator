import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:material_ui/material_ui.dart';
import 'package:promptforge/models/models.dart';
import 'package:promptforge/screens/session_screen.dart';
import 'package:promptforge/offline/local_refinement_service.dart';
import 'package:promptforge/services/api_client.dart';
import 'package:promptforge/services/refinement_backend.dart';
import 'package:promptforge/theme.dart';
import 'package:promptforge/widgets/common.dart';
import 'package:provider/provider.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'fixtures.dart';

Future<Widget> _host(Widget child, ApiClient api) async {
  SharedPreferences.setMockInitialValues({});
  final prefs = await SharedPreferences.getInstance();
  final router = SessionRouter(
    remote: api,
    local: LocalRefinementService(LocalSessionStore(prefs, 'test')),
    cache: RemoteCache(prefs, 'test'),
    mode: () => ConnectionMode.online,
  );
  return Provider.value(
    value: router,
    child: MaterialApp(theme: buildTheme(Brightness.light), home: child),
  );
}

void main() {
  testWidgets('confidence ring shows the effective score', (tester) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: ConfidenceRing(
            report: ConfidenceReport.fromJson(const {
              'effective': 72,
              'threshold': 95,
              'meetsThreshold': false,
            }),
          ),
        ),
      ),
    );
    expect(find.text('72%'), findsOneWidget);
  });

  testWidgets('session screen shows questions and submits answers', (
    tester,
  ) async {
    Map<String, dynamic>? submitted;
    final api = ApiClient(
      baseUrlOf: () => 'http://localhost:5080',
      token: () async => null,
      httpClient: MockClient((request) async {
        if (request.url.path.endsWith('/answers')) {
          submitted = jsonDecode(request.body) as Map<String, dynamic>;
          return http.Response(
            jsonEncode(sessionJson(status: 'completed', withRewrite: true)),
            200,
          );
        }
        return http.Response(jsonEncode(sessionJson()), 200);
      }),
    );
    final initial = RefinementSession.fromJson(sessionJson());

    await tester.pumpWidget(
      await _host(SessionScreen(sessionId: initial.id, initial: initial), api),
    );
    await tester.pumpAndSettle();

    expect(find.text('1. Who is the audience?'), findsOneWidget);
    expect(find.text('Required'), findsOneWidget);
    expect(find.text('60%'), findsOneWidget);

    await tester.tap(find.widgetWithText(ChoiceChip, 'Developers'));
    await tester.pump();
    await tester.ensureVisible(find.text('Submit answers'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Submit answers'));
    await tester.pumpAndSettle();

    final answers = submitted!['answers'] as List<dynamic>;
    expect((answers.single as Map)['answer'], 'Developers');
    expect(find.text('Rewritten prompt'), findsOneWidget);
    expect(find.text('You are a technical writer.'), findsOneWidget);
  });
}
