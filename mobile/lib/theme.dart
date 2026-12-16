import 'package:flutter/material.dart';

/// Hawkline colors, the same as VaultHawk for Windows.
class Hawk {
  static const ink = Color(0xFF0B2A30); // sidebar / hero
  static const inkSoft = Color(0xFF123A41);
  static const heroMuted = Color(0xFFA6C9CF);
  static const accent = Color(0xFF0B7C86);
  static const accentDark = Color(0xFF3CC4CC);
  static const danger = Color(0xFFCF3048);
  static const warn = Color(0xFFB4690E);
  static const positive = Color(0xFF1A7F52);
  static const amber = Color(0xFFE9A323);

  static Color strength(int score) => score <= 1 ? danger : score == 2 ? warn : positive;
}

ThemeData hawkTheme(Brightness b) {
  final dark = b == Brightness.dark;
  final scheme = ColorScheme.fromSeed(seedColor: Hawk.accent, brightness: b).copyWith(
    primary: dark ? Hawk.accentDark : Hawk.accent,
    onPrimary: dark ? const Color(0xFF04272B) : Colors.white,
    primaryContainer: dark ? const Color(0xFF163C41) : const Color(0xFFDCF1F2),
    onPrimaryContainer: dark ? const Color(0xFFCFF3F5) : const Color(0xFF0B3C42),
    surface: dark ? const Color(0xFF152022) : Colors.white,
    surfaceContainerLowest: dark ? const Color(0xFF0D1517) : const Color(0xFFF4F8F9),
    surfaceContainerLow: dark ? const Color(0xFF111B1D) : const Color(0xFFF4F8F9),
    surfaceContainer: dark ? const Color(0xFF1B282B) : const Color(0xFFEAF3F4),
    surfaceContainerHigh: dark ? const Color(0xFF213033) : const Color(0xFFE1EDEF),
    onSurface: dark ? const Color(0xFFE6F1F2) : const Color(0xFF0F2529),
    onSurfaceVariant: dark ? const Color(0xFF9DB6BB) : const Color(0xFF56707A),
    outlineVariant: dark ? const Color(0xFF26373A) : const Color(0xFFD8E6E8),
    error: Hawk.danger,
  );
  final text = ThemeData(brightness: b).textTheme.apply(fontFamily: 'InstrumentSans', bodyColor: scheme.onSurface, displayColor: scheme.onSurface);
  return ThemeData(
    useMaterial3: true,
    colorScheme: scheme,
    brightness: b,
    fontFamily: 'InstrumentSans',
    textTheme: text.copyWith(
      headlineMedium: text.headlineMedium?.copyWith(fontFamily: 'Bricolage', fontWeight: FontWeight.w800, letterSpacing: -0.4),
      headlineSmall: text.headlineSmall?.copyWith(fontFamily: 'Bricolage', fontWeight: FontWeight.w700, letterSpacing: -0.2),
      titleLarge: text.titleLarge?.copyWith(fontWeight: FontWeight.w700),
      titleMedium: text.titleMedium?.copyWith(fontWeight: FontWeight.w600),
    ),
    scaffoldBackgroundColor: scheme.surfaceContainerLowest,
    appBarTheme: AppBarTheme(
      backgroundColor: scheme.surfaceContainerLowest,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      scrolledUnderElevation: 0.5,
      titleTextStyle: TextStyle(fontFamily: 'Bricolage', fontWeight: FontWeight.w700, fontSize: 22, color: scheme.onSurface),
    ),
    cardTheme: CardThemeData(
      color: scheme.surface,
      elevation: 0,
      margin: EdgeInsets.zero,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(18), side: BorderSide(color: scheme.outlineVariant)),
    ),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: scheme.surface,
      border: OutlineInputBorder(borderRadius: BorderRadius.circular(14), borderSide: BorderSide(color: scheme.outlineVariant)),
      enabledBorder: OutlineInputBorder(borderRadius: BorderRadius.circular(14), borderSide: BorderSide(color: scheme.outlineVariant)),
      focusedBorder: OutlineInputBorder(borderRadius: BorderRadius.circular(14), borderSide: BorderSide(color: scheme.primary, width: 1.6)),
      contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size(0, 50),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
        textStyle: const TextStyle(fontFamily: 'InstrumentSans', fontWeight: FontWeight.w600, fontSize: 15.5),
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: const Size(0, 50),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
        side: BorderSide(color: scheme.outlineVariant),
        textStyle: const TextStyle(fontFamily: 'InstrumentSans', fontWeight: FontWeight.w600, fontSize: 15.5),
      ),
    ),
    navigationBarTheme: NavigationBarThemeData(
      backgroundColor: scheme.surface,
      indicatorColor: scheme.primaryContainer,
      surfaceTintColor: Colors.transparent,
      labelTextStyle: WidgetStatePropertyAll(TextStyle(fontFamily: 'InstrumentSans', fontSize: 12.5, fontWeight: FontWeight.w600, color: scheme.onSurface)),
    ),
    chipTheme: ChipThemeData(
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(20)),
      side: BorderSide(color: scheme.outlineVariant),
      labelStyle: TextStyle(fontFamily: 'InstrumentSans', fontWeight: FontWeight.w600, color: scheme.onSurface),
    ),
    bottomSheetTheme: BottomSheetThemeData(backgroundColor: scheme.surface, surfaceTintColor: Colors.transparent, showDragHandle: true),
    dialogTheme: DialogThemeData(backgroundColor: scheme.surface, surfaceTintColor: Colors.transparent, shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(24))),
    snackBarTheme: const SnackBarThemeData(behavior: SnackBarBehavior.floating, backgroundColor: Hawk.ink),
    listTileTheme: const ListTileThemeData(contentPadding: EdgeInsets.symmetric(horizontal: 16)),
  );
}
