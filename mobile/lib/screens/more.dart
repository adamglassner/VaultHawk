import 'package:flutter/material.dart';

import '../app_state.dart';
import '../models.dart';
import '../theme.dart';
import '../widgets.dart';
import 'emergency.dart';
import 'home.dart';
import 'sends.dart';
import 'sharing.dart';

class MoreScreen extends StatelessWidget {
  const MoreScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    Widget tile(IconData icon, String title, String sub, Widget screen) => ListTile(
          leading: Container(
            width: 40,
            height: 40,
            decoration: BoxDecoration(color: cs.primaryContainer, borderRadius: BorderRadius.circular(12)),
            child: Icon(icon, color: cs.primary, size: 21),
          ),
          title: Text(title, style: const TextStyle(fontWeight: FontWeight.w600)),
          subtitle: Text(sub, style: TextStyle(color: cs.onSurfaceVariant)),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => screen)),
        );
    return Scaffold(
      appBar: AppBar(title: const Text('More')),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 32), children: [
        Card(
          clipBehavior: Clip.antiAlias,
          child: Column(children: [
            tile(Icons.family_restroom_rounded, 'Sharing & family', 'Collections you share with people', const SharingScreen()),
            tile(Icons.send_outlined, 'Secure send', 'Links that expire, for text or files', const SendsScreen()),
            tile(Icons.health_and_safety_outlined, 'Emergency access', 'Trusted people who can ask for your vault', const EmergencyScreen()),
            tile(Icons.delete_outline_rounded, 'Trash', '${state.trash.length} item${state.trash.length == 1 ? '' : 's'}', const TrashScreen()),
          ]),
        ),
        const SizedBox(height: 14),
        Card(
          clipBehavior: Clip.antiAlias,
          child: Column(children: [
            tile(Icons.dns_outlined, 'Account & devices', state.signedIn ? '${state.store.account!.username} on ${Uri.parse(state.store.account!.server).host}' : 'Not signed in', const AccountScreen()),
            tile(Icons.tune_rounded, 'Settings', 'Auto-lock, fingerprint unlock, theme', const SettingsScreen()),
          ]),
        ),
        const SizedBox(height: 14),
        OutlinedButton.icon(onPressed: state.lock, icon: const Icon(Icons.lock_outline_rounded), label: Text(state.sample ? 'Close the sample vault' : 'Lock now')),
        Hint('VaultHawk for Android ${state.appVersion} · A Bytehawk Studio app', padding: const EdgeInsets.only(top: 18)),
      ]),
    );
  }
}

/// Shown instead of a page that needs VaultHawk Server, while looking at the sample vault.
class NeedsServer extends StatelessWidget {
  const NeedsServer(this.what, {super.key});
  final String what;

  @override
  Widget build(BuildContext context) => EmptyState(
        icon: Icons.dns_outlined,
        title: 'Sign in to VaultHawk Server',
        text: '$what works through VaultHawk Server, the free server you host yourself (install it from the Bytehawk Studio Launcher). Everything is encrypted on your phone before it\'s sent.',
        action: FilledButton(onPressed: App.read(context).lock, child: const Text('Close the sample and sign in')),
      );
}

class TrashScreen extends StatelessWidget {
  const TrashScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    final trash = state.trash;
    return Scaffold(
      appBar: AppBar(title: const Text('Trash'), actions: [
        if (trash.isNotEmpty)
          TextButton(
            onPressed: () async {
              if (await confirm(context, 'Empty the Trash?', '${trash.length} item${trash.length == 1 ? '' : 's'} will be deleted forever, here and on your other devices.', 'Empty Trash')) {
                await state.emptyTrash();
              }
            },
            child: const Text('Empty'),
          ),
      ]),
      body: trash.isEmpty
          ? const EmptyState(icon: Icons.delete_outline_rounded, title: 'The Trash is empty', text: 'Items you delete wait here until you empty it.')
          : ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 32), children: [
              Card(
                clipBehavior: Clip.antiAlias,
                child: Column(children: [
                  for (final i in trash)
                    ListTile(
                      leading: Monogram(i, size: 40),
                      title: Text(i.title, style: const TextStyle(fontWeight: FontWeight.w600)),
                      subtitle: Text('Deleted ${ago(i.deleted!).toLowerCase()}', style: TextStyle(color: cs.onSurfaceVariant)),
                      trailing: PopupMenuButton<String>(
                        onSelected: (v) async {
                          if (v == 'restore') {
                            await state.restore(i);
                            if (context.mounted) toast(context, 'Restored ${i.title}');
                          } else if (context.mounted && await confirm(context, 'Delete forever?', '${i.title} can\'t be brought back.', 'Delete')) {
                            await state.deleteForever(i);
                          }
                        },
                        itemBuilder: (_) => const [
                          PopupMenuItem(value: 'restore', child: Text('Restore')),
                          PopupMenuItem(value: 'delete', child: Text('Delete forever', style: TextStyle(color: Hawk.danger))),
                        ],
                      ),
                    ),
                ]),
              ),
            ]),
    );
  }
}

/// The VaultHawk Server account: sync status, devices, signing out.
class AccountScreen extends StatefulWidget {
  const AccountScreen({super.key});

  @override
  State<AccountScreen> createState() => _AccountScreenState();
}

class _AccountScreenState extends State<AccountScreen> {
  Future<Map<String, dynamic>>? _account;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final state = App.read(context);
    if (state.signedIn && _account == null) _account = state.sync.accountInfo();
  }

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    if (!state.signedIn) return Scaffold(appBar: AppBar(title: const Text('Account & devices')), body: const NeedsServer('Sync'));
    final a = state.store.account!;
    final d = state.data!;
    return Scaffold(
      appBar: AppBar(title: const Text('Account & devices')),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 32), children: [
        SectionCard(title: 'Sync', icon: Icons.cloud_sync_outlined, children: [
          Text('Signed in as ${a.username}', style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 16)),
          Text(a.server, style: TextStyle(color: cs.onSurfaceVariant)),
          const SizedBox(height: 10),
          const SyncBanner(),
          Hint('${state.items.where((i) => i.shareId == null).length} items in your vault, ${state.items.where((i) => i.shareId != null).length} in shared collections. Changes sync a few seconds after you make them, when you open the app, and every five minutes.',
              padding: const EdgeInsets.only(bottom: 12)),
          Row(children: [
            Expanded(
              child: FilledButton.icon(
                onPressed: state.sync.isSyncing
                    ? null
                    : () async {
                        final e = await state.sync.syncNow();
                        if (context.mounted) toast(context, e ?? 'Synced');
                      },
                icon: const Icon(Icons.sync_rounded),
                label: const Text('Sync now'),
              ),
            ),
          ]),
          if (d.needsSignIn) ...[
            const SizedBox(height: 10),
            OutlinedButton(
              onPressed: () async {
                await state.signOut();
              },
              child: const Text('Sign in again'),
            ),
          ],
        ]),
        const SizedBox(height: 14),
        SectionCard(title: 'Signed-in devices', icon: Icons.devices_rounded, padding: const EdgeInsets.fromLTRB(0, 14, 0, 6), children: [
          FutureBuilder<Map<String, dynamic>>(
            future: _account,
            builder: (context, snap) {
              if (snap.hasError) return Hint('${snap.error}', padding: const EdgeInsets.all(16));
              if (!snap.hasData) return const Padding(padding: EdgeInsets.all(16), child: Center(child: CircularProgressIndicator()));
              final devices = [for (final x in (snap.data!['devices'] as List? ?? [])) Map<String, dynamic>.from(x as Map)]
                ..sort((x, y) => (y['isThisDevice'] == true ? 1 : 0) - (x['isThisDevice'] == true ? 1 : 0));
              return Column(children: [
                for (final dev in devices)
                  ListTile(
                    leading: Icon('${dev['platform']}'.contains('Android') || '${dev['platform']}'.contains('iOS') ? Icons.smartphone_rounded : Icons.laptop_windows_rounded, color: cs.primary),
                    title: Text('${dev['name']}', style: const TextStyle(fontWeight: FontWeight.w600)),
                    subtitle: Text(
                      '${dev['platform']} · VaultHawk ${dev['appVersion']} · ${dev['isThisDevice'] == true ? 'this phone' : 'last seen ${relative(DateTime.tryParse('${dev['lastSeen']}')?.toLocal() ?? DateTime.now())}'}',
                      style: TextStyle(color: cs.onSurfaceVariant),
                    ),
                    trailing: dev['isThisDevice'] == true
                        ? null
                        : TextButton(
                            style: TextButton.styleFrom(foregroundColor: Hawk.danger),
                            onPressed: () async {
                              if (!await confirm(context, 'Sign out ${dev['name']}?', 'That device stops syncing until someone signs in on it again.', 'Sign out')) return;
                              if (!context.mounted) return;
                              if (await run(context, () => state.sync.signOutDevice('${dev['id']}'), done: '${dev['name']} was signed out')) {
                                setState(() => _account = state.sync.accountInfo());
                              }
                            },
                            child: const Text('Sign out'),
                          ),
                  ),
              ]);
            },
          ),
        ]),
        const SizedBox(height: 14),
        OutlinedButton.icon(
          style: OutlinedButton.styleFrom(foregroundColor: Hawk.danger),
          onPressed: () async {
            if (await confirm(context, 'Sign out of this phone?', 'Your vault is removed from this phone. It stays on your server and your other devices.', 'Sign out')) {
              await state.signOut();
            }
          },
          icon: const Icon(Icons.logout_rounded),
          label: const Text('Sign out of this phone'),
        ),
      ]),
    );
  }
}

class SettingsScreen extends StatelessWidget {
  const SettingsScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final s = state.settings;
    String lockName(int m) => switch (m) { 0 => 'When I leave the app', -1 => 'Never', 1 => 'After 1 minute', _ => 'After $m minutes' };
    String clipName(int x) => x == 0 ? 'Never' : x < 60 ? 'After $x seconds' : 'After ${x ~/ 60} minutes';

    Future<void> pick<T>(String title, List<(T, String)> options, T current, void Function(T) set) async {
      final v = await showModalBottomSheet<T>(
        context: context,
        isScrollControlled: true,
        builder: (c) => SafeArea(
          child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
            Padding(padding: const EdgeInsets.fromLTRB(20, 0, 20, 8), child: Align(alignment: Alignment.centerLeft, child: Text(title, style: const TextStyle(fontSize: 20, fontWeight: FontWeight.w700)))),
            for (final o in options) RadioListTile<T>(value: o.$1, groupValue: current, title: Text(o.$2), onChanged: (x) => Navigator.pop(c, x)),
            const SizedBox(height: 8),
          ])),
        ),
      );
      if (v != null) {
        set(v);
        await state.saveSettings();
      }
    }

    return Scaffold(
      appBar: AppBar(title: const Text('Settings')),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 32), children: [
        Card(
          clipBehavior: Clip.antiAlias,
          child: Column(children: [
            ListTile(
              leading: const Icon(Icons.lock_clock_outlined),
              title: const Text('Lock VaultHawk'),
              subtitle: Text(lockName(s.autoLockMinutes)),
              onTap: () => pick<int>('Lock VaultHawk', [(0, lockName(0)), (1, lockName(1)), (5, lockName(5)), (15, lockName(15)), (60, lockName(60)), (-1, lockName(-1))], s.autoLockMinutes, (v) => s.autoLockMinutes = v),
            ),
            SwitchListTile(
              secondary: const Icon(Icons.fingerprint_rounded),
              title: Text('Unlock with ${(state.biometricName ?? 'fingerprint').toLowerCase()}'),
              subtitle: Text(state.biometricName == null
                  ? 'Set up a fingerprint or face unlock in Android settings first.'
                  : state.sample
                      ? 'Sign in to use this.'
                      : 'Open your vault with your fingerprint or face instead of typing your account password.'),
              value: s.biometrics,
              onChanged: state.biometricName == null || state.sample ? null : (v) => state.setBiometrics(v),
            ),
            ListTile(
              leading: const Icon(Icons.content_paste_off_rounded),
              title: const Text('Clear copied passwords'),
              subtitle: Text(clipName(s.clipboardSeconds)),
              onTap: () => pick<int>('Clear copied passwords', [(15, clipName(15)), (30, clipName(30)), (60, clipName(60)), (120, clipName(120)), (0, clipName(0))], s.clipboardSeconds, (v) => s.clipboardSeconds = v),
            ),
            ListTile(
              leading: const Icon(Icons.dark_mode_outlined),
              title: const Text('Theme'),
              subtitle: Text(switch (s.theme) { 'light' => 'Light', 'dark' => 'Dark', _ => 'Same as Android' }),
              onTap: () => pick<String>('Theme', [('system', 'Same as Android'), ('light', 'Light'), ('dark', 'Dark')], s.theme, (v) => s.theme = v),
            ),
          ]),
        ),
        Hint('VaultHawk keeps your vault on this phone encrypted with AES-256-GCM. Your account password and its key never leave the phone; VaultHawk Server only stores data it can\'t read.',
            padding: const EdgeInsets.fromLTRB(4, 14, 4, 0)),
      ]),
    );
  }
}

/// For tests: the phase as text.
String phaseName(AppState s) => s.phase.name;
