import 'dart:async';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:qr_flutter/qr_flutter.dart';
import 'package:readm/src/app.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/ui/theme/gannet_components.dart';

class _FakeDownloadStore implements DownloadStore {
  _FakeDownloadStore(this.tempDir);

  final Directory tempDir;
  bool Function(String uri)? fileExistsHandler;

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
  late Directory tempDir;
  late List<_RunnerCall> calls;
  late DownloadManager manager;
  late List<String> singleFixtureLines;
  late List<String> multiFixtureLines;
  late List<String> encryptedFixtureLines;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_widget_test_');
    singleFixtureLines =
        File('test/fixtures/gannet_single.txt').readAsLinesSync();
    multiFixtureLines =
        File('test/fixtures/gannet_multi.txt').readAsLinesSync();
    encryptedFixtureLines =
        File('test/fixtures/gannet_encrypted.txt').readAsLinesSync();
    calls = <_RunnerCall>[];
    manager = DownloadManager(
      store: _FakeDownloadStore(tempDir),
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

  Widget fakeScannerBuilder(BuildContext context, ValueChanged<String> onCode) {
    return Center(
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            ElevatedButton(
              key: const Key('fake-scan-valid'),
              onPressed: () => onCode('https://example.com/qr-file.bin'),
              child: const Text('Scan valid QR'),
            ),
            const SizedBox(height: 4),
            ElevatedButton(
              key: const Key('fake-scan-invalid'),
              onPressed: () => onCode('not a link'),
              child: const Text('Scan invalid QR'),
            ),
            const SizedBox(height: 4),
            ElevatedButton(
              key: const Key('fake-scan-gannet-single'),
              onPressed: () => onCode(singleFixtureLines.first),
              child: const Text('Scan Gannet single'),
            ),
            const SizedBox(height: 4),
            ElevatedButton(
              key: const Key('fake-scan-gannet-multi-1'),
              onPressed: () => onCode(multiFixtureLines[0]),
              child: const Text('Scan Gannet multi 1'),
            ),
            const SizedBox(height: 4),
            ElevatedButton(
              key: const Key('fake-scan-gannet-multi-2'),
              onPressed: () => onCode(multiFixtureLines[1]),
              child: const Text('Scan Gannet multi 2'),
            ),
            const SizedBox(height: 4),
            ElevatedButton(
              key: const Key('fake-scan-gannet-encrypted'),
              onPressed: () => onCode(encryptedFixtureLines.first),
              child: const Text('Scan Gannet encrypted'),
            ),
          ],
        ),
      ),
    );
  }

  Widget buildTestApp() {
    return GannetApp(
      manager: manager,
      scannerBuilder: fakeScannerBuilder,
    );
  }

  testWidgets('invalid URL shows inline validation error and adds no item', (
    WidgetTester tester,
  ) async {
    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('add-url-button')));
    await tester.pumpAndSettle();

    await tester.enterText(find.byKey(const Key('url-field')), 'ftp://bad.host/a');
    await tester.pump();

    expect(find.text('Enter a valid http(s) link'), findsOneWidget);
    expect(
      tester
          .widget<GPrimaryButton>(find.byKey(const Key('download-button')))
          .onPressed,
      isNull,
    );
    expect(find.text('No downloads yet'), findsOneWidget);
    expect(calls, isEmpty);
  });

  testWidgets(
    'valid URL starts a download, shows progress, and completes with saved path',
    (WidgetTester tester) async {
      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('add-url-button')));
      await tester.pumpAndSettle();

      await tester.enterText(
        find.byKey(const Key('url-field')),
        'https://example.com/archive.zip',
      );
      await tester.pump();
      await tester.tap(find.byKey(const Key('download-button')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));

      expect(calls, hasLength(1));
      expect(find.byKey(const Key('download-item-download-1')), findsOneWidget);
      expect(find.text('archive.zip'), findsOneWidget);
      expect(find.byKey(const Key('url-field')), findsNothing);

      calls.single.onProgress?.call(
        DownloadProgress(
          receivedBytes: 512,
          totalBytes: 1024,
          bytesPerSecond: 2048,
        ),
      );
      await tester.pump();

      expect(find.textContaining('50%'), findsOneWidget);
      expect(find.textContaining('512 B of 1.0 KB'), findsOneWidget);
      expect(find.textContaining('2.0 KB/s'), findsOneWidget);

      await tester.runAsync(() async {
        final tempFile = File('${tempDir.path}/archive.zip');
        await tempFile.writeAsBytes(List<int>.filled(16, 1));
        calls.single.completer.complete(
          DownloadResult(
            file: tempFile,
            fileName: 'archive.zip',
            bytes: 1024,
          ),
        );
      });

      for (var i = 0;
          i < 50 && manager.items.single.status != DownloadStatus.completed;
          i++) {
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(milliseconds: 10)),
        );
        await tester.pump();
      }
      await tester.pump();

      expect(find.text('Completed'), findsOneWidget);

      await tester.tap(find.byKey(const Key('download-item-download-1')));
      await tester.pumpAndSettle();
      expect(find.text('Download/Gannet/archive.zip'), findsOneWidget);

      Navigator.of(
        tester.element(find.byKey(const Key('details-open'))),
      ).pop();
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('home-overflow-button')));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('home-clear-finished')), findsOneWidget);
    },
  );

  testWidgets('pause button pauses and overflow cancel cancels an active download', (
    WidgetTester tester,
  ) async {
    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('add-url-button')));
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byKey(const Key('url-field')),
      'https://example.com/video.mp4',
    );
    await tester.pump();
    await tester.tap(find.byKey(const Key('download-button')));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 400));

    expect(find.byKey(const Key('pause-download-1')), findsOneWidget);

    await tester.tap(find.byKey(const Key('row-menu-download-1')));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 300));
    await tester.tap(find.byKey(const Key('row-cancel-download-1')));
    await tester.pump();

    expect(calls.single.cancelToken?.isCancelled, isTrue);
    expect(calls.single.cancelToken?.isPaused, isFalse);

    calls.single.completer.completeError(const DownloadCancelledException());
    await tester.pump();
    await tester.pump();

    expect(find.text('Cancelled'), findsOneWidget);
  });

  testWidgets(
    'QR Create tab renders QrImageView for valid URL and error for invalid text',
    (WidgetTester tester) async {
      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('qr-tab-create')));
      await tester.pumpAndSettle();

      expect(find.text('Enter a link to create a QR code.'), findsOneWidget);

      await tester.enterText(
        find.byKey(const Key('qr-url-field')),
        'not-a-valid-url',
      );
      await tester.pump();

      expect(find.text('Enter a valid http(s) link'), findsOneWidget);
      expect(find.byKey(const Key('qr-image')), findsNothing);

      await tester.enterText(
        find.byKey(const Key('qr-url-field')),
        'https://example.com/release.apk',
      );
      await tester.pump();

      expect(find.byKey(const Key('qr-image')), findsOneWidget);
      expect(find.byType(QrImageView), findsOneWidget);
      expect(find.byKey(const Key('copy-qr-link')), findsOneWidget);
    },
  );

  testWidgets('scanned valid QR returns to Home and starts a download', (
    WidgetTester tester,
  ) async {
    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('qr-tools-button')));
    await tester.pumpAndSettle();

    await tester.tap(find.byKey(const Key('fake-scan-valid')));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 400));

    expect(find.byKey(const Key('url-field')), findsNothing);
    expect(find.text('QR link added'), findsOneWidget);
    expect(calls, hasLength(1));
    expect(calls.single.uri.toString(), 'https://example.com/qr-file.bin');
    expect(find.byKey(const Key('download-item-download-1')), findsOneWidget);
    expect(find.text('qr-file.bin'), findsOneWidget);
  });

  testWidgets(
    'scanned invalid QR shows message and stays on scanner without starting download',
    (WidgetTester tester) async {
      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      expect(find.byKey(const Key('upload-qr-image')), findsOneWidget);

      await tester.tap(find.byKey(const Key('fake-scan-invalid')));
      await tester.pump();

      expect(
        find.text('QR code does not contain an http(s) link'),
        findsOneWidget,
      );
      expect(find.byKey(const Key('fake-scan-invalid')), findsOneWidget);
      expect(calls, isEmpty);
      expect(manager.items, isEmpty);
    },
  );

  testWidgets(
    'scanned Gannet single envelope returns Home and starts one download',
    (WidgetTester tester) async {
      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('fake-scan-gannet-single')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));

      expect(find.byKey(const Key('url-field')), findsNothing);
      expect(find.text('Gannet QR: 1 download added'), findsOneWidget);
      expect(calls, hasLength(1));
      expect(
        calls.single.uri.toString(),
        'http://127.0.0.1:8765/readm-smoke-2026-12-01.bin',
      );
      expect(find.byKey(const Key('download-item-download-1')), findsOneWidget);
    },
  );

  testWidgets(
    'scanned Gannet multi-part envelope collects parts and starts all downloads',
    (WidgetTester tester) async {
      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('fake-scan-gannet-multi-1')));
      await tester.pump();

      expect(find.byKey(const Key('gannet-scan-status')), findsOneWidget);
      expect(find.textContaining('1/2 parts received'), findsOneWidget);
      expect(find.textContaining('missing part 2'), findsOneWidget);
      expect(find.byKey(const Key('gannet-scan-progress')), findsOneWidget);
      expect(calls, isEmpty);

      await tester.tap(find.byKey(const Key('fake-scan-gannet-multi-2')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));

      expect(find.byKey(const Key('url-field')), findsNothing);
      expect(find.text('Gannet QR: 6 downloads added'), findsOneWidget);
      expect(calls, hasLength(6));
      expect(manager.items, hasLength(6));
    },
  );

  testWidgets(
    'scanned Gannet encrypted envelope prompts for passphrase and starts download',
    (WidgetTester tester) async {
      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('fake-scan-gannet-encrypted')));
      await tester.pumpAndSettle();

      expect(find.text('Passphrase required'), findsOneWidget);
      await tester.enterText(
        find.byKey(const Key('passphrase-field')),
        'gannet-test-pass',
      );
      await tester.tap(find.byKey(const Key('passphrase-submit')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));

      expect(find.byKey(const Key('url-field')), findsNothing);
      expect(calls, hasLength(1));
      expect(find.byKey(const Key('download-item-download-1')), findsOneWidget);
    },
  );

  testWidgets(
    'wrong passphrase shows retry message and enter-passphrase button before succeeding',
    (WidgetTester tester) async {
      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('fake-scan-gannet-encrypted')));
      await tester.pumpAndSettle();

      await tester.enterText(
        find.byKey(const Key('passphrase-field')),
        'wrong',
      );
      await tester.tap(find.byKey(const Key('passphrase-submit')));
      await tester.pumpAndSettle();

      expect(find.text('Wrong passphrase. Try again.'), findsOneWidget);
      expect(find.byKey(const Key('enter-passphrase')), findsOneWidget);
      expect(calls, isEmpty);

      await tester.tap(find.byKey(const Key('enter-passphrase')));
      await tester.pumpAndSettle();

      await tester.enterText(
        find.byKey(const Key('passphrase-field')),
        'gannet-test-pass',
      );
      await tester.tap(find.byKey(const Key('passphrase-submit')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));

      expect(find.byKey(const Key('url-field')), findsNothing);
      expect(calls, hasLength(1));
      expect(find.byKey(const Key('download-item-download-1')), findsOneWidget);
    },
  );

  testWidgets('Home normalizes percent-encoded link input before starting', (
    WidgetTester tester,
  ) async {
    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('add-url-button')));
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byKey(const Key('url-field')),
      'https%3A%2F%2Fexample.com%2Fencoded.zip',
    );
    await tester.pump();
    await tester.tap(find.byKey(const Key('download-button')));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 400));

    expect(calls, hasLength(1));
    expect(calls.single.uri.toString(), 'https://example.com/encoded.zip');
  });

  testWidgets('QR Create normalizes percent-encoded link input and updates field', (
    WidgetTester tester,
  ) async {
    String? copiedText;
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(SystemChannels.platform, (call) async {
      if (call.method == 'Clipboard.setData') {
        final args = call.arguments as Map<dynamic, dynamic>?;
        copiedText = args?['text'] as String?;
      }
      return null;
    });
    addTearDown(() {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(SystemChannels.platform, null);
    });

    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('qr-tools-button')));
    await tester.pumpAndSettle();

    await tester.tap(find.byKey(const Key('qr-tab-create')));
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byKey(const Key('qr-url-field')),
      'https%3A%2F%2Fexample.com%2Fqr-encoded.apk',
    );
    await tester.pump();

    expect(find.byKey(const Key('qr-image')), findsOneWidget);

    await tester.tap(find.byKey(const Key('copy-qr-link')));
    await tester.pump();
    expect(copiedText, 'https://example.com/qr-encoded.apk');
  });
}
