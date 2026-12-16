// Renders the main screens to test/screenshots/*.png (run with --update-goldens); CI publishes them to the
// "screenshots-android" branch. Also a smoke test: every screen builds without errors in light and dark.
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:vaulthawk/app_state.dart';
import 'package:vaulthawk/main.dart';
import 'package:vaulthawk/models.dart';
import 'package:vaulthawk/screens/edit.dart';
import 'package:vaulthawk/screens/generator.dart';
import 'package:vaulthawk/screens/home.dart';
import 'package:vaulthawk/screens/item.dart';
import 'package:vaulthawk/screens/more.dart';
import 'package:vaulthawk/screens/sends.dart';
import 'package:vaulthawk/screens/sharing.dart';
import 'package:vaulthawk/screens/welcome.dart';
import 'package:vaulthawk/store.dart';

import 'fonts.dart';

void main() {
  setUpAll(loadAppFonts);

  /// A signed-in looking vault (sample items, a shared collection), without talking to a server.
  AppState signedIn({String theme = 'light'}) {
    final store = Store.memory()
      ..account = Account(server: 'http://192.168.1.20:8590/', username: 'alex', kdfSalt: base64.encode(List.filled(16, 1)), iterations: 600000, wrappedKey: 'v1.x');
    store.settings.theme = theme;
    final state = AppState(store, appVersion: '1.0.0');
    state.openSample();
    state.sample = false;
    final d = store.data!
      ..lastSync = DateTime.now().subtract(const Duration(minutes: 2))
      ..token = 'screenshot';
    d.shares['fam'] = ShareState()
      ..name = 'Family'
      ..owner = 'alex'
      ..role = 'owner'
      ..key = base64.encode(Uint8List(32))
      ..members = [('alex', 'owner'), ('sam', 'editor'), ('jordan', 'viewer')];
    for (final t in ['Home Wi-Fi', 'Streamly', 'Garage door code']) {
      final i = d.items.values.firstWhere((i) => i.title == t);
      i
        ..shareId = 'fam'
        ..collection = 'Family';
    }
    return state;
  }

  Future<void> shot(WidgetTester tester, String name, AppState state, {Widget? home, Future<void> Function()? then}) async {
    tester.view.physicalSize = const Size(1080, 2340); // 360 × 780 at 3×
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(VaultHawkApp(state: state, home: home));
    Future<void> settle() async {
      // Not pumpAndSettle: one-time codes tick every second.
      for (var i = 0; i < 12; i++) {
        await tester.pump(const Duration(milliseconds: 100));
      }
    }

    await settle();
    if (then != null) {
      await then();
      await settle();
    }
    await expectLater(find.byType(MaterialApp), matchesGoldenFile('screenshots/$name.png'));
    await tester.pumpWidget(const SizedBox());
  }

  VaultItem item(AppState s, String title) => s.items.firstWhere((i) => i.title == title);

  for (final theme in ['light', 'dark']) {
    final n = theme == 'light' ? 0 : 50;
    String f(int i, String name) => '${(i + n).toString().padLeft(2, '0')}-$name-$theme';

    testWidgets('welcome and lock ($theme)', (tester) async {
      final store = Store.memory()..settings.theme = theme;
      final state = AppState(store, appVersion: '1.0.0');
      await shot(tester, f(1, 'welcome'), state);
      await shot(tester, f(2, 'sign-in'), state, home: const SignInScreen());
      await shot(tester, f(3, 'create-account'), state, home: const SignInScreen(create: true));
      store.account = Account(server: 'http://192.168.1.20:8590/', username: 'alex', kdfSalt: '', iterations: 1, wrappedKey: '');
      await shot(tester, f(4, 'locked'), state);
    });

    testWidgets('vault screens ($theme)', (tester) async {
      final s = signedIn(theme: theme);
      await shot(tester, f(10, 'vault'), s);
      await shot(tester, f(11, 'login'), s, home: ItemScreen(item: item(s, 'Northwind Mail')));
      await shot(tester, f(12, 'card'), s, home: ItemScreen(item: item(s, 'Harborline Visa')));
      await shot(tester, f(13, 'shared-item'), s, home: ItemScreen(item: item(s, 'Home Wi-Fi')));
      await shot(tester, f(14, 'edit'), s, home: EditScreen(item: item(s, 'Northwind Mail').clone()));
      await shot(tester, f(15, 'new-item'), s, home: const HomeShell(), then: () async {
        await tester.tap(find.text('New item'));
      });
    });

    testWidgets('other tabs ($theme)', (tester) async {
      final s = signedIn(theme: theme);
      await shot(tester, f(20, 'generator'), s, home: const GeneratorScreen());
      await shot(tester, f(21, 'security'), s, home: const HomeShell(initialTab: 2));
      await shot(tester, f(22, 'more'), s, home: const HomeShell(initialTab: 3));
      await shot(tester, f(23, 'sharing'), s, home: const SharingScreen());
      await shot(tester, f(24, 'new-send'), s, home: NewSendScreen(name: 'Home Wi-Fi', text: sendText(item(s, 'Home Wi-Fi'))));
      await shot(tester, f(25, 'settings'), s, home: const SettingsScreen());
      await shot(tester, f(26, 'trash'), s, home: const TrashScreen());
    });
  }

  testWidgets('the sample vault opens from the welcome screen and locks again', (tester) async {
    final state = AppState(Store.memory(), appVersion: '1.0.0');
    tester.view.physicalSize = const Size(1080, 2340);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(VaultHawkApp(state: state));
    await tester.tap(find.text('Look around the sample vault'));
    await tester.pumpAndSettle();
    expect(find.text('Northwind Mail'), findsOneWidget);
    expect(state.phase, Phase.unlocked);

    // Add an item
    await tester.tap(find.text('New item'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Secure note'));
    await tester.pumpAndSettle();
    await tester.enterText(find.widgetWithText(TextField, 'Name'), 'Locker combination');
    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();
    expect(state.items.any((i) => i.title == 'Locker combination'), isTrue);

    await tester.tap(find.byTooltip('Lock'));
    await tester.pumpAndSettle();
    expect(state.phase, Phase.welcome);
    expect(find.text('Look around the sample vault'), findsOneWidget);
    await tester.pump(const Duration(seconds: 4));
  });
}
