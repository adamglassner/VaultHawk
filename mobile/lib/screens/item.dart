import 'dart:async';

import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';

import '../models.dart';
import '../passwords.dart';
import '../theme.dart';
import '../widgets.dart';
import 'edit.dart';
import 'sends.dart';

/// One item: copy what you need, see the one-time code, and edit, share, send or trash it.
class ItemScreen extends StatelessWidget {
  const ItemScreen({super.key, required this.item, this.readOnly = false});
  final VaultItem item;

  /// Someone else's vault (emergency access): look and copy only.
  final bool readOnly;

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    // Show the current copy (it may have changed through sync or an edit).
    final it = readOnly ? item : (state.find(item.id) ?? item);
    final cs = Theme.of(context).colorScheme;
    final editable = !readOnly && state.canEdit(it);
    final share = state.share(it.shareId);

    Future<void> moveTo() async {
      if (!state.signedIn) return toast(context, 'Sharing works when you sign in to VaultHawk Server.');
      final shares = state.data!.shares.entries.where((e) => e.value.canEdit).toList();
      final picked = await showModalBottomSheet<String>(
        context: context,
        isScrollControlled: true,
        builder: (c) => SafeArea(
          child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
            const Padding(padding: EdgeInsets.fromLTRB(20, 0, 20, 8), child: Align(alignment: Alignment.centerLeft, child: Text('Move to', style: TextStyle(fontSize: 20, fontWeight: FontWeight.w700)))),
            RadioListTile<String>(value: '', groupValue: it.shareId ?? '', title: const Text('Only me (my vault)'), onChanged: (v) => Navigator.pop(c, v)),
            for (final s in shares) RadioListTile<String>(value: s.key, groupValue: it.shareId ?? '', title: Text(s.value.name), subtitle: Text('${s.value.members.length} members'), onChanged: (v) => Navigator.pop(c, v)),
            if (shares.isEmpty) const Hint('No shared collections yet. Make one in More › Sharing & family.', padding: EdgeInsets.fromLTRB(20, 4, 20, 12)),
            const SizedBox(height: 8),
          ])),
        ),
      );
      if (picked == null || picked == (it.shareId ?? '')) return;
      await state.moveToShare(it, picked.isEmpty ? null : picked);
      if (context.mounted) toast(context, picked.isEmpty ? 'Moved back to your own vault' : 'Shared in ${state.share(picked)?.name}');
    }

    return Scaffold(
      appBar: AppBar(
        title: const Text(''),
        actions: [
          if (!readOnly)
            IconButton(
              tooltip: it.favorite ? 'Remove from favorites' : 'Add to favorites',
              icon: Icon(it.favorite ? Icons.star_rounded : Icons.star_outline_rounded, color: it.favorite ? Hawk.amber : null),
              onPressed: editable ? () => state.toggleFavorite(it) : null,
            ),
          if (editable)
            IconButton(
              tooltip: 'Edit',
              icon: const Icon(Icons.edit_outlined),
              onPressed: () => Navigator.push(context, MaterialPageRoute(builder: (_) => EditScreen(item: it.clone()))),
            ),
          if (!readOnly)
            PopupMenuButton<String>(
              onSelected: (v) async {
                switch (v) {
                  case 'move':
                    await moveTo();
                  case 'send':
                    if (!state.signedIn) return toast(context, 'Secure send works when you sign in to VaultHawk Server.');
                    await Navigator.push(context, MaterialPageRoute(builder: (_) => NewSendScreen(name: it.title, text: sendText(it))));
                  case 'trash':
                    if (await confirm(context, 'Move to Trash?', '${it.title} goes to the Trash. You can restore it from there.', 'Move to Trash')) {
                      await state.moveToTrash(it);
                      if (context.mounted) {
                        Navigator.pop(context);
                        toast(context, 'Moved to Trash');
                      }
                    }
                }
              },
              itemBuilder: (_) => [
                if (editable) const PopupMenuItem(value: 'move', child: ListTile(leading: Icon(Icons.group_outlined), title: Text('Share…'))),
                const PopupMenuItem(value: 'send', child: ListTile(leading: Icon(Icons.send_outlined), title: Text('Secure send…'))),
                if (editable) const PopupMenuItem(value: 'trash', child: ListTile(leading: Icon(Icons.delete_outline_rounded, color: Hawk.danger), title: Text('Move to Trash'))),
              ],
            ),
        ],
      ),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 0, 16, 32), children: [
        Row(children: [
          Monogram(it, size: 60),
          const SizedBox(width: 16),
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(it.title.isEmpty ? '(untitled)' : it.title, style: Theme.of(context).textTheme.headlineSmall),
              const SizedBox(height: 3),
              Text([it.kindInfo.name, if (share != null) share.name else if (!readOnly) it.folder].join(' · '), style: TextStyle(color: cs.onSurfaceVariant)),
            ]),
          ),
        ]),
        if (share != null && !share.canEdit)
          Container(
            margin: const EdgeInsets.only(top: 14),
            padding: const EdgeInsets.all(12),
            decoration: BoxDecoration(color: cs.primaryContainer, borderRadius: BorderRadius.circular(12)),
            child: Text('You can view and copy this item. ${share.owner} shares it with view-only access.', style: TextStyle(color: cs.onPrimaryContainer)),
          ),
        const SizedBox(height: 18),
        SectionCard(padding: const EdgeInsets.symmetric(vertical: 4), children: [
          if (it.kind == ItemKind.login) ...[
            if ((it.username ?? '').isNotEmpty) ValueRow(label: 'Username', value: it.username!),
            if ((it.password ?? '').isNotEmpty) ValueRow(label: 'Password', value: it.password!, secret: true, monospace: true, showStrength: true),
            if ((it.totpSecret ?? '').isNotEmpty) TotpRow(secret: it.totpSecret!),
            if ((it.website ?? '').isNotEmpty) ValueRow(label: 'Website', value: it.website!, link: true),
            if (it.passkeyCount > 0) ValueRow(label: 'Passkey', value: it.passkeyCount == 1 ? 'Saved for this login' : '${it.passkeyCount} saved for this login', copyable: false),
          ],
          for (final f in it.fields.where((f) => f.value.isNotEmpty)) ValueRow(label: f.label, value: f.value, secret: f.secret, monospace: f.monospace),
          if (it.kind != ItemKind.note && it.fields.every((f) => f.value.isEmpty) && (it.kind != ItemKind.login || ((it.username ?? '') + (it.password ?? '') + (it.website ?? '')).isEmpty))
            const Hint('Nothing filled in yet.', padding: EdgeInsets.all(16)),
        ]),
        if (it.notes.isNotEmpty) ...[
          const SizedBox(height: 14),
          SectionCard(title: 'Notes', icon: Icons.notes_rounded, children: [SelectableText(it.notes, style: const TextStyle(height: 1.45))]),
        ],
        if (it.passwordHistory.isNotEmpty) ...[
          const SizedBox(height: 14),
          SectionCard(title: 'Password history', icon: Icons.history_rounded, padding: const EdgeInsets.fromLTRB(0, 14, 0, 4), children: [
            for (final h in it.passwordHistory)
              ValueRow(label: 'Replaced ${parseDate(h['Replaced']) == null ? '' : ago(parseDate(h['Replaced'])!).toLowerCase()}', value: '${h['Password']}', secret: true, monospace: true),
          ]),
        ],
        const SizedBox(height: 16),
        Hint('Created ${fullDate(it.created)}\nLast changed ${fullDate(it.modified)}', padding: const EdgeInsets.symmetric(horizontal: 4)),
      ]),
    );
  }
}

/// What a secure send from an item contains.
String sendText(VaultItem it) => [
      if ((it.website ?? '').isNotEmpty) 'Website: ${it.website}',
      if ((it.username ?? '').isNotEmpty) 'Username: ${it.username}',
      if ((it.password ?? '').isNotEmpty) 'Password: ${it.password}',
      for (final f in it.fields.where((f) => f.value.isNotEmpty)) '${f.label}: ${f.value}',
      if (it.notes.isNotEmpty) '\n${it.notes}',
    ].join('\n');

/// A labeled value with copy (and show/hide for secrets).
class ValueRow extends StatefulWidget {
  const ValueRow({super.key, required this.label, required this.value, this.secret = false, this.monospace = false, this.link = false, this.showStrength = false, this.copyable = true});
  final String label, value;
  final bool secret, monospace, link, showStrength, copyable;

  @override
  State<ValueRow> createState() => _ValueRowState();
}

class _ValueRowState extends State<ValueRow> {
  bool _shown = false;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final hidden = widget.secret && !_shown;
    final style = TextStyle(fontSize: 15.5, fontFamily: widget.monospace && !hidden ? 'monospace' : null, color: widget.link ? cs.primary : cs.onSurface, height: 1.35);
    return InkWell(
      onTap: widget.copyable ? _copy : null,
      child: Padding(
        padding: const EdgeInsets.fromLTRB(16, 10, 6, 10),
        child: Row(crossAxisAlignment: CrossAxisAlignment.center, children: [
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(widget.label, style: TextStyle(fontSize: 12.5, color: cs.onSurfaceVariant, fontWeight: FontWeight.w600)),
              const SizedBox(height: 3),
              Text(hidden ? '•' * widget.value.length.clamp(8, 16) : widget.value, style: style),
              if (widget.showStrength) Padding(padding: const EdgeInsets.only(top: 8, right: 40), child: StrengthBar(widget.value)),
            ]),
          ),
          if (widget.secret)
            IconButton(
              tooltip: _shown ? 'Hide' : 'Show',
              icon: Icon(_shown ? Icons.visibility_off_outlined : Icons.visibility_outlined, size: 21),
              onPressed: () => setState(() => _shown = !_shown),
            ),
          if (widget.link)
            IconButton(
              tooltip: 'Open',
              icon: const Icon(Icons.open_in_new_rounded, size: 21),
              onPressed: () {
                final u = widget.value.contains('://') ? widget.value : 'https://${widget.value}';
                launchUrl(Uri.parse(u), mode: LaunchMode.externalApplication);
              },
            ),
          if (widget.copyable) IconButton(tooltip: 'Copy ${widget.label.toLowerCase()}', icon: const Icon(Icons.content_copy_rounded, size: 20), onPressed: _copy),
        ]),
      ),
    );
  }

  void _copy() {
    App.read(context).copy(widget.value, secret: widget.secret);
    toast(context, '${widget.label} copied');
  }
}

/// The live one-time code with a countdown.
class TotpRow extends StatefulWidget {
  const TotpRow({super.key, required this.secret});
  final String secret;

  @override
  State<TotpRow> createState() => _TotpRowState();
}

class _TotpRowState extends State<TotpRow> {
  String? _code;
  int _left = Totp.secondsLeft;
  Timer? _t;

  @override
  void initState() {
    super.initState();
    _tick();
    _t = Timer.periodic(const Duration(seconds: 1), (_) => _tick());
  }

  Future<void> _tick() async {
    final c = await Totp.now(widget.secret);
    if (mounted) {
      setState(() {
        _code = c;
        _left = Totp.secondsLeft;
      });
    }
  }

  @override
  void dispose() {
    _t?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final code = _code;
    return InkWell(
      onTap: code == null ? null : () => _copy(code),
      child: Padding(
        padding: const EdgeInsets.fromLTRB(16, 10, 6, 10),
        child: Row(children: [
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('One-time code', style: TextStyle(fontSize: 12.5, color: cs.onSurfaceVariant, fontWeight: FontWeight.w600)),
              const SizedBox(height: 3),
              Text(code == null ? "This setup key isn't valid" : Totp.pretty(code),
                  style: TextStyle(fontSize: code == null ? 15 : 22, fontWeight: FontWeight.w700, letterSpacing: 1.5, color: code == null ? Hawk.danger : cs.primary, fontFamily: 'monospace')),
            ]),
          ),
          SizedBox(
            width: 30,
            height: 30,
            child: Stack(alignment: Alignment.center, children: [
              CircularProgressIndicator(value: _left / Totp.period, strokeWidth: 3, color: _left <= 5 ? Hawk.danger : cs.primary, backgroundColor: cs.surfaceContainerHigh),
              Text('$_left', style: const TextStyle(fontSize: 11, fontWeight: FontWeight.w700)),
            ]),
          ),
          const SizedBox(width: 6),
          IconButton(tooltip: 'Copy code', icon: const Icon(Icons.content_copy_rounded, size: 20), onPressed: code == null ? null : () => _copy(code)),
        ]),
      ),
    );
  }

  void _copy(String code) {
    App.read(context).copy(code, secret: true);
    toast(context, 'Code copied');
  }
}
