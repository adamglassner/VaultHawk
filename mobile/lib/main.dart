import 'package:flutter/material.dart';
import 'package:path_provider/path_provider.dart';

import 'app_state.dart';
import 'screens/home.dart';
import 'screens/lock.dart';
import 'screens/welcome.dart';
import 'store.dart';
import 'theme.dart';
import 'widgets.dart';

const appVersion = '1.0.0';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final dir = await getApplicationSupportDirectory();
  final state = AppState(Store(dir, SecureKeyStore()), appVersion: appVersion);
  WidgetsBinding.instance.addObserver(state);
  await state.start();
  runApp(VaultHawkApp(state: state));
}

class VaultHawkApp extends StatefulWidget {
  const VaultHawkApp({super.key, required this.state, this.home});
  final AppState state;

  /// Tests and screenshots can start on a particular screen.
  final Widget? home;

  @override
  State<VaultHawkApp> createState() => _VaultHawkAppState();
}

class _VaultHawkAppState extends State<VaultHawkApp> {
  final _nav = GlobalKey<NavigatorState>();
  late Phase _phase = widget.state.phase;

  @override
  void initState() {
    super.initState();
    widget.state.addListener(_onState);
  }

  @override
  void dispose() {
    widget.state.removeListener(_onState);
    super.dispose();
  }

  /// Locking (or signing out) closes whatever was open on top.
  void _onState() {
    final p = widget.state.phase;
    if (p != _phase) {
      _phase = p;
      _nav.currentState?.popUntil((r) => r.isFirst);
    }
  }

  @override
  Widget build(BuildContext context) => App(
        state: widget.state,
        child: ListenableBuilder(
          listenable: widget.state,
          builder: (context, _) => MaterialApp(
            title: 'VaultHawk',
            debugShowCheckedModeBanner: false,
            navigatorKey: _nav,
            theme: hawkTheme(Brightness.light),
            darkTheme: hawkTheme(Brightness.dark),
            themeMode: widget.state.themeMode,
            home: widget.home ?? const _Root(),
          ),
        ),
      );
}

class _Root extends StatelessWidget {
  const _Root();

  @override
  Widget build(BuildContext context) => switch (App.of(context).phase) {
        Phase.welcome => const WelcomeScreen(),
        Phase.locked => const LockScreen(),
        Phase.unlocked => const HomeShell(),
      };
}
