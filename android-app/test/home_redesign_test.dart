import 'dart:async';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/app.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/ui/download_list_filter.dart';
import 'package:readm/src/ui/download_row.dart';
import 'package:readm/src/ui/theme/gannet_components.dart';
import 'package:readm/src/ui/theme/gannet_tokens.dart';

class _RecordingDownloadStore implements DownloadStore {
  _RecordingDownloadStore(this.tempDir);

  final Directory tempDir;
  final List<String> openedUris = <String>[];
  final List<String> sharedUris = <String>[];
  final List<SavedFile> savedFiles = <SavedFile>[];
  bool Function(String uri)? fileExistsHandler;

  @override
  Future<Directory> temporaryDirectory() async => tempDir;

  @override
  Future<SavedFile> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  }) async {
    final saved = SavedFile(
      path: 'Download/Gannet/$fileName',
      uri: 'content://media/test/$fileName',
    );
    savedFiles.add(saved);
    return saved;
  }

  @override
  Future<void> openFile({required String uri, String? mimeType}) async {
    openedUris.add(uri);
  }

  @override
  Future<void> shareFile({required String uri, String? mimeType}) async {
    sharedUris.add(uri);
  }

  @override
  Future<void> shareText(String text) async {}

  @override
  Future<bool> fileExists(String uri) async =>
      fileExistsHandler?.call(uri) ?? true;
}

class _RunnerCall {
  _RunnerCall({
    required this.uri,
    required this.allocateName,
    this.onProgress,
    this.cancelToken,
    this.resume,
  });

  final Uri uri;
  final FileNameAllocator allocateName;
  final void Function(DownloadProgress)? onProgress;
  final CancelToken? cancelToken;
  final DownloadResumeInfo? resume;
  final Completer<DownloadResult> completer = Completer<DownloadResult>();
}

void main() {
  group('DownloadRow helpers', () {
    test('middleEllipsis keeps short names and preserves short extensions', () {
      expect(middleEllipsis('short.zip'), 'short.zip');

      final truncated = middleEllipsis(
        'very_long_archive_filename_for_release_build.tar.gz',
        maxLength: 24,
      );
      expect(truncated.length, lessThanOrEqualTo(24));
      expect(truncated, contains('…'));
      expect(truncated, endsWith('.gz'));

      final longExt = middleEllipsis(
        'filename_with.verylongextension',
        maxLength: 18,
      );
      expect(longExt.length, lessThanOrEqualTo(18));
      expect(longExt, contains('…'));

      final longReport = middleEllipsis(
        'a-very-long-report-final-version-2026.pdf',
      );
      expect(longReport, endsWith('.pdf'));
      expect(longReport, contains('…'));
      expect(longReport.length, lessThanOrEqualTo(30));
    });

    test('formatTimeRemaining formats seconds, ceil minutes, and hours', () {
      expect(
        formatTimeRemaining(
          receivedBytes: 500,
          totalBytes: null,
          bytesPerSecond: 100,
        ),
        isNull,
      );
      expect(
        formatTimeRemaining(
          receivedBytes: 500,
          totalBytes: 500,
          bytesPerSecond: 100,
        ),
        isNull,
      );
      expect(
        formatTimeRemaining(
          receivedBytes: 100,
          totalBytes: 500,
          bytesPerSecond: 0,
        ),
        isNull,
      );
      expect(
        formatTimeRemaining(
          receivedBytes: 0,
          totalBytes: 450,
          bytesPerSecond: 10,
        ),
        '45 s left',
      );
      expect(
        formatTimeRemaining(
          receivedBytes: 0,
          totalBytes: 610,
          bytesPerSecond: 10,
        ),
        '2 m left',
      );
      expect(
        formatTimeRemaining(
          receivedBytes: 0,
          totalBytes: 36610,
          bytesPerSecond: 10,
        ),
        '1 h 2 m left',
      );
    });

    test('formatFinishedTime formats today, yesterday, and older dates', () {
      final now = DateTime(2026, 12, 15, 14, 30);
      expect(
        formatFinishedTime(DateTime(2026, 12, 15, 9, 5), now),
        'Today 09:05',
      );
      expect(
        formatFinishedTime(DateTime(2026, 12, 14, 23, 45), now),
        'Yesterday 23:45',
      );
      expect(
        formatFinishedTime(DateTime(2026, 11, 5, 9, 5), now),
        '5 Nov 09:05',
      );
      expect(
        formatFinishedTime(
          DateTime(2026, 2, 28, 8, 0),
          DateTime(2026, 3, 1, 10, 0),
        ),
        'Yesterday 08:00',
      );
    });
  });

  group('Home redesign', () {
    late Directory tempDir;
    late _RecordingDownloadStore store;
    late List<_RunnerCall> calls;
    late DownloadManager manager;

    setUp(() async {
      tempDir = await Directory.systemTemp.createTemp('readm_home_redesign_');
      store = _RecordingDownloadStore(tempDir);
      calls = <_RunnerCall>[];
      manager = DownloadManager(
        store: store,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) {
          final call = _RunnerCall(
            uri: uri,
            allocateName: allocateName,
            onProgress: onProgress,
            cancelToken: cancelToken,
            resume: resume,
          );
          calls.add(call);
          return call.completer.future;
        },
      );
    });

    tearDown(() async {
      for (final call in calls) {
        if (!call.completer.isCompleted) {
          call.completer.completeError(const DownloadCancelledException());
        }
      }
      manager.dispose();
      if (await tempDir.exists()) {
        await tempDir.delete(recursive: true);
      }
    });

    Widget buildApp() => GannetApp(manager: manager);

    Future<void> waitForStatus(String id, DownloadStatus status, WidgetTester tester) async {
      for (var i = 0; i < 50; i++) {
        final match = manager.items.where((item) => item.id == id);
        if (match.isNotEmpty && match.first.status == status) {
          break;
        }
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(milliseconds: 10)),
        );
        await tester.pump();
      }
      await tester.pump();
    }

    testWidgets('empty state shows simplified copy and top Add URL opens sheet', (
      WidgetTester tester,
    ) async {
      await tester.pumpWidget(buildApp());

      expect(find.text('No downloads yet'), findsOneWidget);
      expect(
        find.text('Tap Add URL, or the QR icon to scan.'),
        findsOneWidget,
      );
      expect(find.byKey(const Key('empty-add-url')), findsNothing);
      expect(find.byKey(const Key('empty-scan-qr')), findsNothing);

      await tester.tap(find.byKey(const Key('add-url-button')));
      await tester.pumpAndSettle();

      expect(find.byKey(const Key('url-field')), findsOneWidget);
    });

    testWidgets(
      'add sheet validates, decodes percent-encoded URL, previews, and submits',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        await tester.tap(find.byKey(const Key('add-url-button')));
        await tester.pumpAndSettle();

        expect(
          tester
              .widget<GPrimaryButton>(find.byKey(const Key('download-button')))
              .onPressed,
          isNull,
        );

        await tester.enterText(
          find.byKey(const Key('url-field')),
          'ftp://bad/x.zip',
        );
        await tester.pump();

        expect(find.text('Enter a valid http(s) link'), findsOneWidget);
        expect(
          tester
              .widget<GPrimaryButton>(find.byKey(const Key('download-button')))
              .onPressed,
          isNull,
        );

        await tester.enterText(
          find.byKey(const Key('url-field')),
          'https%3A%2F%2Fexample.com%2Fenc.zip',
        );
        await tester.pump();

        expect(find.byKey(const Key('add-url-preview')), findsOneWidget);
        expect(
          tester
              .widget<GPrimaryButton>(find.byKey(const Key('download-button')))
              .onPressed,
          isNotNull,
        );

        await tester.tap(find.byKey(const Key('download-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(calls, hasLength(1));
        expect(calls.single.uri.toString(), 'https://example.com/enc.zip');
        expect(find.byKey(const Key('url-field')), findsNothing);
      },
    );

    testWidgets(
      'add sheet normalizes incrementally typed percent-encoded URL at submit',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        await tester.tap(find.byKey(const Key('add-url-button')));
        await tester.pumpAndSettle();

        final urlField = find.byKey(const Key('url-field'));
        await tester.enterText(urlField, 'https%3A%2F%2Fexample.com');
        await tester.pump();

        final controller = tester.widget<TextField>(urlField).controller!;
        await tester.enterText(urlField, '${controller.text}%2Freport.pdf');
        await tester.pump();

        await tester.tap(find.byKey(const Key('download-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(calls, hasLength(1));
        expect(calls.single.uri.toString(), 'https://example.com/report.pdf');
      },
    );

    testWidgets('paste button populates field from clipboard and shows preview', (
      WidgetTester tester,
    ) async {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(SystemChannels.platform, (call) async {
        if (call.method == 'Clipboard.getData') {
          return <String, dynamic>{'text': 'https://example.com/pasted.zip'};
        }
        return null;
      });
      addTearDown(() {
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(SystemChannels.platform, null);
      });

      await tester.pumpWidget(buildApp());

      await tester.tap(find.byKey(const Key('add-url-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('add-url-paste')));
      await tester.pump();

      final field = tester.widget<TextField>(find.byKey(const Key('url-field')));
      expect(field.controller?.text, 'https://example.com/pasted.zip');
      expect(find.byKey(const Key('add-url-preview')), findsOneWidget);
    });

    testWidgets(
      'status filters, category filters, search, status strip, row actions, details, and remove flow work end-to-end',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(1080, 1920);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(buildApp());

        final pdfItem = manager.start(
          Uri.parse('https://example.com/manual.pdf'),
        );
        final mp3Item = manager.start(
          Uri.parse('https://example.com/track.mp3'),
        );
        final zipItem = manager.start(
          Uri.parse('https://example.com/package.zip'),
        );
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/manual.pdf');
          await tempFile.writeAsBytes(List<int>.filled(32, 7));
          calls[0].completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'manual.pdf',
              bytes: 32,
            ),
          );
          calls[2].completer.completeError(
            const DownloadException('HTTP 503 Service Unavailable'),
          );
        });

        await waitForStatus(pdfItem.id, DownloadStatus.completed, tester);
        await waitForStatus(zipItem.id, DownloadStatus.failed, tester);

        expect(
          tester.widget<Text>(find.byKey(const Key('home-status-strip'))).data,
          '1 running · 1 finished · 1 failed',
        );
        expect(find.text('All downloads · 3'), findsOneWidget);

        await tester.tap(find.byKey(const Key('filter-failed')));
        await tester.pump();
        expect(find.text('Failed · 1'), findsOneWidget);
        expect(find.byKey(Key('download-item-${zipItem.id}')), findsOneWidget);
        expect(find.byKey(Key('download-item-${pdfItem.id}')), findsNothing);
        expect(find.byKey(Key('download-item-${mp3Item.id}')), findsNothing);

        await tester.tap(find.byKey(const Key('filter-all')));
        await tester.pump();
        await tester.tap(find.byKey(const Key('category-filter-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));
        await tester.tap(find.byKey(const Key('category-option-documents')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));
        expect(find.byKey(Key('download-item-${pdfItem.id}')), findsOneWidget);
        expect(find.byKey(Key('download-item-${mp3Item.id}')), findsNothing);
        expect(find.byKey(Key('download-item-${zipItem.id}')), findsNothing);

        await tester.tap(find.byKey(const Key('category-filter-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));
        await tester.tap(find.byKey(const Key('category-option-all')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        await tester.tap(find.byKey(const Key('home-search-button')));
        await tester.pump();
        await tester.enterText(
          find.byKey(const Key('home-search-field')),
          'MP3',
        );
        await tester.pump();
        expect(find.byKey(Key('download-item-${mp3Item.id}')), findsOneWidget);
        expect(find.byKey(Key('download-item-${pdfItem.id}')), findsNothing);
        expect(find.byKey(Key('download-item-${zipItem.id}')), findsNothing);

        await tester.tap(find.byKey(const Key('home-search-button')));
        await tester.pump();
        expect(find.byKey(Key('download-item-${pdfItem.id}')), findsOneWidget);
        expect(find.byKey(Key('download-item-${mp3Item.id}')), findsOneWidget);
        expect(find.byKey(Key('download-item-${zipItem.id}')), findsOneWidget);

        // Retry on failed row.
        final callsBeforeRetry = calls.length;
        await tester.ensureVisible(find.byKey(Key('retry-${zipItem.id}')));
        await tester.tap(find.byKey(Key('retry-${zipItem.id}')));
        await tester.pump();
        expect(calls.length, callsBeforeRetry + 1);
        expect(
          manager.items.firstWhere((e) => e.id == zipItem.id).status,
          DownloadStatus.downloading,
        );

        // Fail the retried zip download so we can test failed details & remove.
        calls.last.completer.completeError(
          const DownloadException('HTTP 503 Service Unavailable'),
        );
        await waitForStatus(zipItem.id, DownloadStatus.failed, tester);

        // Cancel on downloading mp3 row via overflow menu.
        expect(find.byKey(Key('pause-${mp3Item.id}')), findsOneWidget);
        await tester.tap(find.byKey(Key('row-menu-${mp3Item.id}')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 300));
        await tester.tap(find.byKey(Key('row-cancel-${mp3Item.id}')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 300));
        expect(calls[1].cancelToken?.isCancelled, isTrue);
        expect(calls[1].cancelToken?.isPaused, isFalse);
        calls[1].completer.completeError(const DownloadCancelledException());
        await waitForStatus(mp3Item.id, DownloadStatus.cancelled, tester);

        // Completed row details -> Open calls store.openFile with savedUri.
        await tester.ensureVisible(
          find.byKey(Key('download-item-${pdfItem.id}')),
        );
        await tester.pumpAndSettle();
        await tester.tap(
          find
              .descendant(
                of: find.byKey(Key('download-item-${pdfItem.id}')),
                matching: find.byType(InkWell),
              )
              .first,
        );
        await tester.pumpAndSettle();
        expect(find.byKey(const Key('details-open')), findsOneWidget);
        await tester.tap(find.byKey(const Key('details-open')));
        await tester.pump();
        expect(store.openedUris, contains('content://media/test/manual.pdf'));

        Navigator.of(
          tester.element(find.byKey(const Key('details-open'))),
        ).pop();
        await tester.pumpAndSettle();

        // Failed row details -> plain summary + expandable raw details.
        await tester.ensureVisible(
          find.byKey(Key('download-item-${zipItem.id}')),
        );
        await tester.pumpAndSettle();
        await tester.tap(
          find
              .descendant(
                of: find.byKey(Key('download-item-${zipItem.id}')),
                matching: find.byType(InkWell),
              )
              .first,
        );
        await tester.pumpAndSettle();
        expect(
          find.text('The server had a problem (503).'),
          findsWidgets,
        );
        await tester.ensureVisible(
          find.byKey(const Key('details-error-toggle')),
        );
        await tester.tap(find.byKey(const Key('details-error-toggle')));
        await tester.pump();
        final rawText = tester.widget<SelectableText>(
          find.byKey(const Key('details-error-raw')),
        );
        expect(rawText.data, contains('HTTP 503'));

        Navigator.of(
          tester.element(find.byKey(const Key('details-error-toggle'))),
        ).pop();
        await tester.pumpAndSettle();

        // Remove via row overflow menu + confirm dialog.
        await tester.ensureVisible(find.byKey(Key('row-menu-${zipItem.id}')));
        await tester.tap(find.byKey(Key('row-menu-${zipItem.id}')));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(Key('row-remove-${zipItem.id}')));
        await tester.pumpAndSettle();

        expect(
          find.textContaining('stays saved on your device'),
          findsOneWidget,
        );
        await tester.tap(find.byKey(const Key('remove-confirm')));
        await tester.pumpAndSettle();

        expect(find.byKey(Key('download-item-${zipItem.id}')), findsNothing);
      },
    );

    testWidgets('status strip clears bottom gesture-bar padding', (
      WidgetTester tester,
    ) async {
      const surfaceHeight = 1920.0;
      tester.view.physicalSize = const Size(1080, surfaceHeight);
      tester.view.devicePixelRatio = 1.0;
      tester.view.padding = const FakeViewPadding(bottom: 32);
      addTearDown(tester.view.reset);

      await tester.pumpWidget(buildApp());

      manager.start(Uri.parse('https://example.com/manual.pdf'));
      await tester.pump();

      expect(
        tester.getRect(find.byKey(const Key('home-status-strip'))).bottom,
        lessThanOrEqualTo(surfaceHeight - 32 + 1),
      );
    });

    testWidgets(
      'status strip hides when empty and shows exact non-zero parts for failed-only download',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        expect(find.byKey(const Key('home-status-strip')), findsNothing);

        final failedItem = manager.start(
          Uri.parse('https://example.com/broken.zip'),
        );
        await tester.pump();

        calls.single.completer.completeError(
          const DownloadException('HTTP 503 Service Unavailable'),
        );
        await waitForStatus(failedItem.id, DownloadStatus.failed, tester);

        expect(
          tester.widget<Text>(find.byKey(const Key('home-status-strip'))).data,
          '1 failed',
        );
      },
    );

    testWidgets(
      'adding a download via Add URL sheet resets active filters and search and scrolls new row into view',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(1080, 1200);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(buildApp());

        for (var i = 0; i < 8; i++) {
          final item = manager.start(
            Uri.parse('https://example.com/archive_$i.zip'),
          );
          await tester.pump();
          calls.last.completer.completeError(
            const DownloadException('HTTP 500 Internal Server Error'),
          );
          await waitForStatus(item.id, DownloadStatus.failed, tester);
        }

        await tester.tap(find.byKey(const Key('home-search-button')));
        await tester.pump();
        await tester.enterText(
          find.byKey(const Key('home-search-field')),
          'archive_0',
        );
        await tester.pump();
        await tester.tap(find.byKey(const Key('filter-downloading')));
        await tester.pump();
        await tester.tap(find.byKey(const Key('category-filter-button')));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('category-option-programs')));
        await tester.pumpAndSettle();

        await tester.tap(find.byKey(const Key('add-url-button')));
        await tester.pumpAndSettle();

        await tester.enterText(
          find.byKey(const Key('url-field')),
          'https://example.com/guide.pdf',
        );
        await tester.pump();
        await tester.tap(find.byKey(const Key('download-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));
        await tester.pump(const Duration(milliseconds: 200));

        final statusSegments = tester.widget<GFilterSegments<HomeStatusFilter>>(
          find.byType(GFilterSegments<HomeStatusFilter>),
        );
        expect(statusSegments.selected, HomeStatusFilter.all);
        expect(find.text('Category: All'), findsOneWidget);

        final searchField = tester.widget<TextField>(
          find.byKey(const Key('home-search-field')),
        );
        expect(searchField.controller?.text, isEmpty);

        expect(manager.items, hasLength(9));
        expect(
          find.byKey(Key('download-item-${manager.items.last.id}')),
          findsOneWidget,
        );
      },
    );

    testWidgets(
      'hides filter controls when empty and shows them once an item is added',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        expect(find.byKey(const Key('category-filter-button')), findsNothing);
        expect(find.byKey(const Key('filter-all')), findsNothing);

        manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        expect(find.byKey(const Key('category-filter-button')), findsOneWidget);
        expect(find.byKey(const Key('filter-all')), findsOneWidget);
      },
    );

    testWidgets(
      'status segments hide zero counts and display non-zero counts',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        expect(
          find.descendant(
            of: find.byKey(const Key('filter-downloading')),
            matching: find.text('Downloading'),
          ),
          findsOneWidget,
        );
        expect(find.text('0'), findsNothing);
        expect(
          find.descendant(
            of: find.byKey(const Key('filter-all')),
            matching: find.text('1'),
          ),
          findsOneWidget,
        );
        expect(
          find.descendant(
            of: find.byKey(const Key('filter-downloading')),
            matching: find.text('1'),
          ),
          findsOneWidget,
        );
      },
    );

    testWidgets(
      'status segments do not throw or clip at 360dp width and 2.0 text scale',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        tester.platformDispatcher.textScaleFactorTestValue = 2.0;
        addTearDown(() {
          tester.platformDispatcher.clearTextScaleFactorTestValue();
          tester.view.reset();
        });

        await tester.pumpWidget(buildApp());

        manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        expect(tester.takeException(), isNull);
        expect(find.byKey(const Key('filter-all')), findsOneWidget);
        expect(find.byKey(const Key('filter-downloading')), findsOneWidget);
        expect(find.byKey(const Key('filter-finished')), findsOneWidget);
        expect(find.byKey(const Key('filter-failed')), findsOneWidget);
      },
    );

    testWidgets('category sheet displays per-category item counts', (
      WidgetTester tester,
    ) async {
      await tester.pumpWidget(buildApp());

      manager.start(Uri.parse('https://example.com/manual.pdf'));
      manager.start(Uri.parse('https://example.com/package.zip'));
      await tester.pump();

      await tester.tap(find.byKey(const Key('category-filter-button')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));

      expect(
        find.descendant(
          of: find.byKey(const Key('category-option-all')),
          matching: find.text('2'),
        ),
        findsOneWidget,
      );
      expect(
        find.descendant(
          of: find.byKey(const Key('category-option-documents')),
          matching: find.text('1'),
        ),
        findsOneWidget,
      );
      expect(
        find.descendant(
          of: find.byKey(const Key('category-option-programs')),
          matching: find.text('1'),
        ),
        findsOneWidget,
      );
    });

    testWidgets(
      'filtered empty states show contextual copy and Show all resets filters',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final pdfItem = manager.start(
          Uri.parse('https://example.com/manual.pdf'),
        );
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/manual.pdf');
          await tempFile.writeAsBytes(List<int>.filled(32, 7));
          calls.single.completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'manual.pdf',
              bytes: 32,
            ),
          );
        });
        await waitForStatus(pdfItem.id, DownloadStatus.completed, tester);

        await tester.tap(find.byKey(const Key('filter-failed')));
        await tester.pump();
        expect(find.text('No failed downloads'), findsOneWidget);
        expect(find.byKey(const Key('empty-show-all')), findsOneWidget);
        expect(find.byKey(const Key('empty-clear-filters')), findsNothing);

        await tester.tap(find.byKey(const Key('empty-show-all')));
        await tester.pump();
        expect(find.byKey(Key('download-item-${pdfItem.id}')), findsOneWidget);

        await tester.tap(find.byKey(const Key('filter-downloading')));
        await tester.pump();
        expect(find.text('Nothing downloading'), findsOneWidget);

        await tester.tap(find.byKey(const Key('empty-show-all')));
        await tester.pump();

        await tester.tap(find.byKey(const Key('category-filter-button')));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('category-option-music')));
        await tester.pumpAndSettle();
        expect(find.text('Nothing in this category'), findsOneWidget);

        await tester.tap(find.byKey(const Key('home-search-button')));
        await tester.pump();
        await tester.enterText(
          find.byKey(const Key('home-search-field')),
          'zzz',
        );
        await tester.pump();
        expect(find.text('No matches for your search'), findsOneWidget);

        await tester.tap(find.byKey(const Key('empty-show-all')));
        await tester.pump();
        expect(find.byKey(Key('download-item-${pdfItem.id}')), findsOneWidget);
      },
    );

    testWidgets(
      'status strip uses UI font with tabular figures instead of monospace',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        final stripText = tester.widget<Text>(
          find.byKey(const Key('home-status-strip')),
        );
        expect(
          stripText.style?.fontFeatures,
          contains(const FontFeature.tabularFigures()),
        );
        expect(stripText.style?.fontFamily, isNot(GannetTypography.monoFontFamily));
      },
    );

    testWidgets(
      'downloading row displays progress lines, pill, meta UI font, and 48dp trailing geometry',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/report.pdf'));
        await tester.pump();

        await calls.single.allocateName('report.pdf');
        calls.single.onProgress?.call(
          DownloadProgress(
            receivedBytes: 344,
            totalBytes: 512,
            bytesPerSecond: 530000,
          ),
        );
        await tester.pump();

        final rowFinder = find.byKey(Key('download-item-${item.id}'));
        expect(
          find.descendant(of: rowFinder, matching: find.text('Downloading')),
          findsOneWidget,
        );
        expect(find.text('67% · 344 B of 512 B'), findsOneWidget);
        expect(find.textContaining('517.6 KB/s'), findsOneWidget);
        expect(find.textContaining('1 s left'), findsOneWidget);

        final metaWidget = tester.widget<Text>(
          find.textContaining('example.com'),
        );
        expect(
          metaWidget.style?.fontFamily,
          isNot(GannetTypography.monoFontFamily),
        );

        final pauseRect = tester.getRect(
          find.byKey(Key('pause-${item.id}')),
        );
        final menuRect = tester.getRect(
          find.byKey(Key('row-menu-${item.id}')),
        );
        expect(pauseRect.height, 48);
        expect(pauseRect.width, 48);
        expect(menuRect.width, 48);
        expect(menuRect.top, greaterThanOrEqualTo(pauseRect.bottom));
      },
    );

    testWidgets(
      'all-state rows have equal heights and completed row shows finished time',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(1080, 1920);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(buildApp());

        final activeItem = manager.start(
          Uri.parse('https://example.com/active.pdf'),
        );
        final doneItem = manager.start(
          Uri.parse('https://example.com/done.pdf'),
        );
        final failedItem = manager.start(
          Uri.parse('https://example.com/failed.pdf'),
        );
        await tester.pump();

        calls[0].onProgress?.call(
          DownloadProgress(
            receivedBytes: 344,
            totalBytes: 512,
            bytesPerSecond: 530000,
          ),
        );
        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/done.pdf');
          await tempFile.writeAsBytes(List<int>.filled(64, 1));
          calls[1].completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'done.pdf',
              bytes: 64,
            ),
          );
          calls[2].completer.completeError(
            const DownloadException('HTTP 503 Service Unavailable'),
          );
        });

        await waitForStatus(doneItem.id, DownloadStatus.completed, tester);
        await waitForStatus(failedItem.id, DownloadStatus.failed, tester);

        final h1 = tester
            .getSize(find.byKey(Key('download-item-${activeItem.id}')))
            .height;
        final h2 = tester
            .getSize(find.byKey(Key('download-item-${doneItem.id}')))
            .height;
        final h3 = tester
            .getSize(find.byKey(Key('download-item-${failedItem.id}')))
            .height;

        expect(h2, closeTo(h1, 1.0));
        expect(h3, closeTo(h1, 1.0));

        expect(
          find.descendant(
            of: find.byKey(Key('download-item-${doneItem.id}')),
            matching: find.textContaining('Today'),
          ),
          findsOneWidget,
        );
      },
    );

    testWidgets(
      'segment labels stay 12sp without FittedBox across text scales 1.0, 1.3, and 2.0',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(() {
          tester.platformDispatcher.clearTextScaleFactorTestValue();
          tester.view.reset();
        });

        await tester.pumpWidget(buildApp());
        manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        const segments = <(Key, String)>[
          (Key('filter-all'), 'All'),
          (Key('filter-downloading'), 'Downloading'),
          (Key('filter-finished'), 'Finished'),
          (Key('filter-failed'), 'Failed'),
        ];

        for (final scale in <double>[1.0, 1.3, 2.0]) {
          tester.platformDispatcher.textScaleFactorTestValue = scale;
          await tester.pump();
          await tester.pump(const Duration(milliseconds: 200));

          expect(tester.takeException(), isNull);
          for (final (key, label) in segments) {
            final labelFinder = find.descendant(
              of: find.byKey(key),
              matching: find.text(label),
            );
            expect(labelFinder, findsOneWidget);
            final textWidget = tester.widget<Text>(labelFinder);
            expect(textWidget.style?.fontSize, GannetTypography.metaSize);
          }

          final downloadingSegment = find.byKey(const Key('filter-downloading'));
          final downloadingLabel = find.descendant(
            of: downloadingSegment,
            matching: find.text('Downloading'),
          );
          final downloadingText = tester.widget<Text>(downloadingLabel);
          expect(downloadingText.overflow, isNot(TextOverflow.ellipsis));
          expect(downloadingText.maxLines, isNull);
          expect(downloadingText.softWrap, isTrue);
          expect(
            tester.getRect(downloadingLabel).bottom,
            lessThanOrEqualTo(tester.getRect(downloadingSegment).bottom + 1),
          );
          expect(
            find.descendant(
              of: downloadingSegment,
              matching: find.byType(FittedBox),
            ),
            findsNothing,
          );

          final allRect = tester.getRect(find.byKey(const Key('filter-all')));
          final downloadingRect = tester.getRect(downloadingSegment);
          final finishedRect = tester.getRect(
            find.byKey(const Key('filter-finished')),
          );
          final failedRect = tester.getRect(
            find.byKey(const Key('filter-failed')),
          );

          if (scale <= 1.5) {
            // Labels wrap inside narrow 1/4-width segments on 360 dp (measured
            // 15 px top offset at scale 1.0), so verify same-row membership via
            // vertical overlap and aligned row centers rather than top equality.
            for (final rect in <Rect>[
              downloadingRect,
              finishedRect,
              failedRect,
            ]) {
              expect(rect.top, lessThan(allRect.bottom));
              expect(allRect.top, lessThan(rect.bottom));
              expect(
                (rect.center.dy - allRect.center.dy).abs(),
                lessThanOrEqualTo(20.0),
              );
            }
          } else {
            expect(
              (downloadingRect.center.dy - allRect.center.dy).abs(),
              lessThanOrEqualTo(20.0),
            );
            expect(finishedRect.top, greaterThanOrEqualTo(allRect.bottom - 1.0));
            expect(
              (failedRect.center.dy - finishedRect.center.dy).abs(),
              lessThanOrEqualTo(20.0),
            );
            // Ahem at 2.0x is 24 dp/glyph, "Downloading" needs 264 dp but the
            // segment is 162 dp, so it wraps to 2 lines (60 dp); this is the
            // known cosmetic residue.
            expect(tester.getRect(downloadingLabel).height, lessThan(65.0));
          }
        }

        await tester.tap(find.byKey(const Key('filter-downloading')));
        await tester.pump();
        expect(find.text('Downloading · 1'), findsOneWidget);
        expect(tester.takeException(), isNull);

        tester.view.physicalSize = const Size(800, 800);
        tester.view.devicePixelRatio = 1.0;
        await tester.pump();
        expect(
          tester
              .getRect(
                find.descendant(
                  of: find.byKey(const Key('filter-downloading')),
                  matching: find.text('Downloading'),
                ),
              )
              .height,
          lessThan(40.0),
        );
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'segment labels align baselines across visible and hidden counts at 1.0 and 1.3 text scales',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(800, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(() {
          tester.platformDispatcher.clearTextScaleFactorTestValue();
          tester.view.reset();
        });

        await tester.pumpWidget(buildApp());
        manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        for (final scale in <double>[1.0, 1.3]) {
          tester.platformDispatcher.textScaleFactorTestValue = scale;
          await tester.pump();
          await tester.pump(const Duration(milliseconds: 200));

          double labelTop(Key segmentKey) => tester
              .getRect(
                find
                    .descendant(
                      of: find.byKey(segmentKey),
                      matching: find.byType(Text),
                    )
                    .first,
              )
              .top;

          expect(
            (labelTop(const Key('filter-all')) -
                    labelTop(const Key('filter-downloading')))
                .abs(),
            lessThanOrEqualTo(1.0),
          );
          expect(
            (labelTop(const Key('filter-finished')) -
                    labelTop(const Key('filter-failed')))
                .abs(),
            lessThanOrEqualTo(1.0),
          );
          expect(
            (labelTop(const Key('filter-all')) -
                    labelTop(const Key('filter-failed')))
                .abs(),
            lessThanOrEqualTo(1.0),
          );
        }
      },
    );

    testWidgets(
      'completed and failed row bodies wrap without ellipsis at 360dp width',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(buildApp());

        final doneItem = manager.start(
          Uri.parse('https://example.com/archive.zip'),
        );
        final failedItem = manager.start(
          Uri.parse('https://example.com/broken.zip'),
        );
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/archive.zip');
          await tempFile.writeAsBytes(List<int>.filled(64, 1));
          calls[0].completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'archive.zip',
              bytes: 64,
            ),
          );
          calls[1].completer.completeError(
            const DownloadException('HTTP 503 Service Unavailable'),
          );
        });

        await waitForStatus(doneItem.id, DownloadStatus.completed, tester);
        await waitForStatus(failedItem.id, DownloadStatus.failed, tester);

        final doneMetaFinder = find.descendant(
          of: find.byKey(Key('download-item-${doneItem.id}')),
          matching: find.textContaining('Today'),
        );
        expect(doneMetaFinder, findsOneWidget);
        final doneMetaText = tester.widget<Text>(doneMetaFinder);
        expect(doneMetaText.data, matches(RegExp(r'Today \d{2}:\d{2}')));
        expect(doneMetaText.overflow, isNot(TextOverflow.ellipsis));

        final failedRowFinder = find.byKey(Key('download-item-${failedItem.id}'));
        final failedSummaryFinder = find.descendant(
          of: failedRowFinder,
          matching: find.text('The server had a problem (503).'),
        );
        expect(failedSummaryFinder, findsOneWidget);
        final failedSummaryText = tester.widget<Text>(failedSummaryFinder);
        expect(
          failedSummaryText.data,
          'The server had a problem (503).',
        );
        expect(failedSummaryText.overflow, isNot(TextOverflow.ellipsis));
      },
    );

    testWidgets(
      'home header line updates with status filter and add-url-button has 48dp height and 12dp radius',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        expect(
          tester.getSize(find.byKey(const Key('add-url-button'))).height,
          48,
        );
        final decoratedBox = tester.widget<DecoratedBox>(
          find
              .descendant(
                of: find.byKey(const Key('add-url-button')),
                matching: find.byType(DecoratedBox),
              )
              .first,
        );
        expect(
          (decoratedBox.decoration as BoxDecoration).borderRadius,
          const BorderRadius.all(Radius.circular(12)),
        );

        final pdfItem = manager.start(
          Uri.parse('https://example.com/manual.pdf'),
        );
        manager.start(Uri.parse('https://example.com/track.mp3'));
        final zipItem = manager.start(
          Uri.parse('https://example.com/package.zip'),
        );
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/manual.pdf');
          await tempFile.writeAsBytes(List<int>.filled(32, 7));
          calls[0].completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'manual.pdf',
              bytes: 32,
            ),
          );
          calls[2].completer.completeError(
            const DownloadException('HTTP 503 Service Unavailable'),
          );
        });

        await waitForStatus(pdfItem.id, DownloadStatus.completed, tester);
        await waitForStatus(zipItem.id, DownloadStatus.failed, tester);

        expect(find.text('All downloads · 3'), findsOneWidget);

        await tester.tap(find.byKey(const Key('filter-downloading')));
        await tester.pump();
        expect(find.text('Downloading · 1'), findsOneWidget);

        await tester.tap(find.byKey(const Key('filter-finished')));
        await tester.pump();
        expect(find.text('Finished · 1'), findsOneWidget);

        await tester.tap(find.byKey(const Key('filter-failed')));
        await tester.pump();
        expect(find.text('Failed · 1'), findsOneWidget);
      },
    );

    testWidgets(
      'completed details sheet fits 360x800, shows primary/tiles/helper, and copies saved path',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        String? copiedText;
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(SystemChannels.platform, (call) async {
          if (call.method == 'Clipboard.setData') {
            final args = call.arguments as Map<dynamic, dynamic>;
            copiedText = args['text'] as String?;
          }
          return null;
        });
        addTearDown(() {
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
              .setMockMethodCallHandler(SystemChannels.platform, null);
        });

        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/manual.pdf');
          await tempFile.writeAsBytes(List<int>.filled(64, 7));
          calls.single.completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'manual.pdf',
              bytes: 64,
            ),
          );
        });
        await waitForStatus(item.id, DownloadStatus.completed, tester);

        await tester.tap(find.byKey(Key('download-item-${item.id}')));
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.byKey(const Key('details-open')), findsOneWidget);
        expect(find.byKey(const Key('details-share')), findsOneWidget);
        expect(find.byKey(const Key('details-copy-link')), findsOneWidget);
        expect(find.byKey(const Key('details-show-qr')), findsOneWidget);
        expect(find.byKey(const Key('details-remove')), findsOneWidget);
        expect(find.text('Keeps the file on your device.'), findsOneWidget);
        expect(find.byKey(const Key('details-saved-to')), findsOneWidget);

        await tester.tap(find.byKey(const Key('details-saved-to')));
        await tester.pump();
        expect(copiedText, 'Download/Gannet/manual.pdf');
      },
    );

    testWidgets(
      'failed details sheet hides 0 B size, Open/Share/helper, and expands error details',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/broken.zip'));
        await tester.pump();
        calls.single.completer.completeError(
          const DownloadException('HTTP 503 Service Unavailable'),
        );
        await waitForStatus(item.id, DownloadStatus.failed, tester);

        await tester.tap(find.byKey(Key('download-item-${item.id}')));
        await tester.pumpAndSettle();

        expect(find.byKey(const Key('details-retry')), findsOneWidget);
        expect(find.byKey(const Key('details-open')), findsNothing);
        expect(find.byKey(const Key('details-share')), findsNothing);
        expect(find.text('Keeps the file on your device.'), findsNothing);
        expect(find.text('0 B'), findsNothing);

        await tester.tap(find.byKey(const Key('details-error-toggle')));
        await tester.pump();
        final rawText = tester.widget<SelectableText>(
          find.byKey(const Key('details-error-raw')),
        );
        expect(rawText.data, contains('HTTP 503'));
      },
    );

    testWidgets(
      'downloading details sheet shows Pause primary and Copy/Show QR tiles without Share',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/video.mkv'));
        await tester.pump();

        await tester.tap(find.byKey(Key('download-item-${item.id}')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(find.byKey(const Key('details-pause')), findsOneWidget);
        expect(find.byKey(const Key('details-copy-link')), findsOneWidget);
        expect(find.byKey(const Key('details-show-qr')), findsOneWidget);
        expect(find.byKey(const Key('details-share')), findsNothing);
        expect(find.text('Keeps the file on your device.'), findsNothing);
      },
    );

    testWidgets(
      'completed row at 360dp centers tile vertically and has 12dp vertical root padding',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();
        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/manual.pdf');
          await tempFile.writeAsBytes(List<int>.filled(64, 7));
          calls.single.completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'manual.pdf',
              bytes: 64,
            ),
          );
        });
        await waitForStatus(item.id, DownloadStatus.completed, tester);

        final rowFinder = find.byKey(Key('download-item-${item.id}'));
        final rowRect = tester.getRect(rowFinder);
        final tileRect = tester.getRect(
          find.descendant(
            of: rowFinder,
            matching: find.byType(GFileTypeTile),
          ),
        );
        final titleRect = tester.getRect(
          find.descendant(
            of: rowFinder,
            matching: find.text('manual.pdf'),
          ),
        );

        final rootPaddingRect = tester.getRect(
          find.descendant(
            of: rowFinder,
            matching: find.byWidgetPredicate(
              (Widget widget) =>
                  widget is Padding &&
                  widget.padding == const EdgeInsets.all(GannetSpacing.md),
            ),
          ),
        );

        expect(
          (tileRect.center.dy - rowRect.center.dy).abs(),
          lessThanOrEqualTo(1.0),
        );
        expect(titleRect.top - rootPaddingRect.top, 12.0);
        expect(
          titleRect.top - rowRect.top,
          GannetSpacing.md + GannetSpacing.hairlineWidth,
        );
      },
    );

    testWidgets(
      'failed details sheet at 360x800 keeps gap below error toggle <= 20dp',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/broken.zip'));
        await tester.pump();
        calls.single.completer.completeError(
          const DownloadException('HTTP 503 Service Unavailable'),
        );
        await waitForStatus(item.id, DownloadStatus.failed, tester);

        await tester.tap(find.byKey(Key('download-item-${item.id}')));
        await tester.pumpAndSettle();

        final toggleRect = tester.getRect(
          find.byKey(const Key('details-error-toggle')),
        );
        final startedRect = tester.getRect(find.text('Started'));
        expect(startedRect.top - toggleRect.bottom, lessThanOrEqualTo(20.0));
      },
    );

    testWidgets(
      'header category control switches to icon-only IconButton above 1.5 text scale without overlap',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(() {
          tester.platformDispatcher.clearTextScaleFactorTestValue();
          tester.view.reset();
        });

        await tester.pumpWidget(buildApp());
        manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        final categoryBtnFinder = find.byKey(const Key('category-filter-button'));
        expect(
          tester.widget<Widget>(categoryBtnFinder),
          isA<GSecondaryButton>(),
        );
        final secondaryBtn = tester.widget<GSecondaryButton>(categoryBtnFinder);
        expect(secondaryBtn.label, contains('Category:'));

        tester.platformDispatcher.textScaleFactorTestValue = 2.0;
        await tester.pump();

        expect(tester.takeException(), isNull);
        expect(
          tester.widget<Widget>(categoryBtnFinder),
          isA<IconButton>(),
        );
        final expectedTitle = 'All downloads · ${manager.items.length}';
        final titleFinder = find.text(expectedTitle);
        expect(titleFinder, findsOneWidget);
        final titleWidget = tester.widget<Text>(titleFinder);
        expect(titleWidget.data, expectedTitle);
        expect(titleWidget.overflow, isNot(TextOverflow.ellipsis));
        expect(titleWidget.maxLines, isNull);
        expect(titleWidget.softWrap, isTrue);
        final titleRect = tester.getRect(titleFinder);
        final buttonRect = tester.getRect(categoryBtnFinder);
        expect(titleRect.right, lessThanOrEqualTo(buttonRect.left));
      },
    );

    testWidgets(
      'header title wraps without ellipsis at 2.0 text scale with seeded items',
      (WidgetTester tester) async {
        tester.view.physicalSize = const Size(360, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(() {
          tester.platformDispatcher.clearTextScaleFactorTestValue();
          tester.view.reset();
        });

        await tester.pumpWidget(buildApp());
        manager.start(Uri.parse('https://example.com/manual.pdf'));
        manager.start(Uri.parse('https://example.com/track.mp3'));
        manager.start(Uri.parse('https://example.com/package.zip'));
        await tester.pump();

        tester.platformDispatcher.textScaleFactorTestValue = 2.0;
        await tester.pump();

        expect(tester.takeException(), isNull);
        final expectedTitle = 'All downloads · ${manager.items.length}';
        final titleFinder = find.text(expectedTitle);
        expect(titleFinder, findsOneWidget);
        final titleWidget = tester.widget<Text>(titleFinder);
        expect(titleWidget.data, expectedTitle);
        expect(titleWidget.overflow, isNot(TextOverflow.ellipsis));
        expect(titleWidget.maxLines, isNull);
        expect(titleWidget.softWrap, isTrue);

        final categoryBtnFinder = find.byKey(
          const Key('category-filter-button'),
        );
        final titleRect = tester.getRect(titleFinder);
        final buttonRect = tester.getRect(categoryBtnFinder);
        expect(titleRect.right, lessThanOrEqualTo(buttonRect.left));
      },
    );

    testWidgets(
      'missing saved file row shows File removed, swaps open for retry, and restores open on successful retry',
      (WidgetTester tester) async {
        store.fileExistsHandler = (_) => false;

        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/manual.pdf');
          await tempFile.writeAsBytes(List<int>.filled(32, 7));
          calls.single.completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'manual.pdf',
              bytes: 32,
            ),
          );
        });
        await waitForStatus(item.id, DownloadStatus.completed, tester);
        await tester.pump();

        expect(find.text('File removed'), findsOneWidget);
        expect(find.text('The saved file is missing.'), findsOneWidget);
        expect(find.byKey(Key('open-${item.id}')), findsNothing);
        expect(find.byKey(Key('retry-${item.id}')), findsOneWidget);

        final callsBeforeRetry = calls.length;
        await tester.tap(find.byKey(Key('retry-${item.id}')));
        await tester.pump();

        expect(calls.length, callsBeforeRetry + 1);
        expect(calls.last.uri.toString(), 'https://example.com/manual.pdf');

        store.fileExistsHandler = (_) => true;
        await tester.runAsync(() async {
          final retryFile = File('${tempDir.path}/manual_retry.pdf');
          await retryFile.writeAsBytes(List<int>.filled(48, 9));
          calls.last.completer.complete(
            DownloadResult(
              file: retryFile,
              fileName: 'manual.pdf',
              bytes: 48,
            ),
          );
        });
        await waitForStatus(item.id, DownloadStatus.completed, tester);
        await tester.pump();

        expect(find.text('File removed'), findsNothing);
        expect(find.byKey(Key('open-${item.id}')), findsOneWidget);
        expect(find.byKey(Key('retry-${item.id}')), findsNothing);
      },
    );

    testWidgets(
      'missing saved file details sheet shows Retry primary and hides Open, Share, Saved to, and helper',
      (WidgetTester tester) async {
        store.fileExistsHandler = (_) => false;

        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/manual.pdf'));
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/manual.pdf');
          await tempFile.writeAsBytes(List<int>.filled(32, 7));
          calls.single.completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'manual.pdf',
              bytes: 32,
            ),
          );
        });
        await waitForStatus(item.id, DownloadStatus.completed, tester);
        await tester.pump();

        await tester.tap(
          find
              .descendant(
                of: find.byKey(Key('download-item-${item.id}')),
                matching: find.byType(InkWell),
              )
              .first,
        );
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(find.byKey(const Key('details-retry')), findsOneWidget);
        expect(find.byKey(const Key('details-open')), findsNothing);
        expect(find.byKey(const Key('details-share')), findsNothing);
        expect(find.text('Keeps the file on your device.'), findsNothing);
        expect(find.byKey(const Key('details-saved-to')), findsNothing);
        expect(find.text('File removed'), findsWidgets);
      },
    );

    testWidgets(
      'overflow Clear finished shows undo snackbar and Undo restores original order',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final doneItem = manager.start(
          Uri.parse('https://example.com/one.pdf'),
        );
        final activeItem = manager.start(
          Uri.parse('https://example.com/two.zip'),
        );
        final failedItem = manager.start(
          Uri.parse('https://example.com/three.bin'),
        );
        final originalIds = <String>[doneItem.id, activeItem.id, failedItem.id];
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/one.pdf');
          await tempFile.writeAsBytes(List<int>.filled(16, 1));
          calls[0].completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'one.pdf',
              bytes: 16,
            ),
          );
          calls[2].completer.completeError(const DownloadException('HTTP 500'));
        });
        await waitForStatus(doneItem.id, DownloadStatus.completed, tester);
        await waitForStatus(failedItem.id, DownloadStatus.failed, tester);

        await tester.tap(find.byKey(const Key('home-overflow-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 300));

        await tester.tap(find.byKey(const Key('home-clear-finished')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 300));

        expect(find.text('2 downloads removed'), findsOneWidget);
        expect(find.widgetWithText(SnackBarAction, 'Undo'), findsOneWidget);
        expect(manager.items, hasLength(1));
        expect(manager.items.single.id, activeItem.id);

        await tester.tap(find.widgetWithText(SnackBarAction, 'Undo'));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 300));

        expect(manager.items.map((e) => e.id).toList(), originalIds);
      },
    );

    testWidgets(
      'single row remove shows undo snackbar and Undo restores the item',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/one.pdf'));
        await tester.pump();

        await tester.runAsync(() async {
          final tempFile = File('${tempDir.path}/one.pdf');
          await tempFile.writeAsBytes(List<int>.filled(16, 1));
          calls.single.completer.complete(
            DownloadResult(
              file: tempFile,
              fileName: 'one.pdf',
              bytes: 16,
            ),
          );
        });
        await waitForStatus(item.id, DownloadStatus.completed, tester);

        await tester.tap(find.byKey(Key('row-menu-${item.id}')));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(Key('row-remove-${item.id}')));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('remove-confirm')));
        await tester.pumpAndSettle();

        expect(find.text('Download removed'), findsOneWidget);
        expect(find.widgetWithText(SnackBarAction, 'Undo'), findsOneWidget);
        expect(manager.items, isEmpty);

        await tester.tap(find.widgetWithText(SnackBarAction, 'Undo'));
        await tester.pumpAndSettle();

        expect(manager.items, hasLength(1));
        expect(manager.items.single.id, item.id);
      },
    );

    testWidgets(
      'paused row shows Paused status, Resume button, overflow Cancel, and Resume/Cancel in details sheet',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/movie.mkv'));
        await tester.pump();

        // Pause via row button.
        expect(find.byKey(Key('pause-${item.id}')), findsOneWidget);
        await tester.tap(find.byKey(Key('pause-${item.id}')));
        await tester.pump();
        expect(calls.single.cancelToken?.isPaused, isTrue);

        final partialFile = File('${tempDir.path}/movie.mkv');
        await tester.runAsync(() => partialFile.writeAsBytes(List<int>.filled(256, 1)));
        calls.single.completer.completeError(
          DownloadPausedException(
            partialPath: partialFile.path,
            receivedBytes: 256,
            totalBytes: 512,
          ),
        );
        await waitForStatus(item.id, DownloadStatus.paused, tester);
        await tester.pump();

        final rowFinder = find.byKey(Key('download-item-${item.id}'));
        expect(
          find.descendant(of: rowFinder, matching: find.text('Paused')),
          findsOneWidget,
        );
        expect(find.text('50% · 256 B of 512 B'), findsOneWidget);
        expect(find.byKey(Key('resume-${item.id}')), findsOneWidget);

        // Open details sheet while paused -> shows Resume and Cancel download.
        await tester.tap(
          find
              .descendant(of: rowFinder, matching: find.byType(InkWell))
              .first,
        );
        await tester.pumpAndSettle();

        expect(find.byKey(const Key('details-resume')), findsOneWidget);
        expect(find.byKey(const Key('details-cancel')), findsOneWidget);

        // Tap Resume inside details sheet -> transitions back to downloading.
        await tester.tap(find.byKey(const Key('details-resume')));
        await tester.pump();
        expect(calls, hasLength(2));
        expect(calls[1].resume?.partialPath, partialFile.path);
        expect(find.byKey(const Key('details-pause')), findsOneWidget);

        // Close sheet, pause again, and cancel from details sheet.
        Navigator.of(
          tester.element(find.byKey(const Key('details-pause'))),
        ).pop();
        await tester.pumpAndSettle();

        calls[1].completer.completeError(
          DownloadPausedException(
            partialPath: partialFile.path,
            receivedBytes: 256,
            totalBytes: 512,
          ),
        );
        await waitForStatus(item.id, DownloadStatus.paused, tester);
        await tester.pump();

        await tester.tap(
          find
              .descendant(of: rowFinder, matching: find.byType(InkWell))
              .first,
        );
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('details-cancel')));
        await tester.pumpAndSettle();

        expect(
          manager.items.single.status,
          DownloadStatus.cancelled,
        );
      },
    );

    testWidgets(
      'paused row overflow menu cancels paused download',
      (WidgetTester tester) async {
        await tester.pumpWidget(buildApp());

        final item = manager.start(Uri.parse('https://example.com/clip.mp4'));
        await tester.pump();

        final partialFile = File('${tempDir.path}/clip.mp4');
        await tester.runAsync(() => partialFile.writeAsBytes(List<int>.filled(64, 2)));
        calls.single.completer.completeError(
          DownloadPausedException(
            partialPath: partialFile.path,
            receivedBytes: 64,
            totalBytes: 128,
          ),
        );
        await waitForStatus(item.id, DownloadStatus.paused, tester);
        await tester.pump();

        await tester.tap(find.byKey(Key('row-menu-${item.id}')));
        await tester.pumpAndSettle();
        expect(find.byKey(Key('row-cancel-${item.id}')), findsOneWidget);

        await tester.tap(find.byKey(Key('row-cancel-${item.id}')));
        await tester.pumpAndSettle();

        expect(manager.items.single.status, DownloadStatus.cancelled);
        expect(await tester.runAsync(() => partialFile.exists()), isFalse);
      },
    );

    testWidgets(
      'queued row displays Queued pill, cancel icon button, and details sheet cancel button',
      (WidgetTester tester) async {
        manager.setMaxConcurrent(1);
        await tester.pumpWidget(buildApp());

        manager.start(Uri.parse('https://example.com/first.zip'));
        final queued = manager.start(Uri.parse('https://example.com/second.zip'));
        await tester.pump();

        expect(queued.status, DownloadStatus.queued);
        final rowFinder = find.byKey(Key('download-item-${queued.id}'));
        expect(
          find.descendant(of: rowFinder, matching: find.text('Queued')),
          findsOneWidget,
        );
        expect(find.byKey(Key('cancel-${queued.id}')), findsOneWidget);
        expect(find.byKey(Key('pause-${queued.id}')), findsNothing);
        expect(find.byKey(Key('resume-${queued.id}')), findsNothing);

        // Details sheet for queued shows Queued pill and Cancel download button.
        await tester.tap(
          find
              .descendant(of: rowFinder, matching: find.byType(InkWell))
              .first,
        );
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(find.byKey(const Key('details-cancel')), findsOneWidget);
        expect(find.byKey(const Key('details-pause')), findsNothing);
        expect(find.byKey(const Key('details-resume')), findsNothing);

        await tester.tap(find.byKey(const Key('details-cancel')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(
          manager.items.firstWhere((e) => e.id == queued.id).status,
          DownloadStatus.cancelled,
        );
      },
    );
  });
}
