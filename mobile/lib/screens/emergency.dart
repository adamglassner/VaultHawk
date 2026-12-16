import 'package:flutter/material.dart';

import '../api.dart';
import '../models.dart';
import '../theme.dart';
import '../widgets.dart';
import 'home.dart';
import 'more.dart';

/// Emergency access: trusted people who can ask for your vault, and people who trust you.
class EmergencyScreen extends StatefulWidget {
  const EmergencyScreen({super.key});

  @override
  State<EmergencyScreen> createState() => _EmergencyScreenState();
}

class _EmergencyScreenState extends State<EmergencyScreen> {
  Future<Map<String, dynamic>>? _list;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final state = App.read(context);
    if (state.signedIn && _list == null) _list = state.sync.emergency();
  }

  void _reload() => setState(() => _list = App.read(context).sync.emergency());

  Future<void> _act(String id, String action, String done) async {
    if (await run(context, () => App.read(context).sync.emergencyAction(id, action), done: done)) _reload();
  }

  String _status(Map<String, dynamic> g, bool mine) {
    final available = g['available'] == true;
    return switch ('${g['status']}') {
      'invited' => mine ? 'Invited, waiting for them to accept' : 'Invited you',
      'accepted' => 'Accepted, finishing setup',
      'confirmed' => 'Ready. No request.',
      'requested' when available => 'Access granted (the waiting period is over)',
      'requested' => 'Requested access; granted ${apiDate(g['availableAt']) == null ? 'after the wait' : until(apiDate(g['availableAt'])!)} unless turned down',
      'approved' => 'Access granted',
      final s => s,
    };
  }

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    if (!state.signedIn) return Scaffold(appBar: AppBar(title: const Text('Emergency access')), body: const NeedsServer('Emergency access'));
    return Scaffold(
      appBar: AppBar(title: const Text('Emergency access')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () async {
          final r = await showDialog<(String, String, int)>(context: context, builder: (_) => const _InviteDialog());
          if (r == null || !context.mounted) return;
          if (await run(context, () => state.sync.inviteEmergency(r.$1, r.$2, r.$3), done: 'Invited ${r.$1}. They need to accept in VaultHawk.')) _reload();
        },
        icon: const Icon(Icons.person_add_alt_rounded),
        label: const Text('Add trusted contact'),
      ),
      body: RefreshIndicator(
        onRefresh: () async => _reload(),
        child: FutureBuilder<Map<String, dynamic>>(
          future: _list,
          builder: (context, snap) {
            if (snap.hasError) return ListView(children: [Hint('${snap.error}', padding: const EdgeInsets.all(20))]);
            if (!snap.hasData) return const Center(child: CircularProgressIndicator());
            List<Map<String, dynamic>> l(String k) => [for (final x in (snap.data![k] as List? ?? [])) Map<String, dynamic>.from(x as Map)];
            final trusted = l('trusted'), trustedBy = l('trustedBy');
            String accessName(Map<String, dynamic> g) => g['access'] == 'takeover' ? 'Take over' : 'View only';
            TextButton btn(String t, VoidCallback f, {bool danger = false}) =>
                TextButton(style: TextButton.styleFrom(foregroundColor: danger ? Hawk.danger : cs.primary, visualDensity: VisualDensity.compact), onPressed: f, child: Text(t));

            Widget row(Map<String, dynamic> g, bool mine) {
              final id = '${g['id']}';
              final who = mine ? '${g['grantee']}' : '${g['grantor']}';
              final status = '${g['status']}';
              final available = g['available'] == true;
              return Padding(
                padding: const EdgeInsets.fromLTRB(16, 8, 8, 8),
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(who, style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 15.5)),
                  Text('${accessName(g)} · ${g['waitDays']}-day wait · ${_status(g, mine)}', style: TextStyle(color: cs.onSurfaceVariant, height: 1.35)),
                  Wrap(children: [
                    if (mine && status == 'requested' && !available) ...[
                      btn('Approve now', () => _act(id, 'approve', '$who can open your vault now.')),
                      btn('Turn down', () => _act(id, 'reject', 'Request turned down.'), danger: true),
                    ],
                    if (mine && (status == 'approved' || (status == 'requested' && available))) btn('End access', () => _act(id, 'reject', '$who no longer has access.'), danger: true),
                    if (!mine && status == 'invited') btn('Accept', () => _act(id, 'accept', 'Accepted. $who\'s VaultHawk finishes the setup next time it syncs.')),
                    if (!mine && status == 'confirmed')
                      btn('Request access', () async {
                        if (await confirm(context, 'Request emergency access?', '$who is told, and can turn it down. If they don\'t within ${g['waitDays']} days, you get access.', 'Request', danger: false)) {
                          await _act(id, 'request', 'Requested. You\'ll get access when the waiting period is over.');
                        }
                      }),
                    if (!mine && available) ...[
                      btn('Open vault', () async {
                        try {
                          final (grantor, items) = await state.sync.openEmergencyVault(id);
                          if (context.mounted) await Navigator.push(context, MaterialPageRoute(builder: (_) => _TheirVault(grantor: grantor, items: items)));
                        } catch (e) {
                          if (context.mounted) toast(context, '$e');
                        }
                      }),
                      if (g['access'] == 'takeover')
                        btn('Take over', () async {
                          final p = await promptText(context, 'Take over $who\'s account', label: 'New account password', obscure: true, action: 'Set password',
                              help: 'Sets a new password for $who\'s VaultHawk Server account and signs their devices out. At least 10 characters.');
                          if (p == null || p.isEmpty || !context.mounted) return;
                          await run(context, () => state.sync.takeover(id, p), done: '$who\'s account now uses the new password.');
                        }, danger: true),
                    ],
                    btn('Remove', () async {
                      if (await confirm(context, 'Remove $who?', mine ? 'They can\'t ask for access anymore.' : 'You won\'t be able to ask for access anymore.', 'Remove')) {
                        await _act(id, 'remove', 'Removed.');
                      }
                    }, danger: true),
                  ]),
                ]),
              );
            }

            return ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 96), children: [
              SectionCard(title: 'People you trust', icon: Icons.health_and_safety_outlined, padding: const EdgeInsets.fromLTRB(0, 14, 0, 6), children: [
                const Hint('They can ask for access. If you don\'t turn the request down within the waiting period, they can view your vault (or take it over, if you chose that).',
                    padding: EdgeInsets.fromLTRB(16, 0, 16, 4)),
                if (trusted.isEmpty) const Hint('No one yet. Add someone who has an account on your VaultHawk Server.', padding: EdgeInsets.all(16)),
                for (final g in trusted) row(g, true),
              ]),
              const SizedBox(height: 14),
              SectionCard(title: 'People who trust you', icon: Icons.people_outline_rounded, padding: const EdgeInsets.fromLTRB(0, 14, 0, 6), children: [
                if (trustedBy.isEmpty) const Hint('No one has added you as a trusted contact.', padding: EdgeInsets.fromLTRB(16, 0, 16, 10)),
                for (final g in trustedBy) row(g, false),
              ]),
            ]);
          },
        ),
      ),
    );
  }
}

class _InviteDialog extends StatefulWidget {
  const _InviteDialog();

  @override
  State<_InviteDialog> createState() => _InviteDialogState();
}

class _InviteDialogState extends State<_InviteDialog> {
  final _user = TextEditingController();
  String _access = 'view';
  int _wait = 7;

  @override
  Widget build(BuildContext context) => AlertDialog(
        title: const Text('Add trusted contact'),
        content: SingleChildScrollView(
          child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
            const Hint('Someone with an account on your VaultHawk Server who can ask for your vault in an emergency.', padding: EdgeInsets.only(bottom: 14)),
            TextField(controller: _user, autofocus: true, autocorrect: false, decoration: const InputDecoration(labelText: 'Their username')),
            const SizedBox(height: 14),
            SegmentedButton<String>(
            showSelectedIcon: false,
              segments: const [ButtonSegment(value: 'view', label: Text('View only')), ButtonSegment(value: 'takeover', label: Text('Take over'))],
              selected: {_access},
              onSelectionChanged: (s) => setState(() => _access = s.first),
            ),
            const Hint('Take over: they can also set a new password for your account.', padding: EdgeInsets.only(top: 6, bottom: 12)),
            const Text('Waiting period', style: TextStyle(fontWeight: FontWeight.w600)),
            const SizedBox(height: 6),
            Wrap(spacing: 6, runSpacing: 6, children: [
              for (final d in [1, 3, 7, 14, 30, 90]) ChoiceChip(label: Text('$d day${d == 1 ? '' : 's'}'), selected: _wait == d, showCheckmark: false, onSelected: (_) => setState(() => _wait = d)),
            ]),
          ]),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
          FilledButton(
            style: FilledButton.styleFrom(minimumSize: const Size(0, 44)),
            onPressed: () {
              if (_user.text.trim().isNotEmpty) Navigator.pop(context, (_user.text.trim(), _access, _wait));
            },
            child: const Text('Invite'),
          ),
        ],
      );
}

/// Someone else's vault, opened with emergency access: read-only.
class _TheirVault extends StatelessWidget {
  const _TheirVault({required this.grantor, required this.items});
  final String grantor;
  final List<VaultItem> items;

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: Text("$grantor's vault")),
        body: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 32), children: [
          Hint('Read-only, with emergency access. ${items.length} item${items.length == 1 ? '' : 's'}.', padding: const EdgeInsets.only(bottom: 12)),
          if (items.isEmpty) const EmptyState(icon: Icons.shield_outlined, title: 'Their vault is empty', text: ''),
          if (items.isNotEmpty) Card(clipBehavior: Clip.antiAlias, child: Column(children: [for (final i in items) ItemTile(i, readOnly: true)])),
        ]),
      );
}
