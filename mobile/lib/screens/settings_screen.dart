import 'package:material_ui/material_ui.dart';
import 'package:provider/provider.dart';

import '../config.dart';
import '../services/api_client.dart';
import '../services/auth_service.dart';
import '../services/refinement_backend.dart';
import '../services/settings_service.dart';

/// Connection mode, server address (debug builds only), account and on-device data.
class SettingsScreen extends StatefulWidget {
  /// Creates the screen.
  const SettingsScreen({super.key});

  @override
  State<SettingsScreen> createState() => _SettingsScreenState();
}

class _SettingsScreenState extends State<SettingsScreen> {
  late final _url = TextEditingController(
    text: context.read<SettingsService>().apiBaseUrl,
  );
  String? _status;

  @override
  void dispose() {
    _url.dispose();
    super.dispose();
  }

  Future<void> _saveAndTest() async {
    final settings = context.read<SettingsService>();
    final router = context.read<SessionRouter>();
    if (settings.canEditApiBaseUrl) {
      if (!ApiClient.isAllowedBaseUrl(_url.text.trim())) {
        setState(
          () => _status = 'Use an https:// address (plain http is only allowed for localhost and the Android emulator).',
        );
        return;
      }
      await settings.setApiBaseUrl(_url.text);
    }
    try {
      final health = await router.remote.health();
      setState(
        () => _status =
            'Connected. Engine: ${health['engine']}, store: ${health['store']}.',
      );
    } on ApiException catch (e) {
      setState(() => _status = e.toString());
    }
  }

  Future<void> _deleteDeviceData() async {
    final router = context.read<SessionRouter>();
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Delete on-device data?'),
        content: const Text(
          'This deletes prompts created offline on this device and the saved copies of your server history. '
          'Sessions stored on the server are not affected.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true) return;
    await router.clearDeviceData();
    if (mounted) {
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(const SnackBar(content: Text('On-device data deleted.')));
    }
  }

  @override
  Widget build(BuildContext context) {
    final auth = context.watch<AuthService>();
    final settings = context.watch<SettingsService>();
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(title: const Text('Settings')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          Text('Connection', style: theme.textTheme.titleMedium),
          const SizedBox(height: 8),
          if (auth.isDeviceOnly)
            const Text(
              'You are using the app without an account, so everything runs on this device. '
              'Sign in to use the server.',
            )
          else ...[
            SegmentedButton<ConnectionMode>(
              segments: const [
                ButtonSegment(value: ConnectionMode.auto, label: Text('Auto')),
                ButtonSegment(
                  value: ConnectionMode.online,
                  label: Text('Server'),
                ),
                ButtonSegment(
                  value: ConnectionMode.offline,
                  label: Text('Device'),
                ),
              ],
              selected: {settings.connectionMode},
              onSelectionChanged: (s) => settings.setConnectionMode(s.first),
            ),
            const SizedBox(height: 8),
            Text(switch (settings.connectionMode) {
              ConnectionMode.auto => 'Uses the server (best results). When the server cannot be reached, new prompts are analysed on this device.',
              ConnectionMode.online =>
                'Always uses the server. Nothing works without a connection.',
              ConnectionMode.offline => 'Everything runs on this device with the rule-based engine. Nothing is sent to the server.',
            }, style: theme.textTheme.bodySmall),
          ],
          const Divider(height: 40),
          Text('Server', style: theme.textTheme.titleMedium),
          const SizedBox(height: 8),
          // Prompts sent to the server may be analysed by Google Gemini; say so where the
          // connection is chosen.
          Text(
            'When the server uses Google Gemini, your prompts are sent to Google for '
            'analysis. On Gemini\'s free tier Google may use them to improve its products, '
            'so don\'t enter confidential information. "Device" mode sends nothing.',
            style: theme.textTheme.bodySmall,
          ),
          const SizedBox(height: 8),
          if (settings.canEditApiBaseUrl)
            TextField(
              controller: _url,
              keyboardType: TextInputType.url,
              decoration: const InputDecoration(
                labelText: 'API base URL (debug builds only)',
                hintText: 'https://promptforge.example.com',
              ),
            )
          else
            SelectableText(settings.apiBaseUrl),
          const SizedBox(height: 8),
          Align(
            alignment: Alignment.centerLeft,
            child: FilledButton.tonal(
              onPressed: auth.isDeviceOnly ? null : _saveAndTest,
              child: Text(
                settings.canEditApiBaseUrl
                    ? 'Save and test connection'
                    : 'Test connection',
              ),
            ),
          ),
          if (_status != null)
            Padding(
              padding: const EdgeInsets.only(top: 8),
              child: Text(_status!),
            ),
          const Divider(height: 40),
          Text('Account', style: theme.textTheme.titleMedium),
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.person_outline),
            title: Text(auth.displayName),
            subtitle: Text(
              !auth.useFirebase
                  ? 'Local developer mode (no sign-in)'
                  : auth.isDeviceOnly
                  ? 'No account: data stays on this device'
                  : auth.isGuest
                  ? 'Guest account: history is lost if you sign out or uninstall'
                  : 'Signed in with Firebase',
            ),
          ),
          if (auth.useFirebase)
            OutlinedButton.icon(
              onPressed: () async {
                // Saved copies of server data are removed on sign-out so the next
                // person to use this device cannot read them.
                await context.read<SessionRouter>().cache.clear();
                await auth.signOut();
                if (context.mounted) {
                  Navigator.of(context).popUntil((r) => r.isFirst);
                }
              },
              icon: const Icon(Icons.logout),
              label: Text(auth.isDeviceOnly ? 'Go to sign-in' : 'Sign out'),
            ),
          const Divider(height: 40),
          Text('Data on this device', style: theme.textTheme.titleMedium),
          const SizedBox(height: 8),
          Align(
            alignment: Alignment.centerLeft,
            child: OutlinedButton.icon(
              onPressed: _deleteDeviceData,
              icon: const Icon(Icons.delete_outline),
              label: const Text('Delete on-device data'),
            ),
          ),
          const Divider(height: 40),
          Text(
            '${AppConfig.appName} · developed by ${AppConfig.developer}',
            style: theme.textTheme.bodySmall,
          ),
        ],
      ),
    );
  }
}
