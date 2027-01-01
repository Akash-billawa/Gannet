import 'package:flutter/material.dart';

import '../../core/file_category.dart';
import 'gannet_tokens.dart';

export '../../core/file_category.dart'
    show GFileCategory, classifyFileExtension;

/// Top bar with theme-aware Gannet logo, wordmark, and trailing actions.
class GTopBar extends StatelessWidget implements PreferredSizeWidget {
  const GTopBar({
    super.key,
    this.title = 'Gannet',
    this.showLogo = true,
    this.leading,
    this.automaticallyImplyLeading = true,
    this.actions = const <Widget>[],
    this.bottom,
  });

  final String title;
  final bool showLogo;
  final Widget? leading;
  final bool automaticallyImplyLeading;
  final List<Widget> actions;
  final PreferredSizeWidget? bottom;

  @override
  Size get preferredSize => Size.fromHeight(
        kToolbarHeight +
            GannetSpacing.hairlineWidth +
            (bottom?.preferredSize.height ?? 0),
      );

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final brightness = Theme.of(context).brightness;
    final canPop = automaticallyImplyLeading && Navigator.of(context).canPop();

    Widget? resolvedLeading = leading;
    if (resolvedLeading == null && canPop) {
      resolvedLeading = IconButton(
        tooltip: 'Back',
        onPressed: () => Navigator.of(context).maybePop(),
        icon: const Icon(Icons.arrow_back),
      );
    }

    return Material(
      color: colors.canvas,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          SafeArea(
            bottom: false,
            child: SizedBox(
              height: kToolbarHeight,
              child: Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: GannetSpacing.md,
                ),
                child: Row(
                  children: <Widget>[
                    if (resolvedLeading != null) ...<Widget>[
                      resolvedLeading,
                      const SizedBox(width: GannetSpacing.xs),
                    ],
                    if (showLogo) ...<Widget>[
                      Image.asset(
                        GannetAssets.logoForBrightness(brightness),
                        width: 32,
                        height: 32,
                        semanticLabel: 'Gannet logo',
                      ),
                      const SizedBox(width: GannetSpacing.sm),
                    ],
                    Expanded(
                      child: Text(
                        title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: textTheme.titleLarge,
                      ),
                    ),
                    ...actions,
                  ],
                ),
              ),
            ),
          ),
          ?bottom,
          Divider(
            height: GannetSpacing.hairlineWidth,
            thickness: GannetSpacing.hairlineWidth,
            color: colors.hairline,
          ),
        ],
      ),
    );
  }
}

/// High-contrast primary CTA button with monochrome gradient fill.
class GPrimaryButton extends StatelessWidget {
  const GPrimaryButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.icon,
    this.expanded = false,
    this.borderRadius = GannetRadii.buttonBorder,
  });

  final String label;
  final VoidCallback? onPressed;
  final Widget? icon;
  final bool expanded;
  final BorderRadius borderRadius;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final enabled = onPressed != null;

    final content = Row(
      mainAxisSize: expanded ? MainAxisSize.max : MainAxisSize.min,
      mainAxisAlignment: MainAxisAlignment.center,
      children: <Widget>[
        if (icon != null) ...<Widget>[
          IconTheme.merge(
            data: IconThemeData(color: colors.primaryButtonText, size: 18),
            child: icon!,
          ),
          const SizedBox(width: GannetSpacing.sm),
        ],
        Flexible(
          child: Text(
            label,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: textTheme.labelLarge?.copyWith(
              color: colors.primaryButtonText,
            ),
          ),
        ),
      ],
    );

    final button = AnimatedOpacity(
      opacity: enabled ? 1.0 : 0.45,
      duration: GannetMotion.fastOf(context),
      child: ConstrainedBox(
        constraints: const BoxConstraints(
          minHeight: GannetSpacing.minTouchTarget,
        ),
        child: DecoratedBox(
          decoration: BoxDecoration(
            gradient: colors.primaryButtonGradient,
            borderRadius: borderRadius,
            border: Border.all(
              color: colors.primaryButtonBorder,
              width: GannetSpacing.hairlineWidth,
            ),
          ),
          child: Material(
            color: Colors.transparent,
            borderRadius: borderRadius,
            child: InkWell(
              onTap: onPressed,
              borderRadius: borderRadius,
              splashColor: colors.primaryButtonPressed.withAlpha(90),
              highlightColor: colors.primaryButtonPressed.withAlpha(60),
              child: Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: GannetSpacing.lg,
                  vertical: GannetSpacing.md,
                ),
                child: content,
              ),
            ),
          ),
        ),
      ),
    );

    return expanded
        ? SizedBox(width: double.infinity, child: button)
        : button;
  }
}

/// Secondary hairline-bordered button on the panel surface.
class GSecondaryButton extends StatelessWidget {
  const GSecondaryButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.icon,
    this.expanded = false,
  });

  final String label;
  final VoidCallback? onPressed;
  final Widget? icon;
  final bool expanded;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final enabled = onPressed != null;

    final button = OutlinedButton(
      onPressed: onPressed,
      style: OutlinedButton.styleFrom(
        elevation: 0,
        minimumSize: const Size(0, GannetSpacing.minTouchTarget),
        backgroundColor: colors.panel,
        foregroundColor: enabled ? colors.textPrimary : colors.textMuted,
        side: BorderSide(
          color: enabled ? colors.hairlineStrong : colors.hairline,
          width: GannetSpacing.hairlineWidth,
        ),
        shape: const RoundedRectangleBorder(
          borderRadius: GannetRadii.buttonBorder,
        ),
        padding: const EdgeInsets.symmetric(horizontal: GannetSpacing.lg),
        textStyle: textTheme.labelLarge,
      ),
      child: Row(
        mainAxisSize: expanded ? MainAxisSize.max : MainAxisSize.min,
        mainAxisAlignment: MainAxisAlignment.center,
        children: <Widget>[
          if (icon != null) ...<Widget>[
            IconTheme.merge(
              data: const IconThemeData(size: 18),
              child: icon!,
            ),
            const SizedBox(width: GannetSpacing.sm),
          ],
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        ],
      ),
    );

    return expanded
        ? SizedBox(width: double.infinity, child: button)
        : button;
  }
}

/// Low-emphasis ghost text button with optional destructive tone.
class GGhostButton extends StatelessWidget {
  const GGhostButton({
    super.key,
    required this.label,
    required this.onPressed,
    this.icon,
    this.destructive = false,
    this.expanded = false,
  });

  final String label;
  final VoidCallback? onPressed;
  final Widget? icon;
  final bool destructive;
  final bool expanded;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final foreground = destructive ? colors.error : colors.textSecondary;

    final button = TextButton(
      onPressed: onPressed,
      style: TextButton.styleFrom(
        minimumSize: const Size(0, GannetSpacing.minTouchTarget),
        foregroundColor: foreground,
        shape: const RoundedRectangleBorder(
          borderRadius: GannetRadii.buttonBorder,
        ),
        padding: const EdgeInsets.symmetric(horizontal: GannetSpacing.md),
        textStyle: textTheme.labelLarge,
      ),
      child: Row(
        mainAxisSize: expanded ? MainAxisSize.max : MainAxisSize.min,
        mainAxisAlignment: MainAxisAlignment.center,
        children: <Widget>[
          if (icon != null) ...<Widget>[
            IconTheme.merge(
              data: IconThemeData(color: foreground, size: 18),
              child: icon!,
            ),
            const SizedBox(width: GannetSpacing.sm),
          ],
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        ],
      ),
    );

    return expanded
        ? SizedBox(width: double.infinity, child: button)
        : button;
  }
}

/// Token-styled text input wrapper with optional monospaced URL/path mode.
class GInput extends StatelessWidget {
  const GInput({
    super.key,
    this.fieldKey,
    this.controller,
    this.focusNode,
    this.labelText,
    this.hintText,
    this.errorText,
    this.prefixIcon,
    this.suffixIcon,
    this.keyboardType,
    this.textInputAction,
    this.autocorrect = true,
    this.obscureText = false,
    this.autofocus = false,
    this.enabled = true,
    this.mono = false,
    this.minLines,
    this.maxLines = 1,
    this.onChanged,
    this.onSubmitted,
  });

  final Key? fieldKey;
  final TextEditingController? controller;
  final FocusNode? focusNode;
  final String? labelText;
  final String? hintText;
  final String? errorText;
  final Widget? prefixIcon;
  final Widget? suffixIcon;
  final TextInputType? keyboardType;
  final TextInputAction? textInputAction;
  final bool autocorrect;
  final bool obscureText;
  final bool autofocus;
  final bool enabled;
  final bool mono;
  final int? minLines;
  final int? maxLines;
  final ValueChanged<String>? onChanged;
  final ValueChanged<String>? onSubmitted;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final style = mono
        ? GannetTypography.mono(
            colors,
            size: GannetTypography.bodySize,
            color: colors.textPrimary,
            tabular: false,
          )
        : textTheme.bodyMedium?.copyWith(color: colors.textPrimary);

    return TextField(
      key: fieldKey,
      controller: controller,
      focusNode: focusNode,
      keyboardType: keyboardType,
      textInputAction: textInputAction,
      autocorrect: autocorrect,
      obscureText: obscureText,
      autofocus: autofocus,
      enabled: enabled,
      minLines: minLines,
      maxLines: maxLines,
      style: style,
      onChanged: onChanged,
      onSubmitted: onSubmitted,
      decoration: InputDecoration(
        labelText: labelText,
        hintText: hintText,
        errorText: errorText,
        prefixIcon: prefixIcon,
        suffixIcon: suffixIcon,
      ),
    );
  }
}

/// Option descriptor for [GFilterSegments].
@immutable
class GSegmentOption<T> {
  const GSegmentOption({
    required this.value,
    required this.label,
    this.count,
    this.itemKey,
  });

  final T value;
  final String label;
  final int? count;
  final Key? itemKey;
}

/// Generic segmented control supporting optional tabular count badges.
class GFilterSegments<T> extends StatelessWidget {
  const GFilterSegments({
    super.key,
    required this.options,
    required this.selected,
    required this.onSelected,
    this.scrollable = false,
    this.hideZeroCounts = false,
  });

  final List<GSegmentOption<T>> options;
  final T selected;
  final ValueChanged<T> onSelected;
  final bool scrollable;
  final bool hideZeroCounts;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final duration = GannetMotion.fastOf(context);

    final reserveCountLine = options.any(
      (option) =>
          option.count != null && !(hideZeroCounts && option.count == 0),
    );

    final segmentWidgets = options.map((option) {
      final isSelected = option.value == selected;
      final child = _GSegmentItem(
        key: option.itemKey,
        label: option.label,
        count: option.count,
        hideZeroCounts: hideZeroCounts,
        reserveCountLine: reserveCountLine,
        selected: isSelected,
        duration: duration,
        onTap: () => onSelected(option.value),
      );
      if (scrollable) {
        return child;
      }
      return Expanded(child: child);
    }).toList(growable: false);

    final row = Row(
      mainAxisSize: scrollable ? MainAxisSize.min : MainAxisSize.max,
      children: segmentWidgets,
    );

    return DecoratedBox(
      decoration: BoxDecoration(
        color: colors.panel,
        borderRadius: GannetRadii.buttonBorder,
        border: Border.all(
          color: colors.hairline,
          width: GannetSpacing.hairlineWidth,
        ),
      ),
      child: Padding(
        padding: const EdgeInsets.all(2),
        child: scrollable
            ? SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: row,
              )
            : row,
      ),
    );
  }
}

class _GSegmentItem extends StatelessWidget {
  const _GSegmentItem({
    super.key,
    required this.label,
    required this.count,
    required this.hideZeroCounts,
    required this.reserveCountLine,
    required this.selected,
    required this.duration,
    required this.onTap,
  });

  final String label;
  final int? count;
  final bool hideZeroCounts;
  final bool reserveCountLine;
  final bool selected;
  final Duration duration;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final foreground = selected ? colors.textPrimary : colors.textSecondary;
    final showCount = count != null && !(hideZeroCounts && count == 0);
    final hasCountSlot = showCount || reserveCountLine;

    final labelText = Text(
      label,
      softWrap: true,
      overflow: TextOverflow.clip,
      textAlign: TextAlign.center,
      style: textTheme.labelMedium?.copyWith(
        color: foreground,
        fontWeight: selected ? FontWeight.w600 : FontWeight.w500,
      ),
    );

    return Semantics(
      button: true,
      selected: selected,
      label: showCount ? '$label ($count)' : label,
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(GannetRadii.button - 2),
        child: InkWell(
          onTap: onTap,
          borderRadius: BorderRadius.circular(GannetRadii.button - 2),
          child: AnimatedContainer(
            duration: duration,
            alignment: Alignment.center,
            constraints: const BoxConstraints(
              minHeight: GannetSpacing.minTouchTarget,
            ),
            padding: const EdgeInsets.symmetric(
              horizontal: GannetSpacing.xs,
              vertical: GannetSpacing.sm,
            ),
            decoration: BoxDecoration(
              color: selected ? colors.selected : Colors.transparent,
              borderRadius: BorderRadius.circular(GannetRadii.button - 2),
              border: Border.all(
                color: selected ? colors.hairlineStrong : Colors.transparent,
                width: GannetSpacing.hairlineWidth,
              ),
            ),
            child: hasCountSlot
                ? Column(
                    mainAxisSize: MainAxisSize.min,
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: <Widget>[
                      labelText,
                      const SizedBox(height: 2),
                      if (showCount)
                        Text(
                          '$count',
                          maxLines: 1,
                          style: GannetTypography.mono(
                            colors,
                            size: GannetTypography.metaSize,
                            fontWeight: FontWeight.w500,
                            color: selected
                                ? colors.textPrimary
                                : colors.textMuted,
                          ),
                        )
                      else
                        SizedBox(
                          height: MediaQuery.textScalerOf(context).scale(16),
                        ),
                    ],
                  )
                : labelText,
          ),
        ),
      ),
    );
  }
}

/// Semantic tones for [GStatusPill].
enum GStatusTone { running, complete, warning, error, muted }

/// Pill badge displaying a semantic status dot and short label.
class GStatusPill extends StatelessWidget {
  const GStatusPill({
    super.key,
    required this.label,
    required this.tone,
  });

  final String label;
  final GStatusTone tone;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final (foreground, tint) = _resolveTone(colors, tone);

    return Container(
      padding: const EdgeInsets.symmetric(
        horizontal: GannetSpacing.sm,
        vertical: GannetSpacing.xs,
      ),
      decoration: BoxDecoration(
        color: tint,
        borderRadius: GannetRadii.pillBorder,
        border: Border.all(
          color: foreground.withAlpha(72),
          width: GannetSpacing.hairlineWidth,
        ),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          Container(
            width: 7,
            height: 7,
            decoration: BoxDecoration(
              color: foreground,
              shape: BoxShape.circle,
            ),
          ),
          const SizedBox(width: GannetSpacing.xs + 2),
          Text(
            label,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: textTheme.labelMedium?.copyWith(
              color: foreground,
              fontWeight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }

  static (Color, Color) _resolveTone(GannetColors colors, GStatusTone tone) {
    switch (tone) {
      case GStatusTone.running:
        return (colors.running, colors.runningTint);
      case GStatusTone.complete:
        return (colors.complete, colors.completeTint);
      case GStatusTone.warning:
        return (colors.warning, colors.warningTint);
      case GStatusTone.error:
        return (colors.error, colors.errorTint);
      case GStatusTone.muted:
        return (colors.mutedState, colors.mutedTint);
    }
  }
}

/// Monochrome icon tile representing a file's category or extension.
class GFileTypeTile extends StatelessWidget {
  const GFileTypeTile({
    super.key,
    this.category,
    this.fileName,
    this.size = 40,
  });

  final GFileCategory? category;
  final String? fileName;
  final double size;

  GFileCategory get resolvedCategory =>
      category ?? classifyFileExtension(fileName ?? '');

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        color: colors.surfaceSubtle,
        borderRadius: GannetRadii.buttonBorder,
        border: Border.all(
          color: colors.hairline,
          width: GannetSpacing.hairlineWidth,
        ),
      ),
      alignment: Alignment.center,
      child: Icon(
        _iconFor(resolvedCategory),
        size: size * 0.5,
        color: colors.textPrimary,
      ),
    );
  }

  static IconData _iconFor(GFileCategory category) {
    switch (category) {
      case GFileCategory.documents:
        return Icons.description_outlined;
      case GFileCategory.music:
        return Icons.music_note_outlined;
      case GFileCategory.video:
        return Icons.videocam_outlined;
      case GFileCategory.programs:
        return Icons.apps_outlined;
      case GFileCategory.compressed:
        return Icons.folder_zip_outlined;
      case GFileCategory.general:
        return Icons.insert_drive_file_outlined;
    }
  }
}

/// Slim 3px progress line with rounded pill ends and zero-blue token colors.
class GProgressLine extends StatelessWidget {
  const GProgressLine({
    super.key,
    this.value,
    this.color,
    this.trackColor,
    this.isError = false,
  });

  final double? value;
  final Color? color;
  final Color? trackColor;
  final bool isError;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final fill = color ?? (isError ? colors.error : colors.textPrimary);
    final track = trackColor ?? colors.hairline;
    final clamped = value?.clamp(0.0, 1.0).toDouble();

    return SizedBox(
      height: GannetSpacing.progressLineHeight,
      child: ClipRRect(
        borderRadius: GannetRadii.pillBorder,
        child: clamped == null
            ? LinearProgressIndicator(
                minHeight: GannetSpacing.progressLineHeight,
                color: fill,
                backgroundColor: track,
              )
            : DecoratedBox(
                decoration: BoxDecoration(color: track),
                child: Align(
                  alignment: Alignment.centerLeft,
                  child: AnimatedFractionallySizedBox(
                    duration: GannetMotion.quickOf(context),
                    widthFactor: clamped,
                    heightFactor: 1,
                    child: DecoratedBox(
                      decoration: BoxDecoration(
                        color: fill,
                        borderRadius: GannetRadii.pillBorder,
                      ),
                    ),
                  ),
                ),
              ),
      ),
    );
  }
}

/// Compact empty-state presentation with optional icon and action widgets.
class GEmptyState extends StatelessWidget {
  const GEmptyState({
    super.key,
    required this.title,
    this.subtitle,
    this.icon,
    this.primaryAction,
    this.secondaryAction,
  });

  final String title;
  final String? subtitle;
  final IconData? icon;
  final Widget? primaryAction;
  final Widget? secondaryAction;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return Center(
      child: Padding(
        padding: const EdgeInsets.all(GannetSpacing.xl),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            if (icon != null) ...<Widget>[
              Container(
                width: 48,
                height: 48,
                decoration: BoxDecoration(
                  color: colors.panel,
                  borderRadius: GannetRadii.cardBorder,
                  border: Border.all(
                    color: colors.hairline,
                    width: GannetSpacing.hairlineWidth,
                  ),
                ),
                alignment: Alignment.center,
                child: Icon(icon, size: 24, color: colors.textSecondary),
              ),
              const SizedBox(height: GannetSpacing.md),
            ],
            Text(
              title,
              textAlign: TextAlign.center,
              style: textTheme.titleMedium,
            ),
            if (subtitle != null) ...<Widget>[
              const SizedBox(height: GannetSpacing.xs),
              Text(
                subtitle!,
                textAlign: TextAlign.center,
                style: textTheme.bodyMedium?.copyWith(
                  color: colors.textSecondary,
                ),
              ),
            ],
            if (primaryAction != null || secondaryAction != null) ...<Widget>[
              const SizedBox(height: GannetSpacing.lg),
              Wrap(
                spacing: GannetSpacing.sm,
                runSpacing: GannetSpacing.sm,
                alignment: WrapAlignment.center,
                children: <Widget>[
                  ?primaryAction,
                  ?secondaryAction,
                ],
              ),
            ],
          ],
        ),
      ),
    );
  }
}

/// Token-styled snackbar helper.
abstract final class GSnackbar {
  static void show(
    BuildContext context,
    String message, {
    bool isError = false,
    SnackBarAction? action,
    Duration duration = const Duration(seconds: 3),
  }) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(
        SnackBar(
          duration: duration,
          backgroundColor: colors.panel,
          elevation: 0,
          behavior: SnackBarBehavior.floating,
          shape: RoundedRectangleBorder(
            borderRadius: GannetRadii.cardBorder,
            side: BorderSide(
              color: isError ? colors.error : colors.hairlineStrong,
              width: GannetSpacing.hairlineWidth,
            ),
          ),
          action: action,
          content: Text(
            message,
            style: textTheme.bodyMedium?.copyWith(
              color: isError ? colors.error : colors.textPrimary,
            ),
          ),
        ),
      );
  }
}

/// Token-styled modal bottom sheet helpers.
abstract final class GBottomSheet {
  static Future<T?> show<T>({
    required BuildContext context,
    required WidgetBuilder builder,
    bool isScrollControlled = true,
    bool useSafeArea = true,
  }) {
    final colors = GannetColors.of(context);
    return showModalBottomSheet<T>(
      context: context,
      isScrollControlled: isScrollControlled,
      useSafeArea: useSafeArea,
      backgroundColor: colors.panel,
      barrierColor: colors.scrim,
      elevation: 0,
      shape: RoundedRectangleBorder(
        borderRadius: const BorderRadius.vertical(
          top: Radius.circular(GannetRadii.panel),
        ),
        side: BorderSide(
          color: colors.hairlineStrong,
          width: GannetSpacing.hairlineWidth,
        ),
      ),
      builder: builder,
    );
  }
}

/// Standard padded frame with drag handle for modal bottom sheets.
class GBottomSheetFrame extends StatelessWidget {
  const GBottomSheetFrame({
    super.key,
    required this.child,
    this.title,
  });

  final Widget child;
  final String? title;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final bottomInset = MediaQuery.viewInsetsOf(context).bottom;

    return SafeArea(
      top: false,
      child: Padding(
        padding: EdgeInsets.fromLTRB(
          GannetSpacing.lg,
          GannetSpacing.md,
          GannetSpacing.lg,
          GannetSpacing.lg + bottomInset,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            Center(
              child: Container(
                width: 36,
                height: 4,
                decoration: BoxDecoration(
                  color: colors.hairlineStrong,
                  borderRadius: GannetRadii.pillBorder,
                ),
              ),
            ),
            if (title != null) ...<Widget>[
              const SizedBox(height: GannetSpacing.md),
              Text(title!, style: textTheme.titleLarge),
            ],
            const SizedBox(height: GannetSpacing.md),
            child,
          ],
        ),
      ),
    );
  }
}

/// Token-styled modal dialog helpers.
abstract final class GDialog {
  static Future<T?> show<T>({
    required BuildContext context,
    required WidgetBuilder builder,
    bool barrierDismissible = true,
  }) {
    final colors = GannetColors.of(context);
    return showDialog<T>(
      context: context,
      barrierDismissible: barrierDismissible,
      barrierColor: colors.scrim,
      builder: builder,
    );
  }
}

/// Token-styled dialog frame with panel radius and hairline border.
class GDialogFrame extends StatelessWidget {
  const GDialogFrame({
    super.key,
    required this.title,
    required this.content,
    this.actions = const <Widget>[],
  });

  final String title;
  final Widget content;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return Dialog(
      backgroundColor: colors.panel,
      elevation: 0,
      shape: RoundedRectangleBorder(
        borderRadius: GannetRadii.panelBorder,
        side: BorderSide(
          color: colors.hairlineStrong,
          width: GannetSpacing.hairlineWidth,
        ),
      ),
      child: Padding(
        padding: const EdgeInsets.all(GannetSpacing.lg),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            Text(title, style: textTheme.titleLarge),
            const SizedBox(height: GannetSpacing.md),
            content,
            if (actions.isNotEmpty) ...<Widget>[
              const SizedBox(height: GannetSpacing.lg),
              Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: _spaceActions(actions),
              ),
            ],
          ],
        ),
      ),
    );
  }

  static List<Widget> _spaceActions(List<Widget> actions) {
    if (actions.length <= 1) {
      return actions;
    }
    final spaced = <Widget>[];
    for (var i = 0; i < actions.length; i++) {
      if (i > 0) {
        spaced.add(const SizedBox(width: GannetSpacing.sm));
      }
      spaced.add(actions[i]);
    }
    return spaced;
  }
}
