import 'dart:io';
import 'dart:typed_data';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../sync.dart';
import '../theme.dart';
import '../widgets.dart';
import 'more.dart';

/// Secure send: links that expire, for a password, a note or a file. The key is in the link, not on the server.
class SendsScreen extends StatefulWidget {
  const SendsScreen({super.key});

  @override
  State<SendsScreen> createState() => _SendsScreenState();
}

class _SendsScreenState extends State<SendsScreen> {
  Future<List<SendRow>>? _list;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final state = App.read(context);
    if (state.signedIn && _list == null) _list = state.sync.sends();
  }

  void _reload() => setState(() => _list = App.read(context).sync.sends());

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final cs = Theme.of(context).colorScheme;
    if (!state.signedIn) return Scaffold(appBar: AppBar(title: const Text('Secure send')), body: const NeedsServer('Secure send'));
    return Scaffold(
      appBar: AppBar(title: const Text('Secure send')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: () async {
          await Navigator.push(context, MaterialPageRoute(builder: (_) => const NewSendScreen()));
          _reload();
        },
        icon: const Icon(Icons.add_rounded),
        label: const Text('New send'),
      ),
      body: RefreshIndicator(
        onRefresh: () async => _reload(),
        child: FutureBuilder<List<SendRow>>(
          future: _list,
          builder: (context, snap) {
            if (snap.hasError) return ListView(children: [Hint('${snap.error}', padding: const EdgeInsets.all(20))]);
            if (!snap.hasData) return const Center(child: CircularProgressIndicator());
            final sends = snap.data!..sort((a, b) => a.expired == b.expired ? b.createdAt.compareTo(a.createdAt) : (a.expired ? 1 : -1));
            if (sends.isEmpty) {
              return ListView(children: const [
                EmptyState(icon: Icons.send_outlined, title: 'No sends yet', text: 'Send a password, a note or a file with a link that stops working after a time or a number of views.'),
              ]);
            }
            return ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 96), children: [
              Card(
                clipBehavior: Clip.antiAlias,
                child: Column(children: [
                  for (final s in sends)
                    Opacity(
                      opacity: s.expired ? 0.55 : 1,
                      child: ListTile(
                        leading: Icon(s.kind == 'file' ? Icons.description_outlined : Icons.notes_rounded, color: cs.primary),
                        title: Text(s.name, style: const TextStyle(fontWeight: FontWeight.w600)),
                        subtitle: Text(
                          '${s.maxViews != null ? '${s.views} of ${s.maxViews} views' : '${s.views} view${s.views == 1 ? '' : 's'}'} · ${s.expired ? 'expired' : 'expires ${until(s.expiresAt)}'}${s.hasPassword ? ' · password' : ''}',
                          style: TextStyle(color: cs.onSurfaceVariant),
                        ),
                        trailing: IconButton(
                          tooltip: 'Delete',
                          icon: const Icon(Icons.delete_outline_rounded, color: Hawk.danger),
                          onPressed: () async {
                            if (await run(context, () => state.sync.deleteSend(s.id), done: 'Send deleted. The link no longer works.')) _reload();
                          },
                        ),
                      ),
                    ),
                ]),
              ),
              const Hint('The link to a send is only shown when you make it (the key is part of it).', padding: EdgeInsets.fromLTRB(4, 12, 4, 0)),
            ]);
          },
        ),
      ),
    );
  }
}

class NewSendScreen extends StatefulWidget {
  const NewSendScreen({super.key, this.name, this.text});
  final String? name, text;

  @override
  State<NewSendScreen> createState() => _NewSendScreenState();
}

class _NewSendScreenState extends State<NewSendScreen> {
  late final _name = TextEditingController(text: widget.name ?? '');
  late final _text = TextEditingController(text: widget.text ?? '');
  final _password = TextEditingController();
  bool _file = false, _busy = false;
  String? _fileName;
  Uint8List? _bytes;
  String _lasts = '7d';
  int? _views;
  String? _error;

  Future<void> _pick() async {
    final r = await FilePicker.platform.pickFiles(withData: true);
    final f = r?.files.single;
    if (f == null) return;
    final bytes = f.bytes ?? (f.path != null ? await File(f.path!).readAsBytes() : null);
    setState(() {
      _fileName = f.name;
      _bytes = bytes;
      if (_name.text.trim().isEmpty) _name.text = f.name;
    });
  }

  Future<void> _create() async {
    if (_name.text.trim().isEmpty) return setState(() => _error = 'Give the send a name.');
    if (_file && _bytes == null) return setState(() => _error = 'Choose a file.');
    if (!_file && _text.text.trim().isEmpty) return setState(() => _error = 'Type what to send.');
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final lasts = switch (_lasts) { '1h' => const Duration(hours: 1), '1d' => const Duration(days: 1), '30d' => const Duration(days: 30), _ => const Duration(days: 7) };
      final link = await App.read(context).sync.createSend(
            name: _name.text.trim(),
            text: _file ? null : _text.text,
            fileName: _file ? _fileName : null,
            fileBytes: _file ? _bytes : null,
            lasts: lasts,
            maxViews: _views,
            password: _password.text,
          );
      await Clipboard.setData(ClipboardData(text: link));
      if (!mounted) return;
      await showDialog(
        context: context,
        builder: (c) => AlertDialog(
          icon: const Icon(Icons.link_rounded, color: Hawk.accent),
          title: const Text('Link copied'),
          content: Column(mainAxisSize: MainAxisSize.min, children: [
            const Text('Anyone with this link can open the send until it expires. Paste it in a message. If you set a password, tell them the password a different way.', style: TextStyle(height: 1.4)),
            const SizedBox(height: 14),
            SelectableText(link, style: const TextStyle(fontFamily: 'monospace', fontSize: 12.5)),
          ]),
          actions: [FilledButton(style: FilledButton.styleFrom(minimumSize: const Size(0, 44)), onPressed: () => Navigator.pop(c), child: const Text('Done'))],
        ),
      );
      if (mounted) Navigator.pop(context);
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    const gap = SizedBox(height: 16);
    Widget label(String t) => Padding(padding: const EdgeInsets.only(bottom: 8, left: 2), child: Text(t, style: const TextStyle(fontWeight: FontWeight.w600)));
    return Scaffold(
      appBar: AppBar(title: const Text('New send')),
      body: AbsorbPointer(
        absorbing: _busy,
        child: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 40), children: [
          const Hint('Encrypted on your phone. Only people with the link can open it, and only until it expires.', padding: EdgeInsets.only(bottom: 16)),
          if (_error != null) Padding(padding: const EdgeInsets.only(bottom: 12), child: Text(_error!, style: const TextStyle(color: Hawk.danger, fontWeight: FontWeight.w600))),
          TextField(controller: _name, decoration: const InputDecoration(labelText: 'Name (only you see this)')),
          gap,
          SegmentedButton<bool>(
            showSelectedIcon: false,
            segments: const [ButtonSegment(value: false, label: Text('Text'), icon: Icon(Icons.notes_rounded)), ButtonSegment(value: true, label: Text('File'), icon: Icon(Icons.attach_file_rounded))],
            selected: {_file},
            onSelectionChanged: (s) => setState(() => _file = s.first),
          ),
          gap,
          if (!_file)
            TextField(controller: _text, minLines: 4, maxLines: 10, decoration: const InputDecoration(labelText: 'What to send', alignLabelWithHint: true))
          else
            OutlinedButton.icon(onPressed: _pick, icon: const Icon(Icons.upload_file_rounded), label: Text(_fileName ?? 'Choose a file (up to 50 MB)')),
          gap,
          label('Link expires after'),
          Wrap(spacing: 8, children: [
            for (final (v, t) in [('1h', '1 hour'), ('1d', '1 day'), ('7d', '7 days'), ('30d', '30 days')])
              ChoiceChip(label: Text(t), selected: _lasts == v, showCheckmark: false, onSelected: (_) => setState(() => _lasts = v)),
          ]),
          gap,
          label('Views'),
          Wrap(spacing: 8, children: [
            for (final (v, t) in [(null, 'No limit'), (1, '1 view'), (5, '5 views'), (10, '10 views')])
              ChoiceChip(label: Text(t), selected: _views == v, showCheckmark: false, onSelected: (_) => setState(() => _views = v)),
          ]),
          gap,
          TextField(controller: _password, obscureText: true, decoration: const InputDecoration(labelText: 'Password (optional)', helperText: 'Whoever opens the link must type it.')),
          const SizedBox(height: 24),
          FilledButton(
            onPressed: _busy ? null : _create,
            child: _busy ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2.4)) : const Text('Create link'),
          ),
        ]),
      ),
    );
  }
}
