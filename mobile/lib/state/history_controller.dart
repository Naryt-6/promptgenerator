import 'package:flutter/foundation.dart';

import '../models/models.dart';
import '../services/api_client.dart';
import '../services/refinement_backend.dart';

/// State for the history list on the home screen.
class HistoryController extends ChangeNotifier {
  /// Creates the controller.
  HistoryController(this._api);

  final SessionRouter _api;
  List<SessionSummary>? _items;
  ApiException? _error;
  bool _loading = false;

  /// Loaded sessions, or null before the first load.
  List<SessionSummary>? get items => _items;

  /// The last error, if any.
  ApiException? get error => _error;

  /// Whether a load is in progress.
  bool get loading => _loading;

  /// Reloads the list from the server and the device.
  Future<void> refresh() async {
    _loading = true;
    _error = null;
    notifyListeners();
    try {
      _items = await _api.listSessions();
    } on ApiException catch (e) {
      _error = e;
    } finally {
      _loading = false;
      notifyListeners();
    }
  }

  /// Deletes a session, restoring it in the list if the delete fails.
  Future<void> delete(String id) async {
    final previous = _items;
    _items = _items?.where((s) => s.id != id).toList();
    notifyListeners();
    try {
      await _api.deleteSession(id);
    } on ApiException catch (e) {
      _items = previous;
      _error = e;
      notifyListeners();
    }
  }
}
