import 'package:flutter/material.dart';

import 'data/download_manager.dart';
import 'data/download_settings_store.dart';
import 'data/share_intent_bridge.dart';
import 'data/theme_settings_store.dart';
import 'data/update_controller.dart';
import 'data/update_installer.dart';
import 'ui/home_screen.dart';
import 'ui/qr_tools_screen.dart';
import 'ui/theme/gannet_theme.dart';

/// Root Material 3 application widget for Gannet.
class GannetApp extends StatefulWidget {
  const GannetApp({
    super.key,
    required this.manager,
    this.scannerBuilder,
    this.themeController,
    this.concurrencyController,
    this.updateController,
    this.updateDownloads,
    this.shareIntents,
  });

  final DownloadManager manager;
  final ScannerBuilder? scannerBuilder;
  final ThemeModeController? themeController;
  final DownloadConcurrencyController? concurrencyController;
  final UpdateController? updateController;
  final UpdateDownloadController? updateDownloads;
  final ShareIntentBridge? shareIntents;

  @override
  State<GannetApp> createState() => _GannetAppState();
}

class _GannetAppState extends State<GannetApp> {
  ThemeModeController? _ownedThemeController;

  ThemeModeController get _themeController =>
      widget.themeController ?? (_ownedThemeController ??= ThemeModeController());

  @override
  void dispose() {
    _ownedThemeController?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final controller = _themeController;
    return ValueListenableBuilder<ThemeMode>(
      valueListenable: controller,
      builder: (BuildContext context, ThemeMode themeMode, _) {
        return MaterialApp(
          title: 'Gannet',
          debugShowCheckedModeBanner: false,
          theme: GannetTheme.light(),
          darkTheme: GannetTheme.dark(),
          themeMode: themeMode,
          home: HomeScreen(
            manager: widget.manager,
            scannerBuilder: widget.scannerBuilder,
            themeController: controller,
            concurrencyController: widget.concurrencyController,
            updateController: widget.updateController,
            updateDownloads: widget.updateDownloads,
            shareIntents: widget.shareIntents,
          ),
        );
      },
    );
  }
}
