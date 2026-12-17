import 'package:flutter/material.dart';

import '../core/app_version.dart';
import '../data/download_settings_store.dart';
import '../data/theme_settings_store.dart';
import '../data/update_controller.dart';
import '../data/update_installer.dart';
import '../data/update_service.dart';
import 'support_card.dart';
import 'theme/gannet_components.dart';
import 'theme/gannet_tokens.dart';
import 'update_banner.dart';

const String _privacyPolicyUrl =
    'https://github.com/Akash-billawa/Gannet/blob/main/PRIVACY.md';

/// Segmented control widget for selecting [ThemeMode] (System / Dark / Light).
class ThemeModeSettingControl extends StatelessWidget {
  const ThemeModeSettingControl({
    super.key = const Key('theme-mode-setting'),
    required this.themeController,
  });

  final ThemeModeController themeController;

  @override
  Widget build(BuildContext context) {
    return ValueListenableBuilder<ThemeMode>(
      valueListenable: themeController,
      builder: (BuildContext context, ThemeMode mode, _) {
        return GFilterSegments<ThemeMode>(
          selected: mode,
          onSelected: themeController.setThemeMode,
          options: const <GSegmentOption<ThemeMode>>[
            GSegmentOption<ThemeMode>(
              value: ThemeMode.system,
              label: 'System',
              itemKey: Key('theme-mode-system'),
            ),
            GSegmentOption<ThemeMode>(
              value: ThemeMode.dark,
              label: 'Dark',
              itemKey: Key('theme-mode-dark'),
            ),
            GSegmentOption<ThemeMode>(
              value: ThemeMode.light,
              label: 'Light',
              itemKey: Key('theme-mode-light'),
            ),
          ],
        );
      },
    );
  }
}

/// Segmented control widget for selecting concurrent downloads (`1`, `2`, `3`).
class DownloadConcurrencySettingControl extends StatelessWidget {
  const DownloadConcurrencySettingControl({
    super.key = const Key('concurrency-setting'),
    required this.concurrencyController,
  });

  final DownloadConcurrencyController concurrencyController;

  @override
  Widget build(BuildContext context) {
    return ValueListenableBuilder<int>(
      valueListenable: concurrencyController,
      builder: (BuildContext context, int limit, _) {
        return GFilterSegments<int>(
          selected: limit,
          onSelected: concurrencyController.setConcurrency,
          options: const <GSegmentOption<int>>[
            GSegmentOption<int>(
              value: 1,
              label: '1',
              itemKey: Key('concurrency-1'),
            ),
            GSegmentOption<int>(
              value: 2,
              label: '2',
              itemKey: Key('concurrency-2'),
            ),
            GSegmentOption<int>(
              value: 3,
              label: '3',
              itemKey: Key('concurrency-3'),
            ),
          ],
        );
      },
    );
  }
}

/// Settings screen hosting appearance preferences.
class SettingsScreen extends StatelessWidget {
  const SettingsScreen({
    super.key,
    required this.themeController,
    this.concurrencyController,
    this.updateController,
    this.updateDownloads,
    this.launcher,
    this.onGetUpdate,
  });

  final ThemeModeController themeController;
  final DownloadConcurrencyController? concurrencyController;
  final UpdateController? updateController;
  final UpdateDownloadController? updateDownloads;
  final UrlLauncher? launcher;
  final void Function(AppRelease release)? onGetUpdate;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return Scaffold(
      appBar: const GTopBar(
        title: 'Settings',
        showLogo: false,
      ),
      body: ListView(
        padding: const EdgeInsets.all(GannetSpacing.lg),
        children: <Widget>[
          Container(
            padding: const EdgeInsets.all(GannetSpacing.lg),
            decoration: BoxDecoration(
              color: colors.panel,
              borderRadius: GannetRadii.cardBorder,
              border: Border.all(
                color: colors.hairline,
                width: GannetSpacing.hairlineWidth,
              ),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: <Widget>[
                Text('Appearance', style: textTheme.titleMedium),
                const SizedBox(height: GannetSpacing.xs),
                Text(
                  'Choose how Gannet looks on this device.',
                  style: textTheme.bodyMedium?.copyWith(
                    color: colors.textSecondary,
                  ),
                ),
                const SizedBox(height: GannetSpacing.md),
                ThemeModeSettingControl(themeController: themeController),
              ],
            ),
          ),
          if (concurrencyController != null) ...<Widget>[
            const SizedBox(height: GannetSpacing.lg),
            Container(
              key: const Key('settings-downloads-card'),
              padding: const EdgeInsets.all(GannetSpacing.lg),
              decoration: BoxDecoration(
                color: colors.panel,
                borderRadius: GannetRadii.cardBorder,
                border: Border.all(
                  color: colors.hairline,
                  width: GannetSpacing.hairlineWidth,
                ),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: <Widget>[
                  Text('Downloads', style: textTheme.titleMedium),
                  const SizedBox(height: GannetSpacing.xs),
                  Text('Concurrent downloads', style: textTheme.titleSmall),
                  const SizedBox(height: GannetSpacing.xs),
                  Text(
                    'Maximum active downloads running at the same time.',
                    style: textTheme.bodyMedium?.copyWith(
                      color: colors.textSecondary,
                    ),
                  ),
                  const SizedBox(height: GannetSpacing.md),
                  DownloadConcurrencySettingControl(
                    concurrencyController: concurrencyController!,
                  ),
                ],
              ),
            ),
          ],
          const SizedBox(height: GannetSpacing.lg),
          Container(
            padding: const EdgeInsets.all(GannetSpacing.lg),
            decoration: BoxDecoration(
              color: colors.panel,
              borderRadius: GannetRadii.cardBorder,
              border: Border.all(
                color: colors.hairline,
                width: GannetSpacing.hairlineWidth,
              ),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: <Widget>[
                SizedBox(
                  key: const Key('settings-download-folder'),
                  height: 56,
                  child: Column(
                    mainAxisAlignment: MainAxisAlignment.center,
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: <Widget>[
                      Text('Download folder', style: textTheme.titleSmall),
                      const SizedBox(height: 2),
                      Text(
                        'Download/Gannet',
                        style: GannetTypography.mono(
                          colors,
                          size: GannetTypography.metaSize,
                          color: colors.textSecondary,
                          tabular: false,
                        ),
                      ),
                    ],
                  ),
                ),
                Padding(
                  padding: const EdgeInsets.symmetric(
                    vertical: GannetSpacing.md,
                  ),
                  child: Divider(
                    height: GannetSpacing.hairlineWidth,
                    thickness: GannetSpacing.hairlineWidth,
                    color: colors.hairline,
                  ),
                ),
                _SettingsUpdateRow(
                  key: const Key('settings-check-updates'),
                  controller: updateController,
                  downloads: updateDownloads,
                  launcher: launcher,
                  onGetUpdate: onGetUpdate,
                ),
                Padding(
                  padding: const EdgeInsets.symmetric(
                    vertical: GannetSpacing.md,
                  ),
                  child: Divider(
                    height: GannetSpacing.hairlineWidth,
                    thickness: GannetSpacing.hairlineWidth,
                    color: colors.hairline,
                  ),
                ),
                _SettingsLinkRow(
                  rowKey: const Key('settings-licenses'),
                  label: 'Open-source licenses',
                  onTap: () => showLicensePage(
                    context: context,
                    applicationName: 'Gannet',
                    applicationVersion: appVersionFull,
                  ),
                ),
                Padding(
                  padding: const EdgeInsets.symmetric(
                    vertical: GannetSpacing.md,
                  ),
                  child: Divider(
                    height: GannetSpacing.hairlineWidth,
                    thickness: GannetSpacing.hairlineWidth,
                    color: colors.hairline,
                  ),
                ),
                _SettingsLinkRow(
                  rowKey: const Key('settings-privacy'),
                  label: 'Privacy',
                  onTap: () => UrlLauncherImpl().open(_privacyPolicyUrl),
                ),
              ],
            ),
          ),
          const SizedBox(height: GannetSpacing.lg),
          SupportAboutSection(launcher: UrlLauncherImpl()),
          const SizedBox(height: GannetSpacing.md),
          Center(
            child: Text(
              appVersionLabel,
              style: GannetTypography.mono(
                colors,
                color: colors.textMuted,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _SettingsUpdateRow extends StatefulWidget {
  const _SettingsUpdateRow({
    super.key,
    required this.controller,
    this.downloads,
    this.launcher,
    this.onGetUpdate,
  });

  final UpdateController? controller;
  final UpdateDownloadController? downloads;
  final UrlLauncher? launcher;
  final void Function(AppRelease release)? onGetUpdate;

  @override
  State<_SettingsUpdateRow> createState() => _SettingsUpdateRowState();
}

class _SettingsUpdateRowState extends State<_SettingsUpdateRow> {
  String _updateProgressText(UpdateDownloadController downloads) {
    final p = downloads.progress;
    return p == null
        ? 'Downloading update…'
        : 'Downloading update… ${(p * 100).round()}%';
  }

  Future<void> _onTap() async {
    final controller = widget.controller;
    if (controller == null) {
      return;
    }
    final release = controller.release;
    if (controller.phase == UpdateCheckPhase.updateAvailable &&
        release != null) {
      final downloads = widget.downloads;
      final ready = downloads?.hasStagedFor(release.version) ?? false;
      final downloading = downloads != null &&
          downloads.isDownloading &&
          downloads.release?.version.display == release.version.display;
      await showUpdateAvailableSheet(
        context,
        release: release,
        launcher: widget.launcher,
        primaryLabel: ready ? 'Install update' : 'Get update',
        statusText: ready
            ? 'Update ready to install.'
            : (downloading ? _updateProgressText(downloads) : null),
        onPrimary: ready && downloads != null
            ? () async {
                final ok = await downloads.install();
                if (!ok && mounted) {
                  GSnackbar.show(
                    context,
                    downloads.errorMessage ?? "Couldn't start the installer.",
                    isError: true,
                  );
                }
              }
            : ((release.apkUrl != null && widget.onGetUpdate != null)
                ? () {
                    final cb = widget.onGetUpdate;
                    if (cb != null) cb(release);
                  }
                : null),
      );
      return;
    }
    await controller.check();
    if (!mounted) {
      return;
    }
    if (controller.phase == UpdateCheckPhase.failed) {
      GSnackbar.show(
        context,
        "Couldn't check for updates.",
        isError: true,
      );
    }
  }

  Widget _buildRow(BuildContext context, UpdateController? controller) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final phase = controller?.phase ?? UpdateCheckPhase.idle;
    final release = controller?.release;
    final downloads = widget.downloads;
    final availableSubtitle = () {
      if (release == null) {
        return 'Gannet  is available.';
      }
      if (downloads != null &&
          downloads.release?.version.display == release.version.display) {
        if (downloads.isDownloading) {
          return _updateProgressText(downloads);
        }
        if (downloads.hasStagedFor(release.version)) {
          return 'Update ready to install.';
        }
      }
      return 'Gannet ${release.version.display} is available.';
    }();
    final subtitle = switch (phase) {
      UpdateCheckPhase.idle => 'Check GitHub Releases for a newer version.',
      UpdateCheckPhase.checking => 'Checking...',
      UpdateCheckPhase.upToDate => "You're on the latest version.",
      UpdateCheckPhase.updateAvailable => availableSubtitle,
      UpdateCheckPhase.failed => "Couldn't check for updates.",
    };
    final isChecking = phase == UpdateCheckPhase.checking;

    return Material(
      color: Colors.transparent,
      borderRadius: GannetRadii.buttonBorder,
      child: InkWell(
        borderRadius: GannetRadii.buttonBorder,
        onTap: controller == null ? null : _onTap,
        child: ConstrainedBox(
          constraints: const BoxConstraints(minHeight: 56),
          child: Padding(
            padding: const EdgeInsets.symmetric(vertical: GannetSpacing.xs),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.center,
              children: <Widget>[
                Expanded(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: <Widget>[
                      Text('Check for updates', style: textTheme.bodyMedium),
                      const SizedBox(height: 2),
                      Text(
                        subtitle,
                        maxLines: 2,
                        softWrap: true,
                        overflow: TextOverflow.ellipsis,
                        style: textTheme.bodySmall?.copyWith(
                          color: colors.textSecondary,
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(width: GannetSpacing.sm),
                if (isChecking)
                  const SizedBox(
                    width: 16,
                    height: 16,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  )
                else
                  Icon(Icons.chevron_right, color: colors.textMuted),
              ],
            ),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final controller = widget.controller;
    if (controller == null) {
      return _buildRow(context, null);
    }
    return ListenableBuilder(
      listenable: Listenable.merge(<Listenable>[
        controller,
        if (widget.downloads != null) widget.downloads!,
      ]),
      builder: (BuildContext context, _) => _buildRow(context, controller),
    );
  }
}

class _SettingsLinkRow extends StatelessWidget {
  const _SettingsLinkRow({
    required this.rowKey,
    required this.label,
    required this.onTap,
  });

  final Key rowKey;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return Material(
      color: Colors.transparent,
      borderRadius: GannetRadii.buttonBorder,
      child: InkWell(
        key: rowKey,
        borderRadius: GannetRadii.buttonBorder,
        onTap: onTap,
        child: SizedBox(
          height: 56,
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.center,
            children: <Widget>[
              Expanded(
                child: Text(label, style: textTheme.bodyMedium),
              ),
              Icon(Icons.chevron_right, color: colors.textMuted),
            ],
          ),
        ),
      ),
    );
  }
}
