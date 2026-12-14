/// Build-time configuration, supplied with --dart-define (see mobile/README.md).
///
/// Everything a deployment needs to change lives here, so renaming the app or pointing it at a
/// different server never requires editing other files.
class AppConfig {
  const AppConfig._();

  /// Product name shown in the app bar, sign-in screen and About line.
  static const appName = String.fromEnvironment(
    'APP_NAME',
    defaultValue: 'PromptForge',
  );

  /// Developer credited in Settings.
  static const developer = String.fromEnvironment(
    'APP_DEVELOPER',
    defaultValue: 'Tyran Meyer',
  );

  /// Base URL of the PromptForge API (also the web app's address). The default reaches a server
  /// running on the host machine from the Android emulator. Release builds must use https://.
  static const apiBaseUrl = String.fromEnvironment(
    'API_BASE_URL',
    defaultValue: 'http://10.0.2.2:5080',
  );

  /// When false the app skips Firebase entirely and talks to a server running in
  /// local developer mode (no sign-in). Set to true for real deployments.
  static const useFirebase = bool.fromEnvironment('USE_FIREBASE');
}
