import 'package:flutter/material.dart';

import '../store.dart';
import '../theme.dart';
import '../widgets.dart';
import 'home.dart';
import 'more.dart';

/// Shared collections: Family, Office… with view, edit or manage access for each person.
class SharingScreen extends StatelessWidget {
  const SharingScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    if (!state.signedIn) return Scaffold(appBar: AppBar(title: const Text('Sharing & family')), body: const NeedsServer('Sharing'));
    final shares = state.data!.shares.entries.toList()..sort((a, b) => a.value.name.toLowerCase().compareTo(b.value.name.toLowerCase()));
    return Scaffold(
      appBar: AppBar(title: const Text('Sharing & family')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () async {
          final name = await promptText(context, 'New shared collection', label: 'Name', action: 'Create', help: 'Give it a name everyone will recognize, like Family or Office.');
          if (name == null || name.isEmpty || !context.mounted) return;
          await run(context, () => state.sync.createShare(name), done: 'Created $name. Invite people, then share items into it.');
        },
        icon: const Icon(Icons.add_rounded),
        label: const Text('New collection'),
      ),
      body: shares.isEmpty
          ? const EmptyState(
              icon: Icons.family_restroom_rounded,
              title: 'No shared collections yet',
              text: 'Make one like Family or Office, invite people who have an account on your VaultHawk Server, then move items into it with Share… on an item.',
            )
          : ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 96), children: [
              for (final s in shares) ...[
                _ShareCard(id: s.key, share: s.value),
                const SizedBox(height: 14),
              ],
            ]),
    );
  }
}

class _ShareCard extends StatelessWidget {
  const _ShareCard({required this.id, required this.share});
  final String id;
  final ShareState share;

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    final items = state.items.where((i) => i.shareId == id).toList();
    final me = state.store.account!.username;
    final owner = share.role == 'owner';

    return SectionCard(
      title: share.name,
      icon: Icons.group_rounded,
      padding: const EdgeInsets.fromLTRB(0, 14, 0, 8),
      trailing: PopupMenuButton<String>(
        onSelected: (v) async {
          switch (v) {
            case 'invite':
              final r = await showDialog<(String, String)>(context: context, builder: (_) => _InviteDialog(collection: share.name));
              if (r == null || !context.mounted) return;
              await run(context, () => state.sync.invite(id, r.$1, r.$2), done: '${r.$1} can now use ${share.name}');
            case 'rename':
              final name = await promptText(context, 'Rename collection', label: 'Name', initial: share.name, action: 'Rename');
              if (name == null || name.isEmpty || !context.mounted) return;
              await run(context, () => state.sync.renameShare(id, name), done: 'Renamed');
            case 'activity':
              await Navigator.push(context, MaterialPageRoute(builder: (_) => _ActivityScreen(id: id, name: share.name)));
            case 'delete':
              if (await confirm(context, 'Delete ${share.name}?', 'Everyone else loses access. The items move back into your own vault.', 'Delete') && context.mounted) {
                await run(context, () => state.sync.deleteShare(id), done: 'Deleted ${share.name}');
              }
            case 'leave':
              if (await confirm(context, 'Leave ${share.name}?', 'Its items are removed from your devices. ${share.owner} can invite you again.', 'Leave') && context.mounted) {
                await run(context, () => state.sync.leaveShare(id), done: 'You left ${share.name}');
              }
          }
        },
        itemBuilder: (_) => [
          if (share.canManage) const PopupMenuItem(value: 'invite', child: Text('Invite someone')),
          if (share.canManage) const PopupMenuItem(value: 'rename', child: Text('Rename')),
          const PopupMenuItem(value: 'activity', child: Text('Activity')),
          PopupMenuItem(value: owner ? 'delete' : 'leave', child: Text(owner ? 'Delete collection' : 'Leave', style: const TextStyle(color: Hawk.danger))),
        ],
      ),
      children: [
        Hint('${roleName(share.role)} · owned by ${share.owner} · ${items.length} item${items.length == 1 ? '' : 's'}', padding: const EdgeInsets.fromLTRB(16, 0, 16, 8)),
        for (final m in share.members)
          ListTile(
            dense: true,
            leading: CircleAvatar(radius: 16, backgroundColor: cs.primaryContainer, child: Text(m.$1.isEmpty ? '?' : m.$1[0].toUpperCase(), style: TextStyle(color: cs.primary, fontWeight: FontWeight.w700))),
            title: Text(m.$1 == me ? '${m.$1} (you)' : m.$1, style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 14.5)),
            subtitle: Text(roleName(m.$2)),
            trailing: share.canManage && m.$2 != 'owner' && m.$1 != me
                ? PopupMenuButton<String>(
                    onSelected: (v) async {
                      if (v == 'remove') {
                        if (await confirm(context, 'Remove ${m.$1}?', '${m.$1} loses access to ${share.name}. Change any passwords they shouldn\'t know anymore.', 'Remove') && context.mounted) {
                          await run(context, () => state.sync.removeMember(id, m.$1), done: '${m.$1} no longer has access');
                        }
                      } else {
                        await run(context, () => state.sync.changeRole(id, m.$1, v), done: '${m.$1}: ${roleName(v)}');
                      }
                    },
                    itemBuilder: (_) => [
                      for (final r in ['viewer', 'editor', 'manager']) CheckedPopupMenuItem(value: r, checked: m.$2 == r, child: Text(roleName(r))),
                      const PopupMenuItem(value: 'remove', child: Text('Remove', style: TextStyle(color: Hawk.danger))),
                    ],
                  )
                : null,
          ),
        if (items.isNotEmpty) ...[
          Divider(color: cs.outlineVariant),
          for (final i in items) ItemTile(i),
        ] else
          const Hint('Nothing shared yet. Open an item and choose Share… to move it here.', padding: EdgeInsets.fromLTRB(16, 6, 16, 8)),
      ],
    );
  }
}

class _InviteDialog extends StatefulWidget {
  const _InviteDialog({required this.collection});
  final String collection;

  @override
  State<_InviteDialog> createState() => _InviteDialogState();
}

class _InviteDialogState extends State<_InviteDialog> {
  final _user = TextEditingController();
  String _role = 'editor';

  @override
  Widget build(BuildContext context) => AlertDialog(
        title: Text('Invite to ${widget.collection}'),
        content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
          const Hint('They need an account on your VaultHawk Server. Items are encrypted to them; the server can\'t read them.', padding: EdgeInsets.only(bottom: 14)),
          TextField(controller: _user, autofocus: true, autocorrect: false, decoration: const InputDecoration(labelText: 'Username')),
          const SizedBox(height: 14),
          SegmentedButton<String>(
            showSelectedIcon: false,
            segments: const [
              ButtonSegment(value: 'viewer', label: Text('View')),
              ButtonSegment(value: 'editor', label: Text('Edit')),
              ButtonSegment(value: 'manager', label: Text('Manage')),
            ],
            selected: {_role},
            onSelectionChanged: (s) => setState(() => _role = s.first),
          ),
          const Hint('Manage: can also invite and remove people.', padding: EdgeInsets.only(top: 8)),
        ]),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
          FilledButton(
            style: FilledButton.styleFrom(minimumSize: const Size(0, 44)),
            onPressed: () {
              if (_user.text.trim().isNotEmpty) Navigator.pop(context, (_user.text.trim(), _role));
            },
            child: const Text('Invite'),
          ),
        ],
      );
}

class _ActivityScreen extends StatelessWidget {
  const _ActivityScreen({required this.id, required this.name});
  final String id, name;

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    return Scaffold(
      appBar: AppBar(title: Text('$name activity')),
      body: FutureBuilder<List<Map<String, dynamic>>>(
        future: state.sync.shareActivity(id),
        builder: (context, snap) {
          if (snap.hasError) return Hint('${snap.error}', padding: const EdgeInsets.all(20));
          if (!snap.hasData) return const Center(child: CircularProgressIndicator());
          final list = snap.data!;
          if (list.isEmpty) return const EmptyState(icon: Icons.history_rounded, title: 'Nothing yet', text: 'Joins, leaves and changes show up here.');
          return ListView(children: [
            const Hint('Item contents aren\'t shown; the server can\'t read them.', padding: EdgeInsets.fromLTRB(20, 0, 20, 8)),
            for (final a in list)
              ListTile(
                leading: const Icon(Icons.schedule_rounded),
                title: Text('${a['detail']}'),
                subtitle: Text('${a['username'] ?? 'Someone'} · ${relative(DateTime.tryParse('${a['at']}')?.toLocal() ?? DateTime.now())}'),
              ),
          ]);
        },
      ),
    );
  }
}
