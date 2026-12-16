import 'package:flutter/material.dart';

import 'app_state.dart';
import 'models.dart';
import 'passwords.dart';
import 'theme.dart';

/// Makes the [AppState] available to every screen: `App.of(context)`.
class App extends InheritedNotifier<AppState> {
  const App({super.key, required AppState state, required super.child}) : super(notifier: state);

  static AppState of(BuildContext context) => context.dependOnInheritedWidgetOfExactType<App>()!.notifier!;
  static AppState read(BuildContext context) => context.getInheritedWidgetOfExactType<App>()!.notifier!;
}

void toast(BuildContext context, String message) {
  final m = ScaffoldMessenger.maybeOf(context);
  m?.hideCurrentSnackBar();
  m?.showSnackBar(SnackBar(content: Text(message, style: const TextStyle(color: Colors.white)), duration: const Duration(seconds: 3)));
}

Future<bool> confirm(BuildContext context, String title, String body, String action, {bool danger = true}) async {
  final cs = Theme.of(context).colorScheme;
  final r = await showDialog<bool>(
    context: context,
    builder: (c) => AlertDialog(
      title: Text(title),
      content: Text(body, style: TextStyle(color: cs.onSurfaceVariant, height: 1.4)),
      actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Cancel')),
        FilledButton(
          style: danger ? FilledButton.styleFrom(backgroundColor: Hawk.danger, foregroundColor: Colors.white, minimumSize: const Size(0, 44)) : FilledButton.styleFrom(minimumSize: const Size(0, 44)),
          onPressed: () => Navigator.pop(c, true),
          child: Text(action),
        ),
      ],
    ),
  );
  return r == true;
}

/// Asks for one line of text.
Future<String?> promptText(BuildContext context, String title, {String label = '', String initial = '', String action = 'Save', bool obscure = false, String? help}) {
  final ctl = TextEditingController(text: initial);
  return showDialog<String>(
    context: context,
    builder: (c) => AlertDialog(
      title: Text(title),
      content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
        if (help != null) Padding(padding: const EdgeInsets.only(bottom: 14), child: Text(help, style: TextStyle(color: Theme.of(c).colorScheme.onSurfaceVariant, height: 1.4))),
        TextField(controller: ctl, autofocus: true, obscureText: obscure, decoration: InputDecoration(labelText: label), onSubmitted: (v) => Navigator.pop(c, v.trim())),
      ]),
      actions: [
        TextButton(onPressed: () => Navigator.pop(c), child: const Text('Cancel')),
        FilledButton(style: FilledButton.styleFrom(minimumSize: const Size(0, 44)), onPressed: () => Navigator.pop(c, ctl.text.trim()), child: Text(action)),
      ],
    ),
  );
}

/// The colored tile with an item's initials.
class Monogram extends StatelessWidget {
  const Monogram(this.item, {super.key, this.size = 44});
  final VaultItem item;
  final double size;

  @override
  Widget build(BuildContext context) => Container(
        width: size,
        height: size,
        alignment: Alignment.center,
        decoration: BoxDecoration(color: hexColor(item.color), borderRadius: BorderRadius.circular(size * 0.3)),
        child: item.kind == ItemKind.login || item.title.isEmpty
            ? Text(item.monogram, style: TextStyle(color: Colors.white, fontWeight: FontWeight.w700, fontSize: size * 0.36))
            : Icon(item.kindInfo.icon, color: Colors.white, size: size * 0.5),
      );
}

/// A rounded card with an optional header.
class SectionCard extends StatelessWidget {
  const SectionCard({super.key, this.title, this.icon, this.trailing, required this.children, this.padding = const EdgeInsets.fromLTRB(16, 14, 16, 14)});
  final String? title;
  final IconData? icon;
  final Widget? trailing;
  final List<Widget> children;
  final EdgeInsets padding;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Card(
      child: Padding(
        padding: padding,
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (title != null)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Row(children: [
                if (icon != null) Padding(padding: const EdgeInsets.only(right: 8), child: Icon(icon, size: 19, color: cs.primary)),
                Expanded(child: Text(title!, style: Theme.of(context).textTheme.titleMedium)),
                if (trailing != null) trailing!,
              ]),
            ),
          ...children,
        ]),
      ),
    );
  }
}

class StrengthBar extends StatelessWidget {
  const StrengthBar(this.password, {super.key});
  final String password;

  @override
  Widget build(BuildContext context) {
    final s = Strength.rate(password);
    final cs = Theme.of(context).colorScheme;
    return Row(children: [
      for (var i = 0; i < 4; i++)
        Expanded(
          child: Container(
            height: 5,
            margin: EdgeInsets.only(right: i < 3 ? 4 : 0),
            decoration: BoxDecoration(
              color: i < (s.score == 0 ? (password.isEmpty ? 0 : 1) : s.score) ? Hawk.strength(s.score) : cs.surfaceContainerHigh,
              borderRadius: BorderRadius.circular(3),
            ),
          ),
        ),
      const SizedBox(width: 10),
      Text(s.label, style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600, color: Hawk.strength(s.score))),
    ]);
  }
}

/// Muted explanatory text.
class Hint extends StatelessWidget {
  const Hint(this.text, {super.key, this.padding = EdgeInsets.zero});
  final String text;
  final EdgeInsets padding;
  @override
  Widget build(BuildContext context) =>
      Padding(padding: padding, child: Text(text, style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant, fontSize: 13.5, height: 1.4)));
}

/// An empty list: icon, title and a line of help.
class EmptyState extends StatelessWidget {
  const EmptyState({super.key, required this.icon, required this.title, required this.text, this.action});
  final IconData icon;
  final String title, text;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 32, vertical: 48),
      child: Column(mainAxisSize: MainAxisSize.min, children: [
        Container(
          width: 72,
          height: 72,
          decoration: BoxDecoration(color: cs.primaryContainer, borderRadius: BorderRadius.circular(22)),
          child: Icon(icon, size: 34, color: cs.primary),
        ),
        const SizedBox(height: 16),
        Text(title, style: Theme.of(context).textTheme.titleLarge, textAlign: TextAlign.center),
        const SizedBox(height: 6),
        Text(text, style: TextStyle(color: cs.onSurfaceVariant, height: 1.4), textAlign: TextAlign.center),
        if (action != null) Padding(padding: const EdgeInsets.only(top: 18), child: action),
      ]),
    );
  }
}

/// Runs [work], showing its error (if any) as a toast. Returns true when it worked.
Future<bool> run(BuildContext context, Future<void> Function() work, {String? done}) async {
  try {
    await work();
    if (done != null && context.mounted) toast(context, done);
    return true;
  } catch (e) {
    if (context.mounted) toast(context, '$e'.replaceFirst('Exception: ', ''));
    return false;
  }
}

String relative(DateTime t) {
  final d = DateTime.now().difference(t);
  if (d.inMinutes < 1) return 'just now';
  if (d.inHours < 1) return '${d.inMinutes} min ago';
  final now = DateTime.now();
  if (t.year == now.year && t.month == now.month && t.day == now.day) return 'today at ${clockTime(t)}';
  final y = now.subtract(const Duration(days: 1));
  if (t.year == y.year && t.month == y.month && t.day == y.day) return 'yesterday at ${clockTime(t)}';
  return fullDate(t);
}

String until(DateTime t) {
  final d = t.difference(DateTime.now());
  if (d.isNegative) return 'expired';
  if (d.inHours < 1) return 'in ${d.inMinutes < 1 ? 1 : d.inMinutes} min';
  if (d.inDays < 1) return 'in ${d.inHours} h';
  return 'in ${(d.inHours / 24).ceil()} days';
}

String roleName(String r) => switch (r) { 'owner' => 'Owner', 'manager' => 'Can manage', 'editor' => 'Can edit', _ => 'View only' };
