import 'package:flutter/material.dart';

/// Brand and bundled asset paths used by the Gannet UI.
abstract final class GannetAssets {
  static const String mark = 'assets/gannet-mark.png';
  static const String logoDark = 'assets/gannet-logo-dark.png';
  static const String logoLight = 'assets/gannet-logo-light.png';

  /// Returns the theme-appropriate logo asset for [brightness].
  static String logoForBrightness(Brightness brightness) =>
      brightness == Brightness.dark ? logoDark : logoLight;
}

/// Corner radius tokens for surfaces and controls.
abstract final class GannetRadii {
  static const double panel = 18;
  static const double card = 12;
  static const double row = 12;
  static const double button = 10;
  static const double input = 10;
  static const double chip = 999;
  static const double pill = 999;

  static const BorderRadius panelBorder = BorderRadius.all(Radius.circular(panel));
  static const BorderRadius cardBorder = BorderRadius.all(Radius.circular(card));
  static const BorderRadius rowBorder = BorderRadius.all(Radius.circular(row));
  static const BorderRadius buttonBorder =
      BorderRadius.all(Radius.circular(button));
  static const BorderRadius inputBorder = BorderRadius.all(Radius.circular(input));
  static const BorderRadius pillBorder = BorderRadius.all(Radius.circular(pill));
}

/// Spacing and sizing constants for layout, borders, and touch targets.
abstract final class GannetSpacing {
  static const double s4 = 4;
  static const double s8 = 8;
  static const double s12 = 12;
  static const double s16 = 16;
  static const double s24 = 24;

  static const double xs = s4;
  static const double sm = s8;
  static const double md = s12;
  static const double lg = s16;
  static const double xl = s24;

  static const double minTouchTarget = 48;
  static const double hairlineWidth = 1;
  static const double progressLineHeight = 3;
}

/// Motion duration tokens and reduced-motion helpers.
abstract final class GannetMotion {
  static const Duration quick = Duration(milliseconds: 90);
  static const Duration fast = Duration(milliseconds: 120);
  static const Duration menu = Duration(milliseconds: 180);

  /// Returns whether platform animations are disabled in [context].
  static bool animationsDisabled(BuildContext context) =>
      MediaQuery.maybeOf(context)?.disableAnimations ?? false;

  /// Resolves [duration] to [Duration.zero] when animations are disabled.
  static Duration resolve(BuildContext context, Duration duration) =>
      animationsDisabled(context) ? Duration.zero : duration;

  static Duration quickOf(BuildContext context) => resolve(context, quick);
  static Duration fastOf(BuildContext context) => resolve(context, fast);
  static Duration menuOf(BuildContext context) => resolve(context, menu);
}

/// Typography scale (12/14/16/20/24) and tabular figure helpers.
abstract final class GannetTypography {
  static const String uiFontFamily = 'Inter';
  static const String monoFontFamily = 'JetBrains Mono';

  static const double metaSize = 12;
  static const double bodySize = 14;
  static const double rowTitleSize = 16;
  static const double screenTitleSize = 20;
  static const double displaySize = 24;

  /// Adds [FontFeature.tabularFigures] so live counters and speeds align.
  static TextStyle tabularFigures(TextStyle style) {
    final existing = style.fontFeatures;
    if (existing != null &&
        existing.any((feature) => feature == const FontFeature.tabularFigures())) {
      return style;
    }
    return style.copyWith(
      fontFeatures: <FontFeature>[
        ...?existing,
        const FontFeature.tabularFigures(),
      ],
    );
  }

  /// Builds a monospaced style for sizes, speeds, URLs, and paths.
  static TextStyle mono(
    GannetColors colors, {
    double size = metaSize,
    FontWeight fontWeight = FontWeight.w400,
    Color? color,
    bool tabular = true,
  }) {
    final base = TextStyle(
      fontFamily: monoFontFamily,
      fontSize: size,
      fontWeight: fontWeight,
      color: color ?? colors.textSecondary,
      height: 1.35,
    );
    return tabular ? tabularFigures(base) : base;
  }

  /// Builds the Material [TextTheme] using the 12/14/16/20/24 scale.
  static TextTheme buildTextTheme(GannetColors colors) {
    return TextTheme(
      displaySmall: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: displaySize,
        fontWeight: FontWeight.w600,
        color: colors.textPrimary,
        height: 1.2,
      ),
      headlineMedium: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: displaySize,
        fontWeight: FontWeight.w600,
        color: colors.textPrimary,
        height: 1.2,
      ),
      headlineSmall: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: screenTitleSize,
        fontWeight: FontWeight.w600,
        color: colors.textPrimary,
        height: 1.25,
      ),
      titleLarge: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: screenTitleSize,
        fontWeight: FontWeight.w600,
        color: colors.textPrimary,
        height: 1.25,
      ),
      titleMedium: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: rowTitleSize,
        fontWeight: FontWeight.w600,
        color: colors.textPrimary,
        height: 1.3,
      ),
      titleSmall: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: rowTitleSize,
        fontWeight: FontWeight.w500,
        color: colors.textPrimary,
        height: 1.3,
      ),
      bodyLarge: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: bodySize,
        fontWeight: FontWeight.w400,
        color: colors.textPrimary,
        height: 1.4,
      ),
      bodyMedium: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: bodySize,
        fontWeight: FontWeight.w400,
        color: colors.textPrimary,
        height: 1.4,
      ),
      bodySmall: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: metaSize,
        fontWeight: FontWeight.w400,
        color: colors.textSecondary,
        height: 1.35,
      ),
      labelLarge: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: bodySize,
        fontWeight: FontWeight.w600,
        color: colors.textPrimary,
        height: 1.25,
      ),
      labelMedium: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: metaSize,
        fontWeight: FontWeight.w500,
        color: colors.textSecondary,
        height: 1.25,
      ),
      labelSmall: TextStyle(
        fontFamily: uiFontFamily,
        fontSize: metaSize,
        fontWeight: FontWeight.w500,
        color: colors.textMuted,
        height: 1.25,
      ),
    );
  }
}

/// Monochrome color tokens and semantic attention colors for Gannet.
@immutable
class GannetColors extends ThemeExtension<GannetColors> {
  const GannetColors({
    required this.canvas,
    required this.panel,
    required this.surfaceSubtle,
    required this.hairline,
    required this.hairlineStrong,
    required this.selected,
    required this.hover,
    required this.textPrimary,
    required this.textSecondary,
    required this.textMuted,
    required this.running,
    required this.runningTint,
    required this.warning,
    required this.warningTint,
    required this.complete,
    required this.completeTint,
    required this.error,
    required this.errorTint,
    required this.mutedState,
    required this.mutedTint,
    required this.primaryButtonStart,
    required this.primaryButtonEnd,
    required this.primaryButtonText,
    required this.primaryButtonPressed,
    required this.primaryButtonBorder,
    required this.scrim,
  });

  final Color canvas;
  final Color panel;
  final Color surfaceSubtle;
  final Color hairline;
  final Color hairlineStrong;
  final Color selected;
  final Color hover;
  final Color textPrimary;
  final Color textSecondary;
  final Color textMuted;
  final Color running;
  final Color runningTint;
  final Color warning;
  final Color warningTint;
  final Color complete;
  final Color completeTint;
  final Color error;
  final Color errorTint;
  final Color mutedState;
  final Color mutedTint;
  final Color primaryButtonStart;
  final Color primaryButtonEnd;
  final Color primaryButtonText;
  final Color primaryButtonPressed;
  final Color primaryButtonBorder;
  final Color scrim;

  static const GannetColors dark = GannetColors(
    canvas: Color(0xFF000000),
    panel: Color(0xFF000000),
    surfaceSubtle: Color(0xFF000000),
    hairline: Color(0x2EFFFFFF),
    hairlineStrong: Color(0x44FFFFFF),
    selected: Color(0x22FFFFFF),
    hover: Color(0x14FFFFFF),
    textPrimary: Color(0xFFFFFFFF),
    textSecondary: Color(0xFFA9B1BD),
    textMuted: Color(0xFF77808D),
    running: Color(0xFFFFFFFF),
    runningTint: Color(0x1FFFFFFF),
    warning: Color(0xFFE7B45C),
    warningTint: Color(0x1FE7B45C),
    complete: Color(0xFFC9CFD8),
    completeTint: Color(0x14C9CFD8),
    error: Color(0xFFF17A82),
    errorTint: Color(0x22F17A82),
    mutedState: Color(0xFF8A93A0),
    mutedTint: Color(0x188A93A0),
    primaryButtonStart: Color(0xFFFFFFFF),
    primaryButtonEnd: Color(0xFFE4E7EB),
    primaryButtonText: Color(0xFF0A0B0D),
    primaryButtonPressed: Color(0xFFD6DAE0),
    primaryButtonBorder: Color(0x4DFFFFFF),
    scrim: Color(0xB3000000),
  );

  static const GannetColors light = GannetColors(
    canvas: Color(0xFFF6F7F9),
    panel: Color(0xFFFFFFFF),
    surfaceSubtle: Color(0xFFEFF1F3),
    hairline: Color(0x14000000),
    hairlineStrong: Color(0x1F000000),
    selected: Color(0x0E000000),
    hover: Color(0x08000000),
    textPrimary: Color(0xFF0D0F13),
    textSecondary: Color(0xFF525B67),
    textMuted: Color(0xFF6B7480),
    running: Color(0xFF0E1014),
    runningTint: Color(0x14000000),
    warning: Color(0xFF8A5A00),
    warningTint: Color(0x188A5A00),
    complete: Color(0xFF424A55),
    completeTint: Color(0x12424A55),
    error: Color(0xFFC42131),
    errorTint: Color(0x18C42131),
    mutedState: Color(0xFF5E6774),
    mutedTint: Color(0x145E6774),
    primaryButtonStart: Color(0xFF1C1F25),
    primaryButtonEnd: Color(0xFF0C0E12),
    primaryButtonText: Color(0xFFFFFFFF),
    primaryButtonPressed: Color(0xFF34393F),
    primaryButtonBorder: Color(0x1A000000),
    scrim: Color(0x66000000),
  );

  /// Vertical gradient fill for primary CTA buttons.
  LinearGradient get primaryButtonGradient => LinearGradient(
        begin: Alignment.topCenter,
        end: Alignment.bottomCenter,
        colors: <Color>[primaryButtonStart, primaryButtonEnd],
      );

  /// Returns [GannetColors] from the nearest [Theme], falling back by brightness.
  static GannetColors of(BuildContext context) {
    final theme = Theme.of(context);
    return theme.extension<GannetColors>() ??
        (theme.brightness == Brightness.dark ? dark : light);
  }

  @override
  GannetColors copyWith({
    Color? canvas,
    Color? panel,
    Color? surfaceSubtle,
    Color? hairline,
    Color? hairlineStrong,
    Color? selected,
    Color? hover,
    Color? textPrimary,
    Color? textSecondary,
    Color? textMuted,
    Color? running,
    Color? runningTint,
    Color? warning,
    Color? warningTint,
    Color? complete,
    Color? completeTint,
    Color? error,
    Color? errorTint,
    Color? mutedState,
    Color? mutedTint,
    Color? primaryButtonStart,
    Color? primaryButtonEnd,
    Color? primaryButtonText,
    Color? primaryButtonPressed,
    Color? primaryButtonBorder,
    Color? scrim,
  }) {
    return GannetColors(
      canvas: canvas ?? this.canvas,
      panel: panel ?? this.panel,
      surfaceSubtle: surfaceSubtle ?? this.surfaceSubtle,
      hairline: hairline ?? this.hairline,
      hairlineStrong: hairlineStrong ?? this.hairlineStrong,
      selected: selected ?? this.selected,
      hover: hover ?? this.hover,
      textPrimary: textPrimary ?? this.textPrimary,
      textSecondary: textSecondary ?? this.textSecondary,
      textMuted: textMuted ?? this.textMuted,
      running: running ?? this.running,
      runningTint: runningTint ?? this.runningTint,
      warning: warning ?? this.warning,
      warningTint: warningTint ?? this.warningTint,
      complete: complete ?? this.complete,
      completeTint: completeTint ?? this.completeTint,
      error: error ?? this.error,
      errorTint: errorTint ?? this.errorTint,
      mutedState: mutedState ?? this.mutedState,
      mutedTint: mutedTint ?? this.mutedTint,
      primaryButtonStart: primaryButtonStart ?? this.primaryButtonStart,
      primaryButtonEnd: primaryButtonEnd ?? this.primaryButtonEnd,
      primaryButtonText: primaryButtonText ?? this.primaryButtonText,
      primaryButtonPressed: primaryButtonPressed ?? this.primaryButtonPressed,
      primaryButtonBorder: primaryButtonBorder ?? this.primaryButtonBorder,
      scrim: scrim ?? this.scrim,
    );
  }

  @override
  GannetColors lerp(ThemeExtension<GannetColors>? other, double t) {
    if (other is! GannetColors) {
      return this;
    }
    return GannetColors(
      canvas: Color.lerp(canvas, other.canvas, t) ?? canvas,
      panel: Color.lerp(panel, other.panel, t) ?? panel,
      surfaceSubtle:
          Color.lerp(surfaceSubtle, other.surfaceSubtle, t) ?? surfaceSubtle,
      hairline: Color.lerp(hairline, other.hairline, t) ?? hairline,
      hairlineStrong:
          Color.lerp(hairlineStrong, other.hairlineStrong, t) ?? hairlineStrong,
      selected: Color.lerp(selected, other.selected, t) ?? selected,
      hover: Color.lerp(hover, other.hover, t) ?? hover,
      textPrimary: Color.lerp(textPrimary, other.textPrimary, t) ?? textPrimary,
      textSecondary:
          Color.lerp(textSecondary, other.textSecondary, t) ?? textSecondary,
      textMuted: Color.lerp(textMuted, other.textMuted, t) ?? textMuted,
      running: Color.lerp(running, other.running, t) ?? running,
      runningTint: Color.lerp(runningTint, other.runningTint, t) ?? runningTint,
      warning: Color.lerp(warning, other.warning, t) ?? warning,
      warningTint: Color.lerp(warningTint, other.warningTint, t) ?? warningTint,
      complete: Color.lerp(complete, other.complete, t) ?? complete,
      completeTint:
          Color.lerp(completeTint, other.completeTint, t) ?? completeTint,
      error: Color.lerp(error, other.error, t) ?? error,
      errorTint: Color.lerp(errorTint, other.errorTint, t) ?? errorTint,
      mutedState: Color.lerp(mutedState, other.mutedState, t) ?? mutedState,
      mutedTint: Color.lerp(mutedTint, other.mutedTint, t) ?? mutedTint,
      primaryButtonStart:
          Color.lerp(primaryButtonStart, other.primaryButtonStart, t) ??
              primaryButtonStart,
      primaryButtonEnd:
          Color.lerp(primaryButtonEnd, other.primaryButtonEnd, t) ??
              primaryButtonEnd,
      primaryButtonText:
          Color.lerp(primaryButtonText, other.primaryButtonText, t) ??
              primaryButtonText,
      primaryButtonPressed:
          Color.lerp(primaryButtonPressed, other.primaryButtonPressed, t) ??
              primaryButtonPressed,
      primaryButtonBorder:
          Color.lerp(primaryButtonBorder, other.primaryButtonBorder, t) ??
              primaryButtonBorder,
      scrim: Color.lerp(scrim, other.scrim, t) ?? scrim,
    );
  }
}
