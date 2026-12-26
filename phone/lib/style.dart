import 'package:material_ui/material_ui.dart';

/// Colours and type shared with the laptop app and the website.
abstract final class Shade {
  static const grille = Color(0xFF2348C7);
  static const hole = Color(0xFF0E1D63);

  /// The hollow of the speaker, and its edge.
  static const dish = Color(0xFF1F42BE);
  static const rim = Color(0xFF3259DE);
  static const felt = Color(0xFFDCE3F5);
  static const paper = Color(0xFFF7F9FF);
  static const text = Color(0xFF101A45);

  /// Only ever means "sound is playing".
  static const lamp = Color(0xFFFFC23D);
}

abstract final class Lettering {
  static const title = TextStyle(
    fontFamily: 'Archivo Expanded',
    fontWeight: FontWeight.w800,
    fontSize: 30,
    height: 1.1,
    color: Shade.paper,
  );
  static const body = TextStyle(fontFamily: 'Archivo', fontSize: 17, height: 1.4, color: Shade.felt);
  static const strong = TextStyle(fontFamily: 'Archivo', fontWeight: FontWeight.w600, fontSize: 17, height: 1.3, color: Shade.paper);
}

ThemeData appTheme() => ThemeData(
  fontFamily: 'Archivo',
  colorScheme: ColorScheme.fromSeed(seedColor: Shade.grille, brightness: Brightness.dark).copyWith(surface: Shade.grille),
  scaffoldBackgroundColor: Shade.grille,
  filledButtonTheme: FilledButtonThemeData(
    style: FilledButton.styleFrom(
      backgroundColor: Shade.paper,
      foregroundColor: Shade.text,
      minimumSize: const Size.fromHeight(56),
      textStyle: Lettering.strong,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
    ),
  ),
  textButtonTheme: TextButtonThemeData(
    style: TextButton.styleFrom(foregroundColor: Shade.paper, minimumSize: const Size(48, 48), textStyle: Lettering.strong),
  ),
);
