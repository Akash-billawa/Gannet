import 'package:flutter/material.dart';

import '../data/update_service.dart';
import 'support_card.dart';
import 'theme/gannet_components.dart';
import 'theme/gannet_tokens.dart';

/// Opens the update details modal bottom sheet for [release].
Future<void> showUpdateAvailableSheet(
  BuildContext context, {
  required AppRelease release,
  UrlLauncher? launcher,
  VoidCallback? onPrimary,
  String primaryLabel = 'Get update',
  String? statusText,
}) {
  var handlingAction = false;
  var popped = false;

  return GBottomSheet.show<void>(
    context: context,
    builder: (BuildContext sheetContext) {
      void popSheet() {
        if (popped ||
            !sheetContext.mounted ||
            !(ModalRoute.of(sheetContext)?.isActive ?? false)) {
          return;
        }
        popped = true;
        final navigator = Navigator.of(sheetContext);
        if (navigator.canPop()) {
          navigator.pop();
        }
      }

      return UpdateAvailableSheet(
        release: release,
        primaryLabel: primaryLabel,
        statusText: statusText,
        onGetUpdate: () async {
          if (handlingAction || popped) {
            return;
          }
          handlingAction = true;
          if (onPrimary != null) {
            popSheet();
            onPrimary();
            return;
          }
          final navigator = Navigator.of(sheetContext);
          final ok = await (launcher ?? UrlLauncherImpl()).open(
            release.apkUrl ?? release.pageUrl,
          );
          if (!ok && context.mounted) {
            GSnackbar.show(
              context,
              "Couldn't open your browser.",
              isError: true,
            );
          }
          if (!popped &&
              sheetContext.mounted &&
              (ModalRoute.of(sheetContext)?.isActive ?? false) &&
              navigator.mounted &&
              navigator.canPop()) {
            popped = true;
            navigator.pop();
          }
        },
        onLater: popSheet,
      );
    },
  );
}

/// Compact inline notice displayed on the home screen when an update exists.
class UpdateBanner extends StatelessWidget {
  const UpdateBanner({
    super.key,
    required this.release,
    required this.onGetUpdate,
    required this.onDismiss,
    this.actionLabel = 'Get update',
    this.onAction,
    this.actionEnabled = true,
    this.statusText,
  });

  final AppRelease release;
  final VoidCallback onGetUpdate;
  final VoidCallback onDismiss;
  final String actionLabel;
  final VoidCallback? onAction;
  final bool actionEnabled;
  final String? statusText;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    final updateIcon = Icon(
      Icons.system_update_outlined,
      size: 22,
      color: colors.textPrimary,
    );

    final textColumn = Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      children: <Widget>[
        Text(
          'Gannet ${release.version.display} is available',
          style: textTheme.titleSmall,
          maxLines: null,
          softWrap: true,
        ),
        const SizedBox(height: 2),
        Text(
          statusText ?? 'A newer build is on GitHub Releases.',
          style: textTheme.bodySmall?.copyWith(color: colors.textSecondary),
          softWrap: true,
        ),
      ],
    );

    final actionButton = FilledButton(
      key: const Key('update-banner-action'),
      style: FilledButton.styleFrom(
        minimumSize: const Size(40, 40),
        padding: const EdgeInsets.symmetric(
          horizontal: GannetSpacing.md,
          vertical: GannetSpacing.sm,
        ),
      ),
      onPressed: actionEnabled ? (onAction ?? onGetUpdate) : null,
      child: Text(actionLabel),
    );

    final dismissButton = IconButton(
      key: const Key('update-banner-dismiss'),
      tooltip: 'Dismiss update notice',
      style: IconButton.styleFrom(
        minimumSize: const Size(40, 40),
        padding: EdgeInsets.zero,
      ),
      icon: Icon(Icons.close, color: colors.textSecondary),
      onPressed: onDismiss,
    );

    return Container(
      key: const Key('update-banner'),
      padding: const EdgeInsets.all(GannetSpacing.md),
      decoration: BoxDecoration(
        color: colors.panel,
        borderRadius: GannetRadii.cardBorder,
        border: Border.all(
          color: colors.hairline,
          width: GannetSpacing.hairlineWidth,
        ),
      ),
      child: LayoutBuilder(
        builder: (BuildContext context, BoxConstraints constraints) {
          final isCompact =
              constraints.maxWidth < 420 ||
              MediaQuery.textScalerOf(context).scale(1) > 1.5;
          if (isCompact) {
            return Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: <Widget>[
                Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: <Widget>[
                    Padding(
                      padding: const EdgeInsets.only(top: 2),
                      child: updateIcon,
                    ),
                    const SizedBox(width: GannetSpacing.md),
                    Expanded(child: textColumn),
                    const SizedBox(width: GannetSpacing.xs),
                    dismissButton,
                  ],
                ),
                const SizedBox(height: GannetSpacing.sm),
                Align(
                  alignment: Alignment.centerRight,
                  child: actionButton,
                ),
              ],
            );
          }

          return Row(
            crossAxisAlignment: CrossAxisAlignment.center,
            children: <Widget>[
              updateIcon,
              const SizedBox(width: GannetSpacing.md),
              Expanded(child: textColumn),
              const SizedBox(width: GannetSpacing.sm),
              actionButton,
              const SizedBox(width: GannetSpacing.xs),
              dismissButton,
            ],
          );
        },
      ),
    );
  }
}

/// Modal bottom sheet showing release details and update actions.
class UpdateAvailableSheet extends StatelessWidget {
  const UpdateAvailableSheet({
    super.key,
    required this.release,
    required this.onGetUpdate,
    required this.onLater,
    this.primaryLabel = 'Get update',
    this.statusText,
  });

  final AppRelease release;
  final VoidCallback onGetUpdate;
  final VoidCallback onLater;
  final String primaryLabel;
  final String? statusText;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final trimmedNotes = release.notes.trim();

    return SafeArea(
      key: const Key('update-sheet'),
      top: false,
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(
          GannetSpacing.lg,
          GannetSpacing.md,
          GannetSpacing.lg,
          GannetSpacing.lg,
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
            const SizedBox(height: GannetSpacing.md),
            Text(
              'Gannet ${release.version.display} is available',
              style: textTheme.titleMedium,
            ),
            if (trimmedNotes.isNotEmpty) ...<Widget>[
              const SizedBox(height: GannetSpacing.md),
              ConstrainedBox(
                constraints: const BoxConstraints(maxHeight: 180),
                child: SingleChildScrollView(
                  child: Text(
                    trimmedNotes,
                    style: textTheme.bodySmall?.copyWith(
                      color: colors.textSecondary,
                    ),
                  ),
                ),
              ),
            ],
            if (statusText != null) ...<Widget>[
              const SizedBox(height: GannetSpacing.md),
              Text(
                statusText!,
                style: textTheme.bodySmall?.copyWith(
                  color: colors.textSecondary,
                ),
              ),
            ],
            const SizedBox(height: GannetSpacing.lg),
            SizedBox(
              width: double.infinity,
              child: FilledButton(
                key: const Key('update-sheet-get'),
                onPressed: onGetUpdate,
                child: Text(primaryLabel),
              ),
            ),
            const SizedBox(height: GannetSpacing.sm),
            TextButton(
              key: const Key('update-sheet-later'),
              onPressed: onLater,
              child: const Text('Later'),
            ),
          ],
        ),
      ),
    );
  }
}
