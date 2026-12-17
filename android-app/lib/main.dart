import 'dart:io';

import 'package:flutter/widgets.dart';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';

import 'src/app.dart';
import 'src/core/download_engine.dart';
import 'src/data/download_manager.dart';
import 'src/data/download_notifications.dart';
import 'src/data/download_settings_store.dart';
import 'src/data/download_store.dart';
import 'src/data/share_intent_bridge.dart';
import 'src/data/state_store.dart';
import 'src/data/theme_settings_store.dart';
import 'src/data/update_controller.dart';
import 'src/data/update_installer.dart';
import 'src/data/update_service.dart';

Future<Directory> _updateStagingDirectory() async {
  final support = await getApplicationSupportDirectory();
  return Directory(p.join(support.path, 'Download', 'updates'));
}

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final stateStore = StateStore();
  final initialState = await stateStore.load();
  final themeController = ThemeModeController(
    initialMode: ThemeSettingsStore.parseThemeMode(initialState.appearance),
    store: ThemeSettingsStore(stateStore),
  );
  await themeController.load();
  final concurrencyController = DownloadConcurrencyController(
    initialConcurrency:
        DownloadSettingsStore.normalizeOrNull(
          initialState.maxConcurrentDownloads,
        ) ??
        DownloadSettingsStore.defaultConcurrency,
    store: DownloadSettingsStore(stateStore),
  );
  await concurrencyController.load();
  final updateController = UpdateController(
    checker: UpdateService(),
    stateStore: stateStore,
  );
  const store = PlatformDownloadStore();
  final engine = DownloadEngine(
    tempDirectoryProvider: store.temporaryDirectory,
  );
  final notifications = PlatformDownloadNotifications();
  final manager = DownloadManager(
    download: engine.download,
    store: store,
    stateStore: stateStore,
    notifications: notifications,
  );
  manager.setMaxConcurrent(concurrencyController.value);
  await manager.restore();
  final updateEngine = DownloadEngine(
    tempDirectoryProvider: _updateStagingDirectory,
  );
  final updateDownloads = UpdateDownloadController(
    stagingDirectoryProvider: _updateStagingDirectory,
    download: updateEngine.download,
  );
  await updateDownloads.pruneStale();
  final shareIntents = PlatformShareIntentBridge();
  runApp(
    GannetApp(
      manager: manager,
      themeController: themeController,
      concurrencyController: concurrencyController,
      updateController: updateController,
      updateDownloads: updateDownloads,
      shareIntents: shareIntents,
    ),
  );
}
