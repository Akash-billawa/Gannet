import 'package:flutter/material.dart';

import 'gannet_tokens.dart';

/// Material 3 [ThemeData] factory built strictly from [GannetColors] tokens.
abstract final class GannetTheme {
  static ThemeData dark() => _build(Brightness.dark, GannetColors.dark);

  static ThemeData light() => _build(Brightness.light, GannetColors.light);

  static ThemeData fromBrightness(Brightness brightness) =>
      brightness == Brightness.dark ? dark() : light();

  static ThemeData _build(Brightness brightness, GannetColors colors) {
    final textTheme = GannetTypography.buildTextTheme(colors);
    final isDark = brightness == Brightness.dark;

    final colorScheme = ColorScheme(
      brightness: brightness,
      primary: colors.primaryButtonStart,
      onPrimary: colors.primaryButtonText,
      primaryContainer: colors.selected,
      onPrimaryContainer: colors.textPrimary,
      secondary: colors.textSecondary,
      onSecondary: colors.canvas,
      secondaryContainer: colors.surfaceSubtle,
      onSecondaryContainer: colors.textPrimary,
      tertiary: colors.complete,
      onTertiary: colors.canvas,
      tertiaryContainer: colors.completeTint,
      onTertiaryContainer: colors.complete,
      error: colors.error,
      onError: isDark ? colors.primaryButtonText : colors.panel,
      errorContainer: colors.errorTint,
      onErrorContainer: colors.error,
      surface: colors.panel,
      onSurface: colors.textPrimary,
      onSurfaceVariant: colors.textSecondary,
      surfaceContainerLowest: colors.canvas,
      surfaceContainerLow: colors.panel,
      surfaceContainer: colors.panel,
      surfaceContainerHigh: colors.surfaceSubtle,
      surfaceContainerHighest: colors.selected,
      outline: colors.hairlineStrong,
      outlineVariant: colors.hairline,
      shadow: Colors.transparent,
      scrim: colors.scrim,
      inverseSurface: colors.textPrimary,
      onInverseSurface: colors.canvas,
      inversePrimary: colors.primaryButtonEnd,
    );

    final buttonShape = RoundedRectangleBorder(
      borderRadius: GannetRadii.buttonBorder,
    );

    OutlineInputBorder inputBorder(Color color, {double width = 1}) =>
        OutlineInputBorder(
          borderRadius: GannetRadii.inputBorder,
          borderSide: BorderSide(color: color, width: width),
        );

    return ThemeData(
      useMaterial3: true,
      brightness: brightness,
      colorScheme: colorScheme,
      fontFamily: GannetTypography.uiFontFamily,
      textTheme: textTheme,
      scaffoldBackgroundColor: colors.canvas,
      canvasColor: colors.canvas,
      cardColor: colors.panel,
      dividerColor: colors.hairline,
      splashFactory: InkRipple.splashFactory,
      highlightColor: colors.selected,
      hoverColor: colors.hover,
      appBarTheme: AppBarTheme(
        elevation: 0,
        scrolledUnderElevation: 0,
        backgroundColor: colors.canvas,
        foregroundColor: colors.textPrimary,
        surfaceTintColor: Colors.transparent,
        titleTextStyle: textTheme.titleLarge,
        shape: Border(
          bottom: BorderSide(
            color: colors.hairline,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
      ),
      cardTheme: CardThemeData(
        elevation: 0,
        color: colors.panel,
        surfaceTintColor: Colors.transparent,
        margin: EdgeInsets.zero,
        shape: RoundedRectangleBorder(
          borderRadius: GannetRadii.cardBorder,
          side: BorderSide(
            color: colors.hairline,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
      ),
      dialogTheme: DialogThemeData(
        elevation: 0,
        backgroundColor: colors.panel,
        surfaceTintColor: Colors.transparent,
        titleTextStyle: textTheme.titleLarge,
        contentTextStyle: textTheme.bodyMedium?.copyWith(
          color: colors.textSecondary,
        ),
        shape: RoundedRectangleBorder(
          borderRadius: GannetRadii.panelBorder,
          side: BorderSide(
            color: colors.hairlineStrong,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
      ),
      bottomSheetTheme: BottomSheetThemeData(
        elevation: 0,
        modalElevation: 0,
        backgroundColor: colors.panel,
        modalBackgroundColor: colors.panel,
        surfaceTintColor: Colors.transparent,
        shape: RoundedRectangleBorder(
          borderRadius: const BorderRadius.vertical(
            top: Radius.circular(GannetRadii.panel),
          ),
          side: BorderSide(
            color: colors.hairlineStrong,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
      ),
      popupMenuTheme: PopupMenuThemeData(
        elevation: 0,
        color: colors.panel,
        surfaceTintColor: Colors.transparent,
        textStyle: textTheme.bodyMedium,
        shape: RoundedRectangleBorder(
          borderRadius: GannetRadii.cardBorder,
          side: BorderSide(
            color: colors.hairlineStrong,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
      ),
      dividerTheme: DividerThemeData(
        color: colors.hairline,
        thickness: GannetSpacing.hairlineWidth,
        space: GannetSpacing.hairlineWidth,
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: colors.panel,
        contentPadding: const EdgeInsets.symmetric(
          horizontal: GannetSpacing.md,
          vertical: GannetSpacing.md,
        ),
        border: inputBorder(colors.hairlineStrong),
        enabledBorder: inputBorder(colors.hairlineStrong),
        focusedBorder: inputBorder(colors.textPrimary, width: 1.5),
        errorBorder: inputBorder(colors.error),
        focusedErrorBorder: inputBorder(colors.error, width: 1.5),
        disabledBorder: inputBorder(colors.hairline),
        labelStyle: textTheme.bodyMedium?.copyWith(color: colors.textSecondary),
        hintStyle: textTheme.bodyMedium?.copyWith(color: colors.textMuted),
        errorStyle: textTheme.bodySmall?.copyWith(color: colors.error),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          elevation: 0,
          minimumSize: const Size(0, GannetSpacing.minTouchTarget),
          backgroundColor: colors.primaryButtonStart,
          foregroundColor: colors.primaryButtonText,
          disabledBackgroundColor: colors.primaryButtonStart.withAlpha(115),
          disabledForegroundColor: colors.primaryButtonText.withAlpha(160),
          shape: buttonShape,
          textStyle: textTheme.labelLarge,
          padding: const EdgeInsets.symmetric(horizontal: GannetSpacing.lg),
        ),
      ),
      elevatedButtonTheme: ElevatedButtonThemeData(
        style: ElevatedButton.styleFrom(
          elevation: 0,
          minimumSize: const Size(0, GannetSpacing.minTouchTarget),
          backgroundColor: colors.panel,
          foregroundColor: colors.textPrimary,
          surfaceTintColor: Colors.transparent,
          shape: buttonShape,
          side: BorderSide(
            color: colors.hairlineStrong,
            width: GannetSpacing.hairlineWidth,
          ),
          textStyle: textTheme.labelLarge,
          padding: const EdgeInsets.symmetric(horizontal: GannetSpacing.lg),
        ),
      ),
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          elevation: 0,
          minimumSize: const Size(0, GannetSpacing.minTouchTarget),
          foregroundColor: colors.textPrimary,
          side: BorderSide(
            color: colors.hairlineStrong,
            width: GannetSpacing.hairlineWidth,
          ),
          shape: buttonShape,
          textStyle: textTheme.labelLarge,
          padding: const EdgeInsets.symmetric(horizontal: GannetSpacing.lg),
        ),
      ),
      textButtonTheme: TextButtonThemeData(
        style: TextButton.styleFrom(
          minimumSize: const Size(0, GannetSpacing.minTouchTarget),
          foregroundColor: colors.textSecondary,
          shape: buttonShape,
          textStyle: textTheme.labelLarge,
          padding: const EdgeInsets.symmetric(horizontal: GannetSpacing.md),
        ),
      ),
      iconButtonTheme: IconButtonThemeData(
        style: IconButton.styleFrom(
          minimumSize: const Size(
            GannetSpacing.minTouchTarget,
            GannetSpacing.minTouchTarget,
          ),
          foregroundColor: colors.textPrimary,
          shape: buttonShape,
        ),
      ),
      snackBarTheme: SnackBarThemeData(
        elevation: 0,
        behavior: SnackBarBehavior.floating,
        backgroundColor: colors.panel,
        contentTextStyle: textTheme.bodyMedium?.copyWith(
          color: colors.textPrimary,
        ),
        actionTextColor: colors.textPrimary,
        shape: RoundedRectangleBorder(
          borderRadius: GannetRadii.cardBorder,
          side: BorderSide(
            color: colors.hairlineStrong,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
      ),
      progressIndicatorTheme: ProgressIndicatorThemeData(
        color: colors.textPrimary,
        linearTrackColor: colors.hairline,
        linearMinHeight: GannetSpacing.progressLineHeight,
      ),
      tabBarTheme: TabBarThemeData(
        indicatorColor: colors.textPrimary,
        labelColor: colors.textPrimary,
        unselectedLabelColor: colors.textSecondary,
        dividerColor: colors.hairline,
        labelStyle: textTheme.labelLarge,
        unselectedLabelStyle: textTheme.bodyMedium?.copyWith(
          color: colors.textSecondary,
        ),
      ),
      extensions: <ThemeExtension<dynamic>>[colors],
    );
  }
}
