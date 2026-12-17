import 'dart:async';
import 'dart:collection';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:path/path.dart' as p;
import 'package:readm/src/app.dart';
import 'package:readm/src/core/app_version.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/data/state_store.dart';
import 'package:readm/src/data/theme_settings_store.dart';
import 'package:readm/src/data/update_controller.dart';
import 'package:readm/src/data/update_installer.dart';
import 'package:readm/src/data/update_service.dart';
import 'package:readm/src/ui/home_screen.dart';
import 'package:readm/src/ui/settings_screen.dart';
import 'package:readm/src/ui/support_card.dart';
import 'package:readm/src/ui/theme/gannet_theme.dart';
import 'package:readm/src/ui/update_banner.dart';

class _StubDownloadStore implements DownloadStore {
  _StubDownloadStore(this.tempDir);

  final Directory tempDir;

  @override
  Future<Directory> temporaryDirectory() async => tempDir;

  @override
  Future<SavedFile> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  }) async {
    return SavedFile(
      path: 'Download/Gannet/$fileName',
      uri: 'content://media/test/$fileName',
    );
  }

  @override
  Future<void> openFile({required String uri, String? mimeType}) async {}

  @override
  Future<void> shareFile({required String uri, String? mimeType}) async {}

  @override
  Future<void> shareText(String text) async {}

  @override
  Future<bool> fileExists(String uri) async => true;
}

class _FakeChecker implements UpdateChecker {
  final Queue<Future<UpdateCheckResult> Function()> _outcomes =
      Queue<Future<UpdateCheckResult> Function()>();
  int callCount = 0;

  void enqueue(UpdateCheckResult result) {
    _outcomes.add(() async => result);
  }

  @override
  Future<UpdateCheckResult> check() {
    callCount += 1;
    if (_outcomes.isEmpty) {
      throw StateError('No fake UpdateCheckResult queued');
    }
    return _outcomes.removeFirst()();
  }
}

class _FakeUrlLauncher implements UrlLauncher {
  _FakeUrlLauncher({this.result = true});

  bool result;
  final List<String> opened = <String>[];

  String? get last => opened.isEmpty ? null : opened.last;

  @override
  Future<bool> open(String url) async {
    opened.add(url);
    return result;
  }
}

class _FakeInstaller implements UpdateInstaller {
  _FakeInstaller({this.shouldThrow = false, this.message = 'No installer'});

  final List<String> installed = <String>[];
  bool shouldThrow;
  String message;

  @override
  Future<void> install({required String filePath}) async {
    installed.add(filePath);
    if (shouldThrow) {
      throw UpdateInstallException(message);
    }
  }
}

UpdateDownloadController _downloads(
  Directory staging, {
  required Future<DownloadResult> Function(
    Uri uri, {
    required FileNameAllocator allocateName,
    void Function(DownloadProgress)? onProgress,
    CancelToken? cancelToken,
  }) download,
  UpdateInstaller? installer,
}) {
  final controller = UpdateDownloadController(
    stagingDirectoryProvider: () async => staging,
    download: download,
    installer: installer ?? _FakeInstaller(),
    currentVersion: const AppVersion(1, 0, 0),
  );
  addTearDown(controller.dispose);
  return controller;
}

UpdateDownloadFunction _instantDownload(Directory staging) {
  return (
    Uri uri, {
    required FileNameAllocator allocateName,
    void Function(DownloadProgress)? onProgress,
    CancelToken? cancelToken,
  }) async {
    final name = await allocateName('update.apk');
    final file = File(p.join(staging.path, name));
    file.parent.createSync(recursive: true);
    const bytes = <int>[1, 2, 3, 4];
    file.writeAsBytesSync(bytes);
    onProgress?.call(
      DownloadProgress(
        receivedBytes: bytes.length,
        totalBytes: bytes.length,
        bytesPerSecond: 1,
      ),
    );
    return DownloadResult(
      file: file,
      fileName: name,
      mimeType: 'application/vnd.android.package-archive',
      bytes: bytes.length,
    );
  };
}

Future<void> _waitUntil(
  WidgetTester tester,
  bool Function() condition,
) async {
  for (var i = 0; i < 50 && !condition(); i++) {
    await tester.runAsync(
      () => Future<void>.delayed(const Duration(milliseconds: 10)),
    );
    await tester.pump();
  }
}

AppRelease _release({
  AppVersion version = const AppVersion(1, 1, 0),
  String notes = 'Bug fixes and performance improvements.',
}) {
  return AppRelease(
    version: version,
    tagName: 'android-v${version.display}',
    title: 'Gannet Android ${version.display}',
    notes: notes,
    pageUrl:
        'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v${version.display}',
    apkUrl:
        'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v${version.display}/Gannet-${version.display}.apk',
    apkName: 'Gannet-${version.display}.apk',
  );
}

void main() {
  late Directory tempDir;
  late StateStore stateStore;
  late DownloadManager manager;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_update_ui_');
    stateStore = StateStore(directoryProvider: () async => tempDir);
    await stateStore.load();
    manager = DownloadManager(
      store: _StubDownloadStore(tempDir),
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
        resume,
      }) async {
        throw const DownloadCancelledException();
      },
    );
  });

  tearDown(() async {
    manager.dispose();
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  testWidgets('1) update available on startup shows banner and checks once', (
    WidgetTester tester,
  ) async {
    final checker = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(_release()));
    final updateController = UpdateController(
      checker: checker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(updateController.dispose);

    await tester.pumpWidget(
      GannetApp(
        manager: manager,
        updateController: updateController,
      ),
    );
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-banner')), findsOneWidget);
    expect(find.text('Gannet 1.1.0 is available'), findsOneWidget);
    expect(checker.callCount, 1);
  });

  testWidgets('2) banner action opens sheet, starts in-app update download outside the regular list, becomes ready, and installs', (
    WidgetTester tester,
  ) async {
    final release = _release();
    final checker = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(release));
    final launcher = _FakeUrlLauncher();
    final gate = Completer<void>();
    final downloadedUris = <Uri>[];
    final installer = _FakeInstaller();
    final staging = Directory(p.join(tempDir.path, 'staging_2'));
    final pendingManager = DownloadManager(
      store: _StubDownloadStore(tempDir),
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
        resume,
      }) async {
        throw const DownloadCancelledException();
      },
    );
    final updateController = UpdateController(
      checker: checker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final downloads = _downloads(
      staging,
      installer: installer,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) async {
        downloadedUris.add(uri);
        await gate.future;
        return _instantDownload(staging)(
          uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
      },
    );
    addTearDown(() {
      if (!gate.isCompleted) {
        gate.completeError(const DownloadCancelledException());
      }
      pendingManager.dispose();
      updateController.dispose();
    });

    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.light(),
        home: HomeScreen(
          manager: pendingManager,
          updateController: updateController,
          updateDownloads: downloads,
          launcher: launcher,
        ),
      ),
    );
    await tester.pumpAndSettle();

    final actionFinder = find.byKey(const Key('update-banner-action'));
    await tester.tap(actionFinder);
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-sheet')), findsOneWidget);

    await tester.tap(find.byKey(const Key('update-sheet-get')));
    await _waitUntil(tester, () => downloadedUris.isNotEmpty);
    await tester.pump(const Duration(milliseconds: 400));

    expect(find.byKey(const Key('update-sheet')), findsNothing);
    expect(find.text('Downloading Gannet 1.1.0'), findsOneWidget);
    expect(pendingManager.items, isEmpty);
    expect(downloadedUris, <Uri>[Uri.parse(release.apkUrl!)]);
    expect(launcher.opened, isEmpty);
    expect(
      find.descendant(of: actionFinder, matching: find.text('Downloading…')),
      findsOneWidget,
    );
    expect(tester.widget<FilledButton>(actionFinder).onPressed, isNull);

    gate.complete();
    await _waitUntil(tester, () => downloads.isReady);
    await tester.pumpAndSettle();

    expect(find.text('Gannet 1.1.0 is ready to install'), findsOneWidget);
    expect(
      find.descendant(of: actionFinder, matching: find.text('Install update')),
      findsOneWidget,
    );
    expect(tester.widget<FilledButton>(actionFinder).onPressed, isNotNull);
    expect(find.text('Update ready to install.'), findsOneWidget);

    await tester.tap(actionFinder);
    await _waitUntil(tester, () => installer.installed.isNotEmpty);
    await tester.pumpAndSettle();

    expect(installer.installed, hasLength(1));
    expect(installer.installed.single, endsWith('Gannet-1.1.0.apk'));
    expect(pendingManager.items, isEmpty);
  });

  testWidgets('3) dismiss hides banner, persists version, and stays hidden on reload', (
    WidgetTester tester,
  ) async {
    final release = _release();
    final checker1 = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(release));
    final controller1 = UpdateController(
      checker: checker1,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller1.dispose);

    await tester.pumpWidget(
      GannetApp(
        key: const ValueKey<String>('app-1'),
        manager: manager,
        updateController: controller1,
      ),
    );
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-banner')), findsOneWidget);

    await tester.tap(find.byKey(const Key('update-banner-dismiss')));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-banner')), findsNothing);
    expect(stateStore.current.updateDismissedVersion, '1.1.0');

    final checker2 = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(release));
    final controller2 = UpdateController(
      checker: checker2,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller2.dispose);

    await tester.pumpWidget(
      GannetApp(
        key: const ValueKey<String>('app-2'),
        manager: manager,
        updateController: controller2,
      ),
    );
    await tester.pumpAndSettle();

    expect(checker2.callCount, 1);
    expect(find.byKey(const Key('update-banner')), findsNothing);
  });

  testWidgets('4) up to date shows no banner', (WidgetTester tester) async {
    final checker = _FakeChecker()
      ..enqueue(const UpdateCheckResult.upToDate());
    final updateController = UpdateController(
      checker: checker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(updateController.dispose);

    await tester.pumpWidget(
      GannetApp(
        manager: manager,
        updateController: updateController,
      ),
    );
    await tester.pumpAndSettle();

    expect(checker.callCount, 1);
    expect(find.byKey(const Key('update-banner')), findsNothing);
  });

  testWidgets('5) settings row checks updates, handles errors, and opens sheet', (
    WidgetTester tester,
  ) async {
    final release = _release();

    // First verify idle -> tap -> upToDate on SettingsScreen directly.
    final idleChecker = _FakeChecker()
      ..enqueue(const UpdateCheckResult.upToDate());
    final idleController = UpdateController(
      checker: idleChecker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final themeController = ThemeModeController(
      store: ThemeSettingsStore(stateStore),
    );
    addTearDown(() {
      idleController.dispose();
      themeController.dispose();
    });

    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.light(),
        home: SettingsScreen(
          themeController: themeController,
          updateController: idleController,
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('settings-check-updates')), findsOneWidget);
    expect(
      find.text('Check GitHub Releases for a newer version.'),
      findsOneWidget,
    );

    await tester.tap(find.byKey(const Key('settings-check-updates')));
    await tester.pumpAndSettle();

    expect(idleChecker.callCount, 1);
    expect(find.text("You're on the latest version."), findsOneWidget);

    // Now navigate via Home overflow 'More options' -> 'Settings' for failed & updateAvailable.
    final navChecker = _FakeChecker()
      ..enqueue(const UpdateCheckResult.upToDate()) // startup check
      ..enqueue(const UpdateCheckResult.failed('Network error'))
      ..enqueue(UpdateCheckResult.available(release));
    final navController = UpdateController(
      checker: navChecker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final staging = Directory(p.join(tempDir.path, 'staging_5'));
    final downloads = _downloads(
      staging,
      download: _instantDownload(staging),
      installer: _FakeInstaller(),
    );
    addTearDown(navController.dispose);

    await tester.pumpWidget(
      GannetApp(
        key: const ValueKey<String>('settings-nav-app'),
        manager: manager,
        themeController: themeController,
        updateController: navController,
        updateDownloads: downloads,
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.byTooltip('More options'));
    await tester.pumpAndSettle();

    await tester.tap(find.text('Settings'));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('settings-check-updates')), findsOneWidget);

    await tester.tap(find.byKey(const Key('settings-check-updates')));
    await tester.pumpAndSettle();

    expect(find.text("Couldn't check for updates."), findsWidgets);
    expect(find.byType(SnackBar), findsOneWidget);

    await tester.tap(find.byKey(const Key('settings-check-updates')));
    await tester.pumpAndSettle();

    expect(find.text('Gannet 1.1.0 is available.'), findsOneWidget);

    await tester.tap(find.byKey(const Key('settings-check-updates')));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-sheet')), findsOneWidget);

    await tester.tap(find.byKey(const Key('update-sheet-get')));
    await _waitUntil(tester, () => downloads.isReady);
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-sheet')), findsNothing);
    expect(downloads.isReady, isTrue);
    expect(manager.items, isEmpty);
    expect(find.text('Update ready to install.'), findsOneWidget);
  });

  testWidgets('6) large text 2.0 at 360x800 renders banner and sheet without overflow', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(360, 800);
    tester.view.devicePixelRatio = 1.0;
    tester.platformDispatcher.textScaleFactorTestValue = 2.0;
    addTearDown(() {
      tester.platformDispatcher.clearTextScaleFactorTestValue();
      tester.view.reset();
    });

    final release = _release(
      notes: List<String>.filled(12, 'Line of release notes for testing.').join('\n'),
    );
    var getCount = 0;
    var dismissCount = 0;

    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.light(),
        home: Scaffold(
          body: Padding(
            padding: const EdgeInsets.all(16),
            child: UpdateBanner(
              release: release,
              onGetUpdate: () => getCount += 1,
              onDismiss: () => dismissCount += 1,
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(tester.takeException(), isNull);
    expect(find.byKey(const Key('update-banner-action')).hitTestable(), findsOneWidget);
    expect(find.byKey(const Key('update-banner-dismiss')).hitTestable(), findsOneWidget);

    await tester.tap(find.byKey(const Key('update-banner-action')));
    await tester.tap(find.byKey(const Key('update-banner-dismiss')));
    expect(getCount, 1);
    expect(dismissCount, 1);

    var sheetGetCount = 0;
    var sheetLaterCount = 0;
    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.light(),
        home: Scaffold(
          body: UpdateAvailableSheet(
            release: release,
            onGetUpdate: () => sheetGetCount += 1,
            onLater: () => sheetLaterCount += 1,
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(tester.takeException(), isNull);
    expect(find.byKey(const Key('update-sheet-get')).hitTestable(), findsOneWidget);
    expect(find.byKey(const Key('update-sheet-later')).hitTestable(), findsOneWidget);

    await tester.tap(find.byKey(const Key('update-sheet-get')));
    await tester.tap(find.byKey(const Key('update-sheet-later')));
    expect(sheetGetCount, 1);
    expect(sheetLaterCount, 1);
  });

  testWidgets('7) no controller renders no banner and performs no checks', (
    WidgetTester tester,
  ) async {
    await tester.pumpWidget(GannetApp(manager: manager));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-banner')), findsNothing);
  });

  testWidgets('8) release without apkUrl falls back to browser launcher', (
    WidgetTester tester,
  ) async {
    const release = AppRelease(
      version: AppVersion(1, 1, 0),
      tagName: 'android-v1.1.0',
      title: 'Gannet Android 1.1.0',
      notes: 'Bug fixes and performance improvements.',
      pageUrl:
          'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v1.1.0',
    );
    final checker = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(release));
    final launcher = _FakeUrlLauncher();
    final updateController = UpdateController(
      checker: checker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final staging = Directory(p.join(tempDir.path, 'staging_8'));
    final downloads = _downloads(
      staging,
      download: _instantDownload(staging),
    );
    addTearDown(updateController.dispose);

    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.light(),
        home: HomeScreen(
          manager: manager,
          updateController: updateController,
          updateDownloads: downloads,
          launcher: launcher,
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.byKey(const Key('update-banner-action')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('update-sheet-get')));
    await tester.pumpAndSettle();

    expect(launcher.last, release.pageUrl);
    expect(manager.items, isEmpty);
    expect(downloads.isDownloading, isFalse);
    expect(find.byKey(const Key('update-sheet')), findsNothing);

    final failingLauncher = _FakeUrlLauncher(result: false);
    final checkerFail = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(release));
    final controllerFail = UpdateController(
      checker: checkerFail,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final downloadsFail = _downloads(
      staging,
      download: _instantDownload(staging),
    );
    addTearDown(controllerFail.dispose);

    await tester.pumpWidget(
      MaterialApp(
        key: const ValueKey<String>('home-fallback-fail-launch'),
        theme: GannetTheme.light(),
        home: HomeScreen(
          manager: manager,
          updateController: controllerFail,
          updateDownloads: downloadsFail,
          launcher: failingLauncher,
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.byKey(const Key('update-banner-action')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('update-sheet-get')));
    await tester.pumpAndSettle();

    expect(failingLauncher.last, release.pageUrl);
    expect(manager.items, isEmpty);
    expect(downloadsFail.isDownloading, isFalse);
    expect(find.byKey(const Key('update-sheet')), findsNothing);
    expect(find.text("Couldn't open your browser."), findsOneWidget);
  });

  testWidgets('download failure returns banner to Get update and shows error snackbar', (
    WidgetTester tester,
  ) async {
    final release = _release();
    final checker = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(release));
    final updateController = UpdateController(
      checker: checker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final staging = Directory(p.join(tempDir.path, 'staging_fail'));
    final downloads = _downloads(
      staging,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) async {
        throw const DownloadException('boom');
      },
    );
    addTearDown(updateController.dispose);

    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.light(),
        home: HomeScreen(
          manager: manager,
          updateController: updateController,
          updateDownloads: downloads,
        ),
      ),
    );
    await tester.pumpAndSettle();

    final actionFinder = find.byKey(const Key('update-banner-action'));
    await tester.tap(actionFinder);
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('update-sheet-get')));
    await _waitUntil(
      tester,
      () => downloads.phase == UpdateDownloadPhase.failed,
    );
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('update-sheet')), findsNothing);
    expect(find.text('boom'), findsOneWidget);
    expect(
      find.descendant(of: actionFinder, matching: find.text('Get update')),
      findsOneWidget,
    );
    expect(downloads.phase, UpdateDownloadPhase.failed);
    expect(manager.items, isEmpty);
  });

  testWidgets('install failure shows error snackbar and keeps staged file', (
    WidgetTester tester,
  ) async {
    final release = _release();
    final checker = _FakeChecker()
      ..enqueue(UpdateCheckResult.available(release));
    final updateController = UpdateController(
      checker: checker,
      stateStore: stateStore,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final staging = Directory(p.join(tempDir.path, 'staging_install_fail'));
    final installer = _FakeInstaller(shouldThrow: true, message: 'No installer');
    final downloads = _downloads(
      staging,
      download: _instantDownload(staging),
      installer: installer,
    );
    addTearDown(updateController.dispose);

    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.light(),
        home: HomeScreen(
          manager: manager,
          updateController: updateController,
          updateDownloads: downloads,
        ),
      ),
    );
    await tester.pumpAndSettle();

    final actionFinder = find.byKey(const Key('update-banner-action'));
    await tester.tap(actionFinder);
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('update-sheet-get')));
    await _waitUntil(tester, () => downloads.isReady);
    await tester.pumpAndSettle();

    expect(downloads.isReady, isTrue);

    await tester.tap(actionFinder);
    await _waitUntil(tester, () => installer.installed.isNotEmpty);
    await tester.pumpAndSettle();

    expect(find.text('No installer'), findsOneWidget);
    expect(downloads.isReady, isTrue);
    expect(File(downloads.stagedPath!).existsSync(), isTrue);
    expect(manager.items, isEmpty);
  });
}
