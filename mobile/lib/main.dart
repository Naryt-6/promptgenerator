// Entry point of the mobile app (Android, iOS and web).
//
// The app talks to the same REST API as the web app, signs in with the same Firebase project and
// therefore sees the same sessions. When the server cannot be reached it falls back to an
// on-device engine (lib/offline/), so prompts can still be analysed and rewritten offline.

import 'package:firebase_core/firebase_core.dart';
import 'package:material_ui/material_ui.dart';
import 'package:provider/provider.dart';

import 'config.dart';
import 'firebase_options.dart';
import 'offline/local_refinement_service.dart';
import 'screens/home_screen.dart';
import 'screens/sign_in_screen.dart';
import 'services/api_client.dart';
import 'services/auth_service.dart';
import 'services/refinement_backend.dart';
import 'services/settings_service.dart';
import 'theme.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  if (AppConfig.useFirebase) {
    await Firebase.initializeApp(
      options: DefaultFirebaseOptions.currentPlatform,
    );
  }
  final settings = await SettingsService.load();
  runApp(
    PromptForgeApp(
      settings: settings,
      auth: AuthService(useFirebase: AppConfig.useFirebase),
    ),
  );
}

/// Root widget: provides settings, auth and the session router to every screen.
class PromptForgeApp extends StatelessWidget {
  /// Creates the app with already-loaded services.
  const PromptForgeApp({super.key, required this.settings, required this.auth});

  /// Persisted user settings.
  final SettingsService settings;

  /// Sign-in state.
  final AuthService auth;

  @override
  Widget build(BuildContext context) {
    return MultiProvider(
      providers: [
        ChangeNotifierProvider.value(value: settings),
        ChangeNotifierProvider.value(value: auth),
        // Rebuilt whenever the account or settings change, so on-device data is always
        // keyed to the person currently signed in.
        ProxyProvider2<SettingsService, AuthService, SessionRouter>(
          update: (_, settings, auth, _) => SessionRouter(
            remote: ApiClient(
              baseUrlOf: () => settings.apiBaseUrl,
              token: auth.idToken,
            ),
            local: LocalRefinementService(
              LocalSessionStore(settings.preferences, auth.accountId),
            ),
            cache: RemoteCache(settings.preferences, auth.accountId),
            mode: () => auth.isDeviceOnly
                ? ConnectionMode.offline
                : settings.connectionMode,
          ),
        ),
      ],
      child: MaterialApp(
        title: AppConfig.appName,
        debugShowCheckedModeBanner: false,
        theme: buildTheme(Brightness.light),
        darkTheme: buildTheme(Brightness.dark),
        home: const AuthGate(),
      ),
    );
  }
}

/// Shows the sign-in screen until the user is authenticated (or chooses device-only mode).
class AuthGate extends StatelessWidget {
  /// Creates the gate.
  const AuthGate({super.key});

  @override
  Widget build(BuildContext context) {
    final auth = context.watch<AuthService>();
    if (!auth.isReady) {
      return const Scaffold(body: Center(child: CircularProgressIndicator()));
    }
    return auth.isSignedIn ? const HomeScreen() : const SignInScreen();
  }
}
