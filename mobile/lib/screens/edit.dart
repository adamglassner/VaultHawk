import 'package:flutter/material.dart';

import '../models.dart';
import '../passwords.dart';
import '../theme.dart';
import '../widgets.dart';
import 'generator.dart';

/// Adding or editing an item. Works on a copy; Save puts it in the vault (and syncs it).
class EditScreen extends StatefulWidget {
  const EditScreen({super.key, required this.item, this.isNew = false});
  final VaultItem item;
  final bool isNew;

  @override
  State<EditScreen> createState() => _EditScreenState();
}

class _FieldEdit {
  _FieldEdit(Field f) : label = TextEditingController(text: f.label), value = TextEditingController(text: f.value), secret = f.secret, monospace = f.monospace;
  final TextEditingController label, value;
  bool secret, monospace, shown = false;
  Field get field => Field(label.text.trim(), value.text, secret: secret, monospace: monospace);
}

class _EditScreenState extends State<EditScreen> {
  late final VaultItem _item = widget.item;
  late final String? _oldPassword = widget.item.password;
  late final _title = TextEditingController(text: _item.title);
  late final _website = TextEditingController(text: _item.website ?? '');
  late final _username = TextEditingController(text: _item.username ?? '');
  late final _password = TextEditingController(text: _item.password ?? '');
  late final _totp = TextEditingController(text: _item.totpSecret ?? '');
  late final _notes = TextEditingController(text: _item.notes);
  late final _folder = TextEditingController(text: _item.folder);
  late final List<_FieldEdit> _fields = [for (final f in _item.fields) _FieldEdit(f)];
  bool _showPassword = false;
  String? _error;

  bool get _login => _item.kind == ItemKind.login;

  @override
  void initState() {
    super.initState();
    _password.addListener(() => setState(() {}));
  }

  Future<void> _save() async {
    final state = App.read(context);
    if (_title.text.trim().isEmpty) return setState(() => _error = 'Give it a name.');
    String? totp;
    if (_totp.text.trim().isNotEmpty) {
      try {
        totp = Totp.normalize(_totp.text);
      } on FormatException catch (e) {
        return setState(() => _error = e.message);
      }
    }
    _item
      ..title = _title.text.trim()
      ..notes = _notes.text
      ..folder = _folder.text.trim().isEmpty ? 'Personal' : _folder.text.trim()
      ..fields = [for (final f in _fields) if (f.label.text.trim().isNotEmpty || f.value.text.isNotEmpty) f.field];
    if (_login) {
      _item
        ..website = _website.text.trim()
        ..username = _username.text.trim()
        ..password = _password.text
        ..totpSecret = totp;
    }
    _item.touch(previousPassword: widget.isNew ? null : _oldPassword, isNew: widget.isNew);
    await state.upsert(_item);
    if (mounted) {
      Navigator.pop(context);
      toast(context, widget.isNew ? 'Added ${_item.title}' : 'Saved');
    }
  }

  Future<void> _generate(TextEditingController into) async {
    final p = await Navigator.push<String>(context, MaterialPageRoute(builder: (_) => const GeneratorScreen(pick: true)));
    if (p != null) setState(() => into.text = p);
  }

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    const gap = SizedBox(height: 14);
    return Scaffold(
      appBar: AppBar(
        title: Text(widget.isNew ? 'New ${_item.kindInfo.name.toLowerCase()}' : 'Edit'),
        actions: [Padding(padding: const EdgeInsets.only(right: 12), child: FilledButton(style: FilledButton.styleFrom(minimumSize: const Size(0, 40)), onPressed: _save, child: const Text('Save')))],
      ),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 40), children: [
        if (_error != null) Padding(padding: const EdgeInsets.only(bottom: 12), child: Text(_error!, style: const TextStyle(color: Hawk.danger, fontWeight: FontWeight.w600))),
        TextField(controller: _title, autofocus: widget.isNew, textCapitalization: TextCapitalization.words, decoration: const InputDecoration(labelText: 'Name')),
        if (_login) ...[
          gap,
          TextField(controller: _website, keyboardType: TextInputType.url, autocorrect: false, decoration: const InputDecoration(labelText: 'Website', hintText: 'https://example.com')),
          gap,
          TextField(controller: _username, autocorrect: false, keyboardType: TextInputType.emailAddress, decoration: const InputDecoration(labelText: 'Username or email')),
          gap,
          TextField(
            controller: _password,
            obscureText: !_showPassword,
            autocorrect: false,
            enableSuggestions: false,
            style: const TextStyle(fontFamily: 'monospace'),
            decoration: InputDecoration(
              labelText: 'Password',
              suffixIcon: Row(mainAxisSize: MainAxisSize.min, children: [
                IconButton(tooltip: _showPassword ? 'Hide' : 'Show', icon: Icon(_showPassword ? Icons.visibility_off_outlined : Icons.visibility_outlined), onPressed: () => setState(() => _showPassword = !_showPassword)),
                IconButton(tooltip: 'Generate a password', icon: const Icon(Icons.auto_awesome_rounded), onPressed: () => _generate(_password)),
              ]),
            ),
          ),
          if (_password.text.isNotEmpty) Padding(padding: const EdgeInsets.fromLTRB(4, 8, 4, 0), child: StrengthBar(_password.text)),
          gap,
          TextField(controller: _totp, autocorrect: false, decoration: const InputDecoration(labelText: 'One-time code setup key (optional)', helperText: 'The key or otpauth:// link a site shows when you turn on two-step sign-in.', helperMaxLines: 2)),
        ],
        for (var n = 0; n < _fields.length; n++) ...[gap, _fieldEditor(n, cs)],
        gap,
        Align(
          alignment: Alignment.centerLeft,
          child: TextButton.icon(
            onPressed: () => setState(() => _fields.add(_FieldEdit(Field('', '')))),
            icon: const Icon(Icons.add_rounded),
            label: const Text('Add a field'),
          ),
        ),
        gap,
        TextField(controller: _notes, minLines: 3, maxLines: 10, decoration: const InputDecoration(labelText: 'Notes', alignLabelWithHint: true)),
        gap,
        TextField(controller: _folder, textCapitalization: TextCapitalization.words, decoration: const InputDecoration(labelText: 'Folder')),
      ]),
    );
  }

  Widget _fieldEditor(int n, ColorScheme cs) {
    final f = _fields[n];
    final custom = !Kinds.template(_item.kind).any((t) => t.label == f.label.text);
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      if (custom)
        Padding(
          padding: const EdgeInsets.only(bottom: 8),
          child: TextField(controller: f.label, decoration: const InputDecoration(labelText: 'Field name', isDense: true)),
        ),
      TextField(
        controller: f.value,
        obscureText: f.secret && !f.shown && !f.field.multiline,
        minLines: f.field.multiline ? 3 : 1,
        maxLines: f.field.multiline ? 8 : 1,
        autocorrect: !f.secret,
        style: TextStyle(fontFamily: f.monospace ? 'monospace' : null),
        decoration: InputDecoration(
          labelText: custom ? 'Value' : f.label.text,
          suffixIcon: Row(mainAxisSize: MainAxisSize.min, children: [
            if (f.secret && !f.field.multiline)
              IconButton(icon: Icon(f.shown ? Icons.visibility_off_outlined : Icons.visibility_outlined), onPressed: () => setState(() => f.shown = !f.shown)),
            if (f.label.text == 'Password') IconButton(tooltip: 'Generate a password', icon: const Icon(Icons.auto_awesome_rounded), onPressed: () => _generate(f.value)),
            PopupMenuButton<String>(
              icon: const Icon(Icons.more_vert_rounded),
              onSelected: (v) => setState(() {
                if (v == 'secret') f.secret = !f.secret;
                if (v == 'remove') _fields.removeAt(n);
              }),
              itemBuilder: (_) => [
                CheckedPopupMenuItem(value: 'secret', checked: f.secret, child: const Text('Hide (secret)')),
                const PopupMenuItem(value: 'remove', child: Text('Remove field')),
              ],
            ),
          ]),
        ),
      ),
    ]);
  }
}
