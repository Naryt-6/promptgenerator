import 'package:material_ui/material_ui.dart';
import 'package:provider/provider.dart';

import '../config.dart';
import '../services/refinement_backend.dart';
import '../state/history_controller.dart';
import '../widgets/common.dart';
import 'compose_screen.dart';
import 'session_screen.dart';
import 'settings_screen.dart';

/// History of the user's sessions (server and on-device), with an action to start a new one.
class HomeScreen extends StatefulWidget {
  /// Creates the screen.
  const HomeScreen({super.key});

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  late final HistoryController _history = HistoryController(
    context.read<SessionRouter>(),
  );

  @override
  void initState() {
    super.initState();
    _history.refresh();
  }

  @override
  void dispose() {
    _history.dispose();
    super.dispose();
  }

  Future<void> _open(Widget screen) async {
    await Navigator.of(context)
        .push(MaterialPageRoute<void>(builder: (_) => screen));
    _history.refresh();
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: AppBar(
        title: const Text(AppConfig.appName),
        actions: [
          IconButton(
            icon: const Icon(Icons.settings_outlined),
            tooltip: 'Settings',
            onPressed: () => _open(const SettingsScreen()),
          ),
        ],
      ),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () => _open(const ComposeScreen()),
        icon: const Icon(Icons.add),
        label: const Text('New prompt'),
      ),
      body: ListenableBuilder(
        listenable: _history,
        builder: (context, _) {
          final items = _history.items;
          if (items == null && _history.loading) {
            return const Center(child: CircularProgressIndicator());
          }
          return RefreshIndicator(
            onRefresh: _history.refresh,
            child: ListView(
              padding: const EdgeInsets.fromLTRB(16, 8, 16, 96),
              children: [
                if (_history.error != null) ErrorBanner(error: _history.error!),
                if (context.read<SessionRouter>().serverUnreachable)
                  const OfflineNotice(
                    'The server cannot be reached. Server sessions below are saved copies; new prompts are analysed on this device.',
                  ),
                if (items != null && items.isEmpty)
                  Padding(
                    padding: const EdgeInsets.only(top: 80),
                    child: Column(
                      children: [
                        Icon(Icons.edit_note, size: 56, color: scheme.outline),
                        const SizedBox(height: 12),
                        const Text(
                          'No prompts yet. Tap “New prompt” to refine your first one.',
                          textAlign: TextAlign.center,
                        ),
                      ],
                    ),
                  ),
                for (final s in items ?? const [])
                  Dismissible(
                    key: ValueKey(s.id),
                    direction: DismissDirection.endToStart,
                    background: Container(
                      alignment: Alignment.centerRight,
                      padding: const EdgeInsets.only(right: 20),
                      color: scheme.errorContainer,
                      child: Icon(
                        Icons.delete_outline,
                        color: scheme.onErrorContainer,
                      ),
                    ),
                    onDismissed: (_) => _history.delete(s.id),
                    child: Padding(
                      padding: const EdgeInsets.only(bottom: 8),
                      child: Card(
                        child: ListTile(
                          title: Text(
                            s.title,
                            maxLines: 2,
                            overflow: TextOverflow.ellipsis,
                          ),
                          subtitle: Padding(
                            padding: const EdgeInsets.only(top: 6),
                            child: Wrap(
                              spacing: 6,
                              runSpacing: 4,
                              children: [
                                StatusChip(status: s.status),
                                if (SessionRouter.isLocalId(s.id))
                                  const Tag('On this device'),
                                if (s.strictMode) const Tag('Strict'),
                                if (s.confidence != null)
                                  Tag('${s.confidence}%'),
                              ],
                            ),
                          ),
                          trailing: const Icon(Icons.chevron_right),
                          onTap: () => _open(SessionScreen(sessionId: s.id)),
                        ),
                      ),
                    ),
                  ),
              ],
            ),
          );
        },
      ),
    );
  }
}
