import 'package:flutter/foundation.dart';
import 'package:shared_preferences/shared_preferences.dart';

import '../config.dart';
import 'refinement_backend.dart';

/// User-adjustable settings persisted on the device.
class SettingsService extends ChangeNotifier {
  /// Wraps already-loaded preferences (see [load]).
  SettingsService(this._prefs);

  static const _apiKey = 'api_base_url';
  static const _modeKey = 'connection_mode';
  final SharedPreferences _prefs;

  /// Loads persisted settings.
  static Future<SettingsService> load() async =>
      SettingsService(await SharedPreferences.getInstance());

  /// The underlying preferences, shared with the on-device stores.
  SharedPreferences get preferences => _prefs;

  /// Whether the API address may be changed in the app. Only debug builds allow it:
  /// in a release build a changed address could send the user's sign-in token to a
  /// server the developer does not control.
  bool get canEditApiBaseUrl => !kReleaseMode;

  /// The API address in use.
  String get apiBaseUrl => canEditApiBaseUrl
      ? _prefs.getString(_apiKey) ?? AppConfig.apiBaseUrl
      : AppConfig.apiBaseUrl;

  /// Changes the API address (debug builds only). An empty value restores the default.
  Future<void> setApiBaseUrl(String value) async {
    if (!canEditApiBaseUrl) return;
    final trimmed = value.trim();
    if (trimmed.isEmpty || trimmed == AppConfig.apiBaseUrl) {
      await _prefs.remove(_apiKey);
    } else {
      await _prefs.setString(_apiKey, trimmed);
    }
    notifyListeners();
  }

  /// Server, device, or server with automatic fallback to the device (the default).
  ConnectionMode get connectionMode => ConnectionMode.values.firstWhere(
    (m) => m.name == _prefs.getString(_modeKey),
    orElse: () => ConnectionMode.auto,
  );

  /// Saves the connection mode.
  Future<void> setConnectionMode(ConnectionMode mode) async {
    await _prefs.setString(_modeKey, mode.name);
    notifyListeners();
  }
}
