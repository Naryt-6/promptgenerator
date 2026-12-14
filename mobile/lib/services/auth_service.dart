import 'package:firebase_auth/firebase_auth.dart';
import 'package:flutter/foundation.dart';

/// Wraps Firebase Authentication.
///
/// Three ways to be "signed in":
/// * a Firebase account (email/password or guest) when USE_FIREBASE=true;
/// * developer mode (USE_FIREBASE=false): always signed in, no token sent, for a local server;
/// * device-only mode: chosen on the sign-in screen when there is no connection. Nothing is sent
///   to the server and everything runs on the device until the user signs in properly.
class AuthService extends ChangeNotifier {
  /// Starts listening to Firebase sign-in state when Firebase is enabled.
  AuthService({required this.useFirebase}) {
    if (useFirebase) {
      // Firebase keeps the signed-in user on the device, so a returning user is
      // recognised even with no connection.
      FirebaseAuth.instance.authStateChanges().listen((user) {
        _user = user;
        if (user != null) _deviceOnly = false;
        _ready = true;
        notifyListeners();
      });
    } else {
      _ready = true;
    }
  }

  /// Whether Firebase Authentication is in use (false in developer mode).
  final bool useFirebase;
  User? _user;
  bool _ready = false;
  bool _deviceOnly = false;

  /// False until Firebase has reported the initial sign-in state.
  bool get isReady => _ready;

  /// Whether the app may show the main screens.
  bool get isSignedIn => !useFirebase || _user != null || _deviceOnly;

  /// True for an anonymous Firebase account.
  bool get isGuest => _user?.isAnonymous ?? false;

  /// True in device-only mode (no account, nothing sent to the server).
  bool get isDeviceOnly => _deviceOnly && _user == null;

  /// Stable id that keys this person's on-device data, so people sharing a device stay separate.
  String get accountId =>
      !useFirebase ? 'local-dev-user' : _user?.uid ?? 'device-only';

  /// Name shown in the app bar.
  String get displayName => !useFirebase
      ? 'Local developer'
      : isDeviceOnly
      ? 'On this device only'
      : (_user?.displayName ??
            _user?.email ??
            (isGuest ? 'Guest' : 'Signed in'));

  /// The current Firebase ID token (refreshed by the SDK when it nears expiry).
  Future<String?> idToken() async => useFirebase ? _user?.getIdToken() : null;

  /// Signs in with an existing email/password account.
  Future<void> signInWithEmail(String email, String password) => FirebaseAuth
      .instance
      .signInWithEmailAndPassword(email: email.trim(), password: password);

  /// Creates an email/password account and signs in.
  Future<void> createAccount(String email, String password) => FirebaseAuth
      .instance
      .createUserWithEmailAndPassword(email: email.trim(), password: password);

  /// Signs in with Google. Uses Firebase's own provider flow (a browser popup on the web,
  /// the system browser sheet on Android and iOS), so the same Google account works on the
  /// web app and the mobile app and maps to the same Firebase user and the same history.
  Future<void> signInWithGoogle() async {
    final provider = GoogleAuthProvider();
    if (kIsWeb) {
      await FirebaseAuth.instance.signInWithPopup(provider);
    } else {
      await FirebaseAuth.instance.signInWithProvider(provider);
    }
  }

  /// Signs in anonymously. Guest data is lost if the app is uninstalled.
  Future<void> continueAsGuest() => FirebaseAuth.instance.signInAnonymously();

  /// Uses the app without an account; only the on-device engine is available.
  void continueOnDeviceOnly() {
    _deviceOnly = true;
    notifyListeners();
  }

  /// Signs out of Firebase and leaves device-only mode.
  Future<void> signOut() async {
    _deviceOnly = false;
    if (useFirebase) await FirebaseAuth.instance.signOut();
    notifyListeners();
  }

  /// Turns a Firebase error into a sentence for the user.
  static String friendlyError(Object error) {
    if (error is FirebaseAuthException) {
      return switch (error.code) {
        'invalid-credential' ||
        'wrong-password' ||
        'user-not-found' => 'The email or password is incorrect.',
        'email-already-in-use' =>
          'An account with this email already exists. Sign in instead.',
        'weak-password' => 'Use a password of at least 6 characters.',
        'invalid-email' => 'Enter a valid email address.',
        'operation-not-allowed' =>
          'This sign-in method is not enabled in the Firebase project.',
        'network-request-failed' => 'No network connection. You can still use the app on this device only.',
        'too-many-requests' =>
          'Too many attempts. Wait a few minutes and try again.',
        _ => error.message ?? 'Sign-in failed.',
      };
    }
    return 'Sign-in failed.';
  }
}
