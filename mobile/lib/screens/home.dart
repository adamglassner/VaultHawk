import 'package:flutter/material.dart';

import '../app_state.dart';
import '../models.dart';
import '../store.dart';
import '../theme.dart';
import '../widgets.dart';
import 'edit.dart';
import 'generator.dart';
import 'item.dart';
import 'more.dart';
import 'security.dart';

/// The unlocked app: Vault, Generator, Security and More along the bottom.
class HomeShell extends StatefulWidget {
  const HomeShell({super.key, this.initialTab = 0});
  final int initialTab;

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  late int _tab = widget.initialTab;

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: IndexedStack(index: _tab, children: const [VaultScreen(), GeneratorScreen(), SecurityScreen(), MoreScreen()]),
      floatingActionButton: _tab == 0
          ? FloatingActionButton.extended(
              onPressed: () => newItem(context),
              icon: const Icon(Icons.add_rounded),
              label: const Text('New item', style: TextStyle(fontWeight: FontWeight.w600)),
            )
          : null,
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tab,
        onDestinationSelected: (i) => setState(() => _tab = i),
        destinations: const [
          NavigationDestination(icon: Icon(Icons.shield_outlined), selectedIcon: Icon(Icons.shield_rounded), label: 'Vault'),
          NavigationDestination(icon: Icon(Icons.password_rounded), label: 'Generator'),
          NavigationDestination(icon: Icon(Icons.health_and_safety_outlined), selectedIcon: Icon(Icons.health_and_safety_rounded), label: 'Security'),
          NavigationDestination(icon: Icon(Icons.more_horiz_rounded), label: 'More'),
        ],
      ),
    );
  }
}

/// Picks a kind of item, then opens the editor.
Future<void> newItem(BuildContext context, {String? password}) async {
  final kind = await showModalBottomSheet<ItemKind>(
    context: context,
    isScrollControlled: true,
    builder: (c) => SafeArea(
      child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
        const Padding(padding: EdgeInsets.fromLTRB(20, 0, 20, 8), child: Align(alignment: Alignment.centerLeft, child: Text('New item', style: TextStyle(fontSize: 20, fontWeight: FontWeight.w700)))),
        for (final k in Kinds.all)
          ListTile(
            leading: Icon(k.icon, color: Theme.of(c).colorScheme.primary),
            title: Text(k.name),
            onTap: () => Navigator.pop(c, k.kind),
          ),
        const SizedBox(height: 8),
      ])),
    ),
  );
  if (kind == null || !context.mounted) return;
  final item = VaultItem.create(kind);
  if (password != null) item.password = password;
  await Navigator.push(context, MaterialPageRoute(builder: (_) => EditScreen(item: item, isNew: true)));
}

class VaultScreen extends StatefulWidget {
  const VaultScreen({super.key});

  @override
  State<VaultScreen> createState() => _VaultScreenState();
}

class _VaultScreenState extends State<VaultScreen> {
  String _filter = 'all';
  String _query = '';
  bool _searching = false;
  final _search = TextEditingController();

  bool _in(VaultItem i) => switch (_filter) {
        'all' => true,
        'favorites' => i.favorite,
        _ when _filter.startsWith('share:') => i.shareId == _filter.substring(6),
        _ => i.kindInfo.json == _filter,
      };

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    final all = state.items;
    final shown = all.where((i) => _in(i) && i.matches(_query)).toList();
    final chips = <(String, String, int)>[
      ('all', 'All', all.length),
      ('favorites', 'Favorites', all.where((i) => i.favorite).length),
      for (final k in Kinds.all) (k.json, k.plural, all.where((i) => i.kind == k.kind).length),
      for (final s in state.data?.shares.entries ?? <MapEntry<String, ShareState>>[]) ('share:${s.key}', s.value.name, all.where((i) => i.shareId == s.key).length),
    ].where((c) => c.$1 == 'all' || c.$3 > 0 || c.$1 == _filter).toList();

    return Scaffold(
      appBar: AppBar(
        title: _searching
            ? TextField(
                controller: _search,
                autofocus: true,
                decoration: const InputDecoration(hintText: 'Search your vault', border: InputBorder.none, filled: false),
                onChanged: (v) => setState(() => _query = v),
              )
            : const Text('Vault'),
        actions: [
          IconButton(
            tooltip: _searching ? 'Close search' : 'Search',
            icon: Icon(_searching ? Icons.close_rounded : Icons.search_rounded),
            onPressed: () => setState(() {
              _searching = !_searching;
              if (!_searching) {
                _search.clear();
                _query = '';
              }
            }),
          ),
          IconButton(tooltip: 'Lock', icon: const Icon(Icons.lock_outline_rounded), onPressed: state.lock),
        ],
      ),
      body: RefreshIndicator(
        onRefresh: () async {
          if (state.signedIn) {
            final e = await state.sync.syncNow();
            if (e != null && context.mounted) toast(context, e);
          }
        },
        child: ListView(padding: const EdgeInsets.only(bottom: 96), children: [
          const SyncBanner(),
          SizedBox(
            height: 46,
            child: ListView(scrollDirection: Axis.horizontal, padding: const EdgeInsets.symmetric(horizontal: 16), children: [
              for (final c in chips)
                Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: ChoiceChip(
                    label: Text(c.$1 == 'all' ? 'All ${c.$3}' : '${c.$2} ${c.$3}'),
                    selected: _filter == c.$1,
                    showCheckmark: false,
                    onSelected: (_) => setState(() => _filter = c.$1),
                  ),
                ),
            ]),
          ),
          const SizedBox(height: 6),
          if (shown.isEmpty)
            EmptyState(
              icon: _query.isNotEmpty ? Icons.search_off_rounded : Icons.shield_outlined,
              title: _query.isNotEmpty ? 'Nothing matches "$_query"' : (all.isEmpty ? 'Your vault is empty' : 'Nothing here yet'),
              text: _query.isNotEmpty ? 'Try another word, or search all items.' : 'Add logins, cards, notes and more with New item. Items you add on your PC show up here too.',
            )
          else
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 16),
              child: Card(
                clipBehavior: Clip.antiAlias,
                child: Column(children: [
                  for (var n = 0; n < shown.length; n++) ...[
                    if (n > 0) Divider(height: 1, indent: 72, color: cs.outlineVariant),
                    ItemTile(shown[n]),
                  ],
                ]),
              ),
            ),
        ]),
      ),
    );
  }
}

class ItemTile extends StatelessWidget {
  const ItemTile(this.item, {super.key, this.readOnly = false, this.trailing});
  final VaultItem item;
  final bool readOnly;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    final secret = item.secret;
    return ListTile(
      contentPadding: const EdgeInsets.fromLTRB(14, 4, 6, 4),
      leading: Monogram(item, size: 44),
      title: Row(children: [
        Flexible(child: Text(item.title.isEmpty ? '(untitled)' : item.title, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontWeight: FontWeight.w600))),
        if (item.favorite) const Padding(padding: EdgeInsets.only(left: 6), child: Icon(Icons.star_rounded, size: 16, color: Hawk.amber)),
        if (item.shareId != null) Padding(padding: const EdgeInsets.only(left: 6), child: Icon(Icons.group_outlined, size: 16, color: cs.onSurfaceVariant)),
      ]),
      subtitle: Text(item.subtitle, maxLines: 1, overflow: TextOverflow.ellipsis, style: TextStyle(color: cs.onSurfaceVariant)),
      trailing: trailing ??
          (secret != null
              ? IconButton(
                  tooltip: 'Copy password',
                  icon: Icon(Icons.content_copy_rounded, size: 20, color: cs.onSurfaceVariant),
                  onPressed: () {
                    state.copy(secret, secret: true);
                    toast(context, 'Password copied');
                  },
                )
              : null),
      onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => ItemScreen(item: item, readOnly: readOnly))),
    );
  }
}

/// "Synced 2 min ago" / "Sample vault" / a sync problem, above the list.
class SyncBanner extends StatelessWidget {
  const SyncBanner({super.key});

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    final d = state.data;
    late IconData icon;
    late String text;
    Color color = cs.onSurfaceVariant;
    if (state.sample) {
      icon = Icons.science_outlined;
      text = 'Sample vault: made-up items, nothing is saved. Lock to go back.';
      color = Hawk.warn;
    } else if (state.sync.isSyncing) {
      icon = Icons.sync_rounded;
      text = 'Syncing…';
    } else if (d?.needsSignIn == true) {
      icon = Icons.error_outline_rounded;
      text = 'Signed out of the server. Sign in again in More › Account & devices.';
      color = Hawk.danger;
    } else if (d?.lastError != null) {
      icon = Icons.cloud_off_rounded;
      text = 'Not synced: ${d!.lastError}';
      color = Hawk.warn;
    } else if (d?.lastSync != null) {
      icon = Icons.cloud_done_outlined;
      text = 'Synced ${relative(d!.lastSync!)}';
    } else {
      icon = Icons.cloud_outlined;
      text = 'Not synced yet. Pull down to sync.';
    }
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
      child: Row(children: [
        Icon(icon, size: 16, color: color),
        const SizedBox(width: 8),
        Expanded(child: Text(text, maxLines: 2, overflow: TextOverflow.ellipsis, style: TextStyle(fontSize: 12.5, color: color))),
      ]),
    );
  }
}

/// Used by screens that need the state's phase (kept here so tests can import one place).
bool isUnlocked(AppState s) => s.phase == Phase.unlocked;
