import 'package:flutter/material.dart';

import '../models.dart';
import '../passwords.dart';
import '../theme.dart';
import '../widgets.dart';
import 'home.dart';

/// The Security report: weak, reused, old and breached passwords, and logins without two-step sign-in.
class SecurityScreen extends StatefulWidget {
  const SecurityScreen({super.key});

  @override
  State<SecurityScreen> createState() => _SecurityScreenState();
}

class _SecurityScreenState extends State<SecurityScreen> {
  bool _checking = false;

  Future<void> _checkBreaches(List<VaultItem> items) async {
    setState(() => _checking = true);
    final ok = await run(context, () => Breaches.check(items));
    if (mounted) {
      setState(() => _checking = false);
      if (ok) {
        final n = SecurityReport(items).breached.length;
        toast(context, n == 0 ? 'None of your passwords are in known breaches' : '$n password${n == 1 ? ' was' : 's were'} found in breaches');
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    final items = state.items;
    final r = SecurityReport(items);
    final cs = Theme.of(context).colorScheme;
    final color = r.score >= 75 ? Hawk.positive : r.score >= 55 ? Hawk.warn : Hawk.danger;

    Widget group(String title, String help, IconData icon, List<VaultItem> list, {Color? tint}) => Padding(
          padding: const EdgeInsets.only(top: 14),
          child: SectionCard(
            title: '$title (${list.length})',
            icon: icon,
            padding: const EdgeInsets.fromLTRB(0, 14, 0, 6),
            children: [
              Hint(help, padding: const EdgeInsets.fromLTRB(16, 0, 16, 6)),
              if (list.isEmpty) Padding(padding: const EdgeInsets.fromLTRB(16, 4, 16, 8), child: Row(children: [const Icon(Icons.check_circle_rounded, color: Hawk.positive, size: 18), const SizedBox(width: 8), Text('All clear', style: TextStyle(color: cs.onSurfaceVariant))])),
              for (final i in list.take(30))
                ItemTile(i, trailing: Padding(padding: const EdgeInsets.only(right: 10), child: Text(r.issues(i).first, style: TextStyle(fontSize: 12, color: tint ?? Hawk.warn, fontWeight: FontWeight.w600)))),
            ],
          ),
        );

    return Scaffold(
      appBar: AppBar(title: const Text('Security')),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 32), children: [
        Container(
          padding: const EdgeInsets.all(20),
          decoration: BoxDecoration(color: Hawk.ink, borderRadius: BorderRadius.circular(20)),
          child: Row(children: [
            SizedBox(
              width: 86,
              height: 86,
              child: Stack(alignment: Alignment.center, children: [
                SizedBox(width: 86, height: 86, child: CircularProgressIndicator(value: r.score / 100, strokeWidth: 8, color: color, backgroundColor: Hawk.inkSoft)),
                Text('${r.score}', style: const TextStyle(color: Colors.white, fontSize: 28, fontWeight: FontWeight.w800, fontFamily: 'Bricolage')),
              ]),
            ),
            const SizedBox(width: 20),
            Expanded(
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(r.rating, style: const TextStyle(color: Colors.white, fontSize: 22, fontWeight: FontWeight.w800, fontFamily: 'Bricolage')),
                const SizedBox(height: 4),
                Text(
                  r.atRisk.isEmpty ? '${r.checked.length} passwords checked. Nothing needs fixing.' : '${r.atRisk.length} of ${r.checked.length} passwords need attention.',
                  style: const TextStyle(color: Hawk.heroMuted, height: 1.35),
                ),
              ]),
            ),
          ]),
        ),
        const SizedBox(height: 12),
        OutlinedButton.icon(
          onPressed: _checking || items.isEmpty ? null : () => _checkBreaches(items),
          icon: _checking ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.travel_explore_rounded),
          label: Text(Breaches.lastChecked == null ? 'Check for breached passwords' : 'Checked for breaches ${relative(Breaches.lastChecked!)}'),
        ),
        const Hint('Only the first 5 characters of each password\'s SHA-1 hash are sent to Have I Been Pwned, never the password.', padding: EdgeInsets.fromLTRB(4, 8, 4, 0)),
        if (Breaches.lastChecked != null) group('Breached', 'Seen in data breaches. Change these first.', Icons.warning_amber_rounded, r.breached, tint: Hawk.danger),
        group('Weak', 'Easy to guess or crack. Use the generator for a new one.', Icons.lock_open_rounded, r.weak, tint: Hawk.danger),
        group('Reused', 'If one site leaks it, the others are open too.', Icons.copy_all_rounded, r.reused),
        group('Old', 'Not changed in over a year.', Icons.history_rounded, r.old),
        group('No two-step sign-in', 'Add a one-time code (or a passkey) where the site offers it.', Icons.phonelink_lock_outlined, r.no2fa, tint: cs.onSurfaceVariant),
      ]),
    );
  }
}
