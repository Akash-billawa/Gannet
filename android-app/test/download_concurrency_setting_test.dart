import 'dart:async';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/app.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_settings_store.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/data/state_store.dart';
import 'package:readm/src/data/theme_settings_store.dart';
import 'package:readm/src/ui/settings_screen.dart';
import 'package:readm/src/ui/theme/gannet_theme.dart';

class _FakeDownloadStore implements DownloadStore {
  _FakeDownloadStore(this.tempDir);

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

class _RunnerCall {
  _RunnerCall({
    required this.uri,
    required this.allocateName,
  });

  final Uri uri;
  final FileNameAllocator allocateName;
  final Completer<DownloadResult> completer = Completer<DownloadResult>();
}

void main() {
  late Directory tempDir;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_concurrency_');
  });

  tearDown(() async {
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  group('DownloadSettingsStore and DownloadConcurrencyController', () {
    test('controller defaults to 2, clamps 1..3, notifies, and persists round-trip', () async {
      final stateStore = StateStore(directoryProvider: () async => tempDir);
      final settingsStore = DownloadSettingsStore(stateStore);
      final controller = DownloadConcurrencyController(store: settingsStore);
      addTearDown(controller.dispose);

      expect(controller.value, 2);
      await controller.load();
      expect(controller.value, 2);

      var notifications = 0;
      controller.addListener(() => notifications++);

      await controller.setConcurrency(0);
      expect(controller.value, 1);
      expect(notifications, 1);

      await controller.setConcurrency(9);
      expect(controller.value, 3);
      expect(notifications, 2);

      // Setting the same clamped value does not re-notify.
      await controller.setConcurrency(5);
      expect(controller.value, 3);
      expect(notifications, 2);

      final reloadedStore = DownloadSettingsStore(
        StateStore(directoryProvider: () async => tempDir),
      );
      final reloaded = DownloadConcurrencyController(store: reloadedStore);
      addTearDown(reloaded.dispose);
      await reloaded.load();
      expect(reloaded.value, 3);
    });

    test('StateStore loads invalid, missing, or out-of-range maxConcurrentDownloads as null', () async {
      final stateFile = File('${tempDir.path}/gannet_state.json');

      // Missing key (legacy JSON).
      await stateFile.writeAsString(
        '{"version":1,"appearance":null,"downloads":[]}',
      );
      final storeMissing = StateStore(directoryProvider: () async => tempDir);
      final loadedMissing = await storeMissing.load();
      expect(loadedMissing.maxConcurrentDownloads, isNull);
      expect(storeMissing.isReadOnly, isFalse);

      // Out-of-range key.
      await stateFile.writeAsString(
        '{"version":1,"appearance":null,"maxConcurrentDownloads":5,"downloads":[]}',
      );
      final storeRange = StateStore(directoryProvider: () async => tempDir);
      final loadedRange = await storeRange.load();
      expect(loadedRange.maxConcurrentDownloads, isNull);

      // Wrong type (must not quarantine, loads as null).
      await stateFile.writeAsString(
        '{"version":1,"appearance":"dark","maxConcurrentDownloads":"two","downloads":[]}',
      );
      final storeType = StateStore(directoryProvider: () async => tempDir);
      final loadedType = await storeType.load();
      expect(loadedType.appearance, 'dark');
      expect(loadedType.maxConcurrentDownloads, isNull);

      // DownloadSettingsStore rejects out-of-range on save.
      await DownloadSettingsStore(storeType).save(4);
      final storeAfterSave = StateStore(directoryProvider: () async => tempDir);
      expect((await storeAfterSave.load()).maxConcurrentDownloads, isNull);
    });
  });

  group('SettingsScreen concurrency control & HomeScreen live binding', () {
    testWidgets('SettingsScreen segment updates DownloadConcurrencyController', (
      WidgetTester tester,
    ) async {
      final settingsStore = DownloadSettingsStore(
        StateStore(directoryProvider: () async => tempDir),
      );
      final themeController = ThemeModeController();
      final concurrencyController = DownloadConcurrencyController(
        store: settingsStore,
      );
      addTearDown(() {
        themeController.dispose();
        concurrencyController.dispose();
      });

      await tester.pumpWidget(
        MaterialApp(
          theme: GannetTheme.light(),
          home: SettingsScreen(
            themeController: themeController,
            concurrencyController: concurrencyController,
          ),
        ),
      );

      expect(find.text('Downloads'), findsOneWidget);
      expect(find.text('Concurrent downloads'), findsOneWidget);
      expect(find.byKey(const Key('concurrency-1')), findsOneWidget);
      expect(find.byKey(const Key('concurrency-2')), findsOneWidget);
      expect(find.byKey(const Key('concurrency-3')), findsOneWidget);
      expect(concurrencyController.value, 2);

      await tester.tap(find.byKey(const Key('concurrency-1')));
      await tester.pumpAndSettle();
      expect(concurrencyController.value, 1);

      await tester.tap(find.byKey(const Key('concurrency-3')));
      await tester.pumpAndSettle();
      expect(concurrencyController.value, 3);
    });

    testWidgets(
      'HomeScreen applies controller limit to manager and updates queued downloads live when changed in Settings',
      (WidgetTester tester) async {
        final calls = <_RunnerCall>[];
        final stateStore = StateStore(directoryProvider: () async => tempDir);
        final settingsStore = DownloadSettingsStore(stateStore);
        final concurrencyController = DownloadConcurrencyController(
          store: settingsStore,
        );
        final manager = DownloadManager(
          store: _FakeDownloadStore(tempDir),
          stateStore: stateStore,
          download: (
            uri, {
            required allocateName,
            onProgress,
            cancelToken,
            resume,
          }) {
            final call = _RunnerCall(uri: uri, allocateName: allocateName);
            calls.add(call);
            return call.completer.future;
          },
        );
        addTearDown(() {
          for (final call in calls) {
            if (!call.completer.isCompleted) {
              call.completer.completeError(const DownloadCancelledException());
            }
          }
          manager.dispose();
          concurrencyController.dispose();
        });

        await tester.pumpWidget(
          GannetApp(
            manager: manager,
            concurrencyController: concurrencyController,
          ),
        );

        expect(manager.maxConcurrent, 2);

        final first = manager.start(Uri.parse('https://example.com/1.zip'));
        final second = manager.start(Uri.parse('https://example.com/2.zip'));
        final third = manager.start(Uri.parse('https://example.com/3.zip'));
        await tester.pump();

        expect(calls, hasLength(2));
        expect(first.status, DownloadStatus.downloading);
        expect(second.status, DownloadStatus.downloading);
        expect(third.status, DownloadStatus.queued);
        expect(
          find.descendant(
            of: find.byKey(Key('download-item-${third.id}')),
            matching: find.text('Queued'),
          ),
          findsOneWidget,
        );
        expect(find.byKey(Key('cancel-${third.id}')), findsOneWidget);

        // Open Settings and switch concurrency to 3 -> queued item starts immediately.
        await tester.tap(find.byKey(const Key('home-overflow-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));
        await tester.tap(find.byKey(const Key('home-menu-settings')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        await tester.tap(find.byKey(const Key('concurrency-3')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(manager.maxConcurrent, 3);
        expect(calls, hasLength(3));
        expect(
          manager.items.firstWhere((e) => e.id == third.id).status,
          DownloadStatus.downloading,
        );

        Navigator.of(tester.element(find.byType(SettingsScreen))).pop();
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));
      },
    );
  });
}
