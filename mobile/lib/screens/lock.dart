import 'package:flutter/material.dart';

import '../theme.dart';
import '../widgets.dart';

/// Locked: the account password (or a fingerprint) opens the vault saved on the phone.
class LockScreen extends StatefulWidget {
  const LockScreen({super.key});

  @override
  State<LockScreen> createState() => _LockScreenState();
}

class _LockScreenState extends State<LockScreen> {
  final _password = TextEditingController();
  bool _busy = false, _show = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted && App.read(context).settings.biometrics) _biometric();
    });
  }

  Future<void> _unlock() async {
    if (_password.text.isEmpty) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    final error = await App.read(context).unlockWithPassword(_password.text);
    if (mounted) {
      setState(() {
        _busy = false;
        _error = error;
      });
    }
  }

  Future<void> _biometric() async {
    final error = await App.read(context).unlockWithBiometrics();
    if (mounted && error != null) setState(() => _error = error);
  }

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    return Scaffold(
      backgroundColor: Hawk.ink,
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(28),
            child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              Center(child: ClipRRect(borderRadius: BorderRadius.circular(24), child: Image.asset('assets/vaulthawk.png', width: 88, height: 88))),
              const SizedBox(height: 22),
              const Text('VaultHawk is locked', textAlign: TextAlign.center, style: TextStyle(fontFamily: 'Bricolage', fontWeight: FontWeight.w800, fontSize: 28, color: Colors.white)),
              const SizedBox(height: 8),
              Text('Signed in as ${state.store.account?.username ?? ''}', textAlign: TextAlign.center, style: const TextStyle(color: Hawk.heroMuted, fontSize: 15)),
              const SizedBox(height: 28),
              Theme(
                data: hawkTheme(Brightness.dark),
                child: TextField(
                  controller: _password,
                  obscureText: !_show,
                  autocorrect: false,
                  enableSuggestions: false,
                  onSubmitted: (_) => _unlock(),
                  style: const TextStyle(color: Colors.white),
                  decoration: InputDecoration(
                    labelText: 'Account password',
                    fillColor: Hawk.inkSoft,
                    errorText: _error,
                    errorMaxLines: 3,
                    suffixIcon: IconButton(
                      tooltip: _show ? 'Hide' : 'Show',
                      icon: Icon(_show ? Icons.visibility_off_outlined : Icons.visibility_outlined),
                      onPressed: () => setState(() => _show = !_show),
                    ),
                  ),
                ),
              ),
              const SizedBox(height: 16),
              FilledButton(
                style: FilledButton.styleFrom(backgroundColor: Hawk.accentDark, foregroundColor: const Color(0xFF04272B)),
                onPressed: _busy ? null : _unlock,
                child: _busy
                    ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2.4, color: Color(0xFF04272B)))
                    : const Text('Unlock'),
              ),
              if (state.settings.biometrics) ...[
                const SizedBox(height: 12),
                OutlinedButton.icon(
                  style: OutlinedButton.styleFrom(foregroundColor: Colors.white, side: const BorderSide(color: Hawk.inkSoft, width: 1.4)),
                  onPressed: _biometric,
                  icon: const Icon(Icons.fingerprint_rounded),
                  label: Text('Unlock with ${(state.biometricName ?? 'fingerprint').toLowerCase()}'),
                ),
              ],
              const SizedBox(height: 18),
              TextButton(
                style: TextButton.styleFrom(foregroundColor: Hawk.heroMuted),
                onPressed: () async {
                  if (await confirm(context, 'Sign out of this phone?', 'Your vault is removed from this phone. It stays on your server and your other devices.', 'Sign out')) {
                    await state.signOut();
                  }
                },
                child: const Text('Sign out'),
              ),
            ]),
          ),
        ),
      ),
    );
  }
}
