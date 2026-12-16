import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../app_state.dart';
import '../sync.dart';
import '../theme.dart';
import '../widgets.dart';

/// First start: sign in to VaultHawk Server, create an account, or look around the sample vault.
class WelcomeScreen extends StatelessWidget {
  const WelcomeScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final state = App.of(context);
    return Scaffold(
      backgroundColor: Hawk.ink,
      body: SafeArea(
        child: LayoutBuilder(
          builder: (context, box) => SingleChildScrollView(
            child: ConstrainedBox(
              constraints: BoxConstraints(minHeight: box.maxHeight),
              child: Padding(
                padding: const EdgeInsets.fromLTRB(28, 24, 28, 24),
                child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                  const SizedBox(height: 36),
                  Center(child: ClipRRect(borderRadius: BorderRadius.circular(28), child: Image.asset('assets/vaulthawk.png', width: 112, height: 112))),
                  const SizedBox(height: 26),
                  const Text('VaultHawk',
                      textAlign: TextAlign.center, style: TextStyle(fontFamily: 'Bricolage', fontWeight: FontWeight.w800, fontSize: 40, color: Colors.white, letterSpacing: -0.6)),
                  const SizedBox(height: 10),
                  const Text('Your passwords, cards and notes on your phone, end-to-end encrypted and synced with VaultHawk on your PC.',
                      textAlign: TextAlign.center, style: TextStyle(color: Hawk.heroMuted, fontSize: 16, height: 1.45)),
                  const SizedBox(height: 30),
                  for (final (icon, text) in [
                    (Icons.lock_outline_rounded, 'Locked on your phone with AES-256. Unlock with your fingerprint.'),
                    (Icons.dns_outlined, 'Syncs through your own VaultHawk Server. It never sees your data.'),
                    (Icons.family_restroom_rounded, 'Shared family collections, Secure Send and emergency access.'),
                  ])
                    Padding(
                      padding: const EdgeInsets.only(bottom: 14),
                      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                        Container(
                          width: 34,
                          height: 34,
                          decoration: BoxDecoration(color: Hawk.inkSoft, borderRadius: BorderRadius.circular(10)),
                          child: Icon(icon, size: 19, color: Hawk.accentDark),
                        ),
                        const SizedBox(width: 14),
                        Expanded(child: Padding(padding: const EdgeInsets.only(top: 7), child: Text(text, style: const TextStyle(color: Colors.white, fontSize: 14.5, height: 1.35)))),
                      ]),
                    ),
                  const SizedBox(height: 26),
                  FilledButton(
                    style: FilledButton.styleFrom(backgroundColor: Hawk.accentDark, foregroundColor: const Color(0xFF04272B)),
                    onPressed: () => Navigator.push(context, MaterialPageRoute(builder: (_) => const SignInScreen())),
                    child: const Text('Sign in'),
                  ),
                  const SizedBox(height: 12),
                  OutlinedButton(
                    style: OutlinedButton.styleFrom(foregroundColor: Colors.white, side: const BorderSide(color: Hawk.inkSoft, width: 1.4)),
                    onPressed: () => Navigator.push(context, MaterialPageRoute(builder: (_) => const SignInScreen(create: true))),
                    child: const Text('Create an account'),
                  ),
                  const SizedBox(height: 6),
                  TextButton(
                    style: TextButton.styleFrom(foregroundColor: Hawk.heroMuted),
                    onPressed: state.openSample,
                    child: const Text('Look around the sample vault'),
                  ),
                ]),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// Sign in to (or create an account on) your VaultHawk Server.
class SignInScreen extends StatefulWidget {
  const SignInScreen({super.key, this.create = false, this.recover = false});
  final bool create;
  final bool recover;

  @override
  State<SignInScreen> createState() => _SignInScreenState();
}

class _SignInScreenState extends State<SignInScreen> {
  final _server = TextEditingController(text: 'http://');
  final _user = TextEditingController();
  final _password = TextEditingController();
  final _confirm = TextEditingController();
  final _invite = TextEditingController();
  final _recovery = TextEditingController();
  bool _busy = false, _show = false;
  String? _error;

  String get _title => widget.recover ? 'Use your recovery key' : widget.create ? 'Create an account' : 'Sign in';

  Future<void> _go() async {
    final state = App.read(context);
    setState(() => _error = null);
    if (_user.text.trim().isEmpty || _password.text.isEmpty) return setState(() => _error = 'Enter your username and password.');
    if ((widget.create || widget.recover) && _password.text != _confirm.text) return setState(() => _error = "The passwords don't match.");
    setState(() => _busy = true);
    try {
      final SignInResult r;
      if (widget.recover) {
        r = await Accounts.recover(_server.text, _user.text, _recovery.text, _password.text, appVersion: state.appVersion);
      } else {
        r = await Accounts.signIn(_server.text, _user.text, _password.text, create: widget.create, invite: _invite.text, appVersion: state.appVersion);
      }
      await state.signedInWith(r);
      if (!mounted) return;
      if (r.recoveryKey != null) await _showRecovery(r.recoveryKey!);
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _showRecovery(String key) => showDialog(
        context: context,
        barrierDismissible: false,
        builder: (c) => AlertDialog(
          icon: const Icon(Icons.key_rounded, color: Hawk.accent),
          title: const Text('Save your recovery key'),
          content: Column(mainAxisSize: MainAxisSize.min, children: [
            const Text('If you forget your account password, this key is the only way back into your vault. Write it down and keep it somewhere safe. It won\'t be shown again.',
                style: TextStyle(height: 1.4)),
            const SizedBox(height: 16),
            SelectableText(key, textAlign: TextAlign.center, style: const TextStyle(fontFamily: 'monospace', fontSize: 17, fontWeight: FontWeight.w700, letterSpacing: 0.5)),
          ]),
          actions: [
            TextButton(onPressed: () => Clipboard.setData(ClipboardData(text: key)), child: const Text('Copy')),
            FilledButton(style: FilledButton.styleFrom(minimumSize: const Size(0, 44)), onPressed: () => Navigator.pop(c), child: const Text("I've saved it")),
          ],
        ),
      );

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    InputDecoration dec(String label, {String? help, Widget? suffix}) => InputDecoration(labelText: label, helperText: help, helperMaxLines: 3, suffixIcon: suffix);
    final eye = IconButton(
      tooltip: _show ? 'Hide' : 'Show',
      icon: Icon(_show ? Icons.visibility_off_outlined : Icons.visibility_outlined),
      onPressed: () => setState(() => _show = !_show),
    );
    return Scaffold(
      appBar: AppBar(title: Text(_title)),
      body: AbsorbPointer(
        absorbing: _busy,
        child: ListView(padding: const EdgeInsets.fromLTRB(20, 8, 20, 32), children: [
          Hint(
            widget.recover
                ? 'Your recovery key opens your vault, and you choose a new account password. Your other devices will need the new password.'
                : widget.create
                    ? 'Make an account on your VaultHawk Server. Its account password is separate from your PC vault\'s master password, and you\'ll use it on every device.'
                    : 'Use the account you made in VaultHawk for Windows (Devices & sync).',
            padding: const EdgeInsets.only(bottom: 18),
          ),
          if (_error != null)
            Container(
              margin: const EdgeInsets.only(bottom: 16),
              padding: const EdgeInsets.all(14),
              decoration: BoxDecoration(color: Hawk.danger.withValues(alpha: 0.1), borderRadius: BorderRadius.circular(14)),
              child: Text(_error!, style: const TextStyle(color: Hawk.danger, height: 1.35)),
            ),
          TextField(controller: _server, keyboardType: TextInputType.url, autocorrect: false, decoration: dec('Server address', help: 'Like http://192.168.1.20:8590, the address VaultHawk Server\'s setup showed.')),
          const SizedBox(height: 14),
          TextField(controller: _user, autocorrect: false, textCapitalization: TextCapitalization.none, decoration: dec('Username')),
          const SizedBox(height: 14),
          if (widget.recover) ...[
            TextField(controller: _recovery, autocorrect: false, textCapitalization: TextCapitalization.characters, decoration: dec('Recovery key', help: 'Like GIZT-INJW-G44D-…')),
            const SizedBox(height: 14),
          ],
          TextField(
            controller: _password,
            obscureText: !_show,
            autocorrect: false,
            enableSuggestions: false,
            decoration: dec(widget.recover ? 'New account password' : 'Account password', help: widget.create || widget.recover ? 'At least 10 characters.' : null, suffix: eye),
          ),
          if (widget.create || widget.recover) ...[
            const SizedBox(height: 14),
            TextField(controller: _confirm, obscureText: !_show, autocorrect: false, enableSuggestions: false, decoration: dec('Type it again')),
          ],
          if (widget.create) ...[
            const SizedBox(height: 14),
            TextField(controller: _invite, autocorrect: false, decoration: dec('Invite code (if the server needs one)')),
          ],
          const SizedBox(height: 22),
          FilledButton(
            onPressed: _busy ? null : _go,
            child: _busy
                ? Row(mainAxisSize: MainAxisSize.min, children: [
                    SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2.4, color: cs.onPrimary)),
                    const SizedBox(width: 12),
                    const Text('Unlocking… this takes a few seconds'),
                  ])
                : Text(widget.recover ? 'Set new password' : widget.create ? 'Create account' : 'Sign in'),
          ),
          if (!widget.create && !widget.recover)
            TextButton(
              onPressed: () => Navigator.pushReplacement(context, MaterialPageRoute(builder: (_) => const SignInScreen(recover: true))),
              child: const Text('Forgot your password? Use your recovery key'),
            ),
        ]),
      ),
    );
  }
}
