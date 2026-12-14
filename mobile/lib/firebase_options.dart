import 'package:firebase_core/firebase_core.dart';
import 'package:flutter/foundation.dart';

/// Firebase configuration read from --dart-define values, so no project
/// identifiers are committed. Alternatively, run `flutterfire configure` to
/// generate this file and keep it out of version control.
class DefaultFirebaseOptions {
  const DefaultFirebaseOptions._();

  /// Options for the platform the app is running on, read from --dart-define values.
  static FirebaseOptions get currentPlatform {
    const projectId = String.fromEnvironment('FIREBASE_PROJECT_ID');
    const apiKey = String.fromEnvironment('FIREBASE_API_KEY');
    const messagingSenderId = String.fromEnvironment(
      'FIREBASE_MESSAGING_SENDER_ID',
    );
    const androidAppId = String.fromEnvironment('FIREBASE_ANDROID_APP_ID');
    const iosAppId = String.fromEnvironment('FIREBASE_IOS_APP_ID');
    const webAppId = String.fromEnvironment('FIREBASE_WEB_APP_ID');

    if (projectId.isEmpty || apiKey.isEmpty) {
      throw StateError(
        'USE_FIREBASE is true but FIREBASE_PROJECT_ID / FIREBASE_API_KEY were not provided.',
      );
    }

    final appId = kIsWeb
        ? webAppId
        : switch (defaultTargetPlatform) {
            TargetPlatform.iOS || TargetPlatform.macOS => iosAppId,
            _ => androidAppId,
          };

    return FirebaseOptions(
      apiKey: apiKey,
      appId: appId,
      messagingSenderId: messagingSenderId,
      projectId: projectId,
      authDomain: '$projectId.firebaseapp.com',
      iosBundleId: 'com.tyranmeyer.promptforge',
    );
  }
}
