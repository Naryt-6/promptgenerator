import 'package:material_ui/material_ui.dart';

const _seed = Color(0xFF4F46E5);

/// Builds the light or dark Material theme.
ThemeData buildTheme(Brightness brightness) {
  final scheme = ColorScheme.fromSeed(seedColor: _seed, brightness: brightness);
  return ThemeData(
    colorScheme: scheme,
    useMaterial3: true,
    inputDecorationTheme: InputDecorationTheme(
      border: OutlineInputBorder(borderRadius: BorderRadius.circular(10)),
      filled: true,
      fillColor: scheme.surfaceContainerHighest.withValues(alpha: 0.4),
    ),
    cardTheme: CardThemeData(
      elevation: 0,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(14),
        side: BorderSide(color: scheme.outlineVariant),
      ),
      margin: EdgeInsets.zero,
    ),
  );
}

/// Colours for severity and status indicators.
extension SemanticColors on ColorScheme {
  /// Colour for success states.
  Color get ok => brightness == Brightness.light
      ? const Color(0xFF15803D)
      : const Color(0xFF4ADE80);

  /// Colour for warnings.
  Color get warn => brightness == Brightness.light
      ? const Color(0xFFB45309)
      : const Color(0xFFFBBF24);
}
