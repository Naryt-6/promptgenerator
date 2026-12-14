# PromptForge mobile (Flutter)

The Android and iOS client for PromptForge. It talks to the ASP.NET Core API in `../server`.

## Run against a local server (no Firebase)

Start the server in developer mode (`dotnet run --project ../server/src/PromptForge.Web`), then:

```bash
flutter pub get
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5080   # Android emulator
flutter run --dart-define=API_BASE_URL=http://localhost:5080  # iOS simulator
```

In debug builds you can also change the server address at runtime in **Settings**. Release builds always use `API_BASE_URL`, and require `https://`.

## Offline

- With no connection, the app analyses and rewrites prompts with an on-device engine: a Dart port of the server's rule-based engine, checked against shared fixtures.
- Choose the behaviour in **Settings → Connection**:
  - *Automatic* uses the server, and the device when the server is unreachable;
  - *Server only*;
  - *This device only*.
- "Use offline on this device only" on the sign-in screen needs no account.
- Device sessions are not uploaded. Limits are in [../docs/LIMITATIONS.md](../docs/LIMITATIONS.md).

## Run with Firebase

1. In the Firebase console, add an Android app (package `com.tyranmeyer.promptforge`) and an iOS app (bundle `com.tyranmeyer.promptforge`). For Google sign-in on Android, add your SHA-1 fingerprint.
2. Enable Google, Email/Password and Anonymous sign-in.
3. Pass the configuration at build time. Nothing project-specific is committed:

```bash
flutter run \
  --dart-define=USE_FIREBASE=true \
  --dart-define=API_BASE_URL=https://your-server.example.com \
  --dart-define=FIREBASE_PROJECT_ID=your-project \
  --dart-define=FIREBASE_API_KEY=... \
  --dart-define=FIREBASE_MESSAGING_SENDER_ID=... \
  --dart-define=FIREBASE_ANDROID_APP_ID=... \
  --dart-define=FIREBASE_IOS_APP_ID=...
```

Tip: put these in `firebase.prod.json` and use `--dart-define-from-file=firebase.prod.json`. `mobile/firebase.*.json` is git-ignored. See [../docs/DEPLOYMENT.md](../docs/DEPLOYMENT.md) step 9.

Alternatively, run `flutterfire configure` to generate `lib/firebase_options.dart` and the native config files.

## Test

```bash
flutter analyze
flutter test
```
