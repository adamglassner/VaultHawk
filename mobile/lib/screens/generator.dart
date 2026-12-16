import 'package:flutter/material.dart';

import '../passwords.dart';
import '../theme.dart';
import '../widgets.dart';
import 'home.dart';

/// Strong passwords, passphrases and PINs. With [pick] it returns the result to the editor.
class GeneratorScreen extends StatefulWidget {
  const GeneratorScreen({super.key, this.pick = false});
  final bool pick;

  static final options = GeneratorOptions();

  @override
  State<GeneratorScreen> createState() => _GeneratorScreenState();
}

class _GeneratorScreenState extends State<GeneratorScreen> {
  GeneratorOptions get o => GeneratorScreen.options;
  late String _value = PasswordGenerator.generate(o);

  void _again() => setState(() => _value = PasswordGenerator.generate(o));

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final bits = PasswordGenerator.bits(o);
    final score = bits < 28 ? 0 : bits < 40 ? 1 : bits < 60 ? 2 : bits < 80 ? 3 : 4;
    Widget toggle(String label, bool value, void Function(bool) set) => SwitchListTile(
          title: Text(label),
          value: value,
          onChanged: (v) {
            set(v);
            _again();
          },
        );

    return Scaffold(
      appBar: AppBar(title: Text(widget.pick ? 'Generate a password' : 'Generator')),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 32), children: [
        Container(
          padding: const EdgeInsets.fromLTRB(18, 20, 18, 16),
          decoration: BoxDecoration(color: Hawk.ink, borderRadius: BorderRadius.circular(20)),
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            SelectableText(_value, textAlign: TextAlign.center, style: const TextStyle(fontFamily: 'monospace', fontSize: 21, color: Colors.white, fontWeight: FontWeight.w600, height: 1.4)),
            const SizedBox(height: 14),
            Row(mainAxisAlignment: MainAxisAlignment.center, children: [
              Icon(Icons.shield_rounded, size: 16, color: score >= 3 ? Hawk.accentDark : Hawk.amber),
              const SizedBox(width: 6),
              Text('${bits.round()} bits · ${Strength.crackTimeFor(bits)} to crack', style: const TextStyle(color: Hawk.heroMuted, fontSize: 13)),
            ]),
            const SizedBox(height: 14),
            Row(children: [
              Expanded(
                child: OutlinedButton.icon(
                  style: OutlinedButton.styleFrom(foregroundColor: Colors.white, side: const BorderSide(color: Hawk.inkSoft, width: 1.4)),
                  onPressed: _again,
                  icon: const Icon(Icons.refresh_rounded),
                  label: const Text('New'),
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: FilledButton.icon(
                  style: FilledButton.styleFrom(backgroundColor: Hawk.accentDark, foregroundColor: const Color(0xFF04272B)),
                  onPressed: () {
                    if (widget.pick) return Navigator.pop(context, _value);
                    App.read(context).copy(_value, secret: true);
                    toast(context, 'Copied');
                  },
                  icon: Icon(widget.pick ? Icons.check_rounded : Icons.content_copy_rounded),
                  label: Text(widget.pick ? 'Use it' : 'Copy'),
                ),
              ),
            ]),
          ]),
        ),
        const SizedBox(height: 16),
        SegmentedButton<GeneratorMode>(
            showSelectedIcon: false,
          segments: const [
            ButtonSegment(value: GeneratorMode.password, label: Text('Password')),
            ButtonSegment(value: GeneratorMode.passphrase, label: Text('Passphrase')),
            ButtonSegment(value: GeneratorMode.pin, label: Text('PIN')),
          ],
          selected: {o.mode},
          onSelectionChanged: (s) {
            o.mode = s.first;
            _again();
          },
        ),
        const SizedBox(height: 12),
        Card(
          child: Column(children: [
            if (o.mode == GeneratorMode.password) ...[
              _slider('Length', o.length, 8, 64, (v) => o.length = v),
              toggle('Capital letters (A–Z)', o.upper, (v) => o.upper = v),
              toggle('Small letters (a–z)', o.lower, (v) => o.lower = v),
              toggle('Numbers (0–9)', o.digits, (v) => o.digits = v),
              toggle('Symbols (!@#…)', o.symbols, (v) => o.symbols = v),
              toggle('Avoid look-alikes (I l 1 O 0)', o.avoidAmbiguous, (v) => o.avoidAmbiguous = v),
            ],
            if (o.mode == GeneratorMode.passphrase) ...[
              _slider('Words', o.words, 3, 10, (v) => o.words = v),
              toggle('Capitalize words', o.capitalize, (v) => o.capitalize = v),
              toggle('Add a number', o.includeNumber, (v) => o.includeNumber = v),
              ListTile(
                title: const Text('Between words'),
                trailing: DropdownButton<String>(
                  value: o.separator,
                  underline: const SizedBox(),
                  items: const [
                    DropdownMenuItem(value: '-', child: Text('Dash  -')),
                    DropdownMenuItem(value: ' ', child: Text('Space')),
                    DropdownMenuItem(value: '.', child: Text('Period  .')),
                    DropdownMenuItem(value: '_', child: Text('Underscore  _')),
                  ],
                  onChanged: (v) {
                    o.separator = v ?? '-';
                    _again();
                  },
                ),
              ),
            ],
            if (o.mode == GeneratorMode.pin) _slider('Digits', o.pinLength, 4, 12, (v) => o.pinLength = v),
          ]),
        ),
        if (!widget.pick) ...[
          const SizedBox(height: 14),
          OutlinedButton.icon(onPressed: () => newItem(context, password: _value), icon: const Icon(Icons.add_rounded), label: const Text('Save as a new item')),
        ],
        Hint('Made on your phone with its secure random number generator. Nothing is sent anywhere.', padding: const EdgeInsets.fromLTRB(4, 14, 4, 0)),
      ]),
    );
  }

  Widget _slider(String label, int value, int min, int max, void Function(int) set) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 10, 8, 0),
      child: Row(children: [
        SizedBox(width: 64, child: Text(label, style: const TextStyle(fontWeight: FontWeight.w600))),
        Expanded(
          child: Slider(
            value: value.toDouble().clamp(min.toDouble(), max.toDouble()),
            min: min.toDouble(),
            max: max.toDouble(),
            divisions: max - min,
            onChanged: (v) {
              set(v.round());
              _again();
            },
          ),
        ),
        SizedBox(width: 30, child: Text('$value', textAlign: TextAlign.right, style: const TextStyle(fontWeight: FontWeight.w700))),
      ]),
    );
  }
}
