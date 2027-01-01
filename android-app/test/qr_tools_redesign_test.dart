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
import 'package:readm/src/ui/qr_tools_screen.dart';
import 'package:readm/src/ui/theme/gannet_theme.dart';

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
  });

  final Uri uri;
  final FileNameAllocator allocateName;
  final void Function(DownloadProgress)? onProgress;
  final CancelToken? cancelToken;
  final Completer<DownloadResult> completer = Completer<DownloadResult>();
}

void main() {
  late Directory tempDir;
  late List<_RunnerCall> calls;
  late DownloadManager manager;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_qr_redesign_test_');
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
    return const SizedBox.expand();
  }

  Widget buildTestApp() {
    return GannetApp(
      manager: manager,
      scannerBuilder: fakeScannerBuilder,
    );
  }

  testWidgets('QR screen switches segments and hides torch for fake scanner', (
    WidgetTester tester,
  ) async {
    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('qr-tools-button')));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('qr-tab-scan')), findsOneWidget);
    expect(find.byKey(const Key('qr-tab-create')), findsOneWidget);
    expect(find.byKey(const Key('upload-qr-image')), findsOneWidget);
    expect(find.byKey(const Key('qr-torch-button')), findsNothing);

    await tester.tap(find.byKey(const Key('qr-tab-create')));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('qr-url-field')), findsOneWidget);

    await tester.tap(find.byKey(const Key('qr-tab-scan')));
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('upload-qr-image')), findsOneWidget);
  });

  testWidgets('QR Create Share link invokes shareText on storage channel', (
    WidgetTester tester,
  ) async {
    const channel = MethodChannel('com.gannet.downloader/storage');
    final recorded = <(String, dynamic)>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      recorded.add((call.method, call.arguments));
      return null;
    });
    addTearDown(() {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(channel, null);
    });

    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('qr-tools-button')));
    await tester.pumpAndSettle();

    await tester.tap(find.byKey(const Key('qr-tab-create')));
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byKey(const Key('qr-url-field')),
      'https://example.com/share.zip',
    );
    await tester.pump();

    await tester.tap(find.byKey(const Key('share-qr-link')));
    await tester.pump();

    expect(recorded, hasLength(1));
    expect(recorded.single.$1, 'shareText');
    final args = recorded.single.$2 as Map<dynamic, dynamic>;
    expect(args['text'], 'https://example.com/share.zip');
  });

  testWidgets(
    'QR Create normalizes incrementally typed percent-encoded URL on share',
    (WidgetTester tester) async {
      const channel = MethodChannel('com.gannet.downloader/storage');
      final recorded = <(String, dynamic)>[];
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(channel, (MethodCall call) async {
        recorded.add((call.method, call.arguments));
        return null;
      });
      addTearDown(() {
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(channel, null);
      });

      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('qr-tab-create')));
      await tester.pumpAndSettle();

      final urlField = find.byKey(const Key('qr-url-field'));
      await tester.enterText(urlField, 'https%3A%2F%2Fexample.com');
      await tester.pump();

      final controller = tester.widget<TextField>(urlField).controller!;
      await tester.enterText(urlField, '${controller.text}%2Fshare.zip');
      await tester.pump();

      await tester.tap(find.byKey(const Key('share-qr-link')));
      await tester.pump();

      expect(recorded, hasLength(1));
      expect(recorded.single.$1, 'shareText');
      final args = recorded.single.$2 as Map<dynamic, dynamic>;
      expect(args['text'], 'https://example.com/share.zip');
    },
  );

  testWidgets('QrCameraPermissionState renders copy and triggers open settings', (
    WidgetTester tester,
  ) async {
    var tapped = false;
    await tester.pumpWidget(
      MaterialApp(
        theme: GannetTheme.dark(),
        home: Scaffold(
          body: QrCameraPermissionState(
            onOpenSettings: () => tapped = true,
          ),
        ),
      ),
    );

    expect(find.text('Camera access is off'), findsOneWidget);
    await tester.tap(find.byKey(const Key('qr-open-settings')));
    await tester.pump();

    expect(tapped, isTrue);
  });

  testWidgets('QR Scan bottom panel clears bottom gesture-bar padding', (
    WidgetTester tester,
  ) async {
    const surfaceHeight = 1920.0;
    tester.view.physicalSize = const Size(1080, surfaceHeight);
    tester.view.devicePixelRatio = 1.0;
    tester.view.padding = const FakeViewPadding(bottom: 32);
    addTearDown(tester.view.reset);

    await tester.pumpWidget(buildTestApp());

    await tester.tap(find.byKey(const Key('qr-tools-button')));
    await tester.pumpAndSettle();

    expect(
      tester.getRect(find.text('Point the camera at a QR code.')).bottom,
      lessThanOrEqualTo(surfaceHeight - 32 + 1),
    );
  });

  testWidgets(
    'QR Create shrinks QR tile under keyboard inset, keeps copy button reachable, and unfocuses on Done',
    (WidgetTester tester) async {
      tester.view.physicalSize = const Size(360, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      await tester.pumpWidget(buildTestApp());

      await tester.tap(find.byKey(const Key('qr-tools-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('qr-tab-create')));
      await tester.pumpAndSettle();

      final urlFieldFinder = find.byKey(const Key('qr-url-field'));
      final textField = tester.widget<TextField>(urlFieldFinder);
      expect(textField.textInputAction, TextInputAction.done);

      await tester.tap(urlFieldFinder);
      await tester.pump();
      final editable = tester.widget<EditableText>(
        find.descendant(
          of: urlFieldFinder,
          matching: find.byType(EditableText),
        ),
      );
      expect(editable.focusNode.hasFocus, isTrue);

      await tester.enterText(
        urlFieldFinder,
        'https://example.com/release.apk',
      );
      await tester.pump();

      tester.view.viewInsets = const FakeViewPadding(bottom: 280);
      await tester.pump();

      final qrImage = tester.widget<QrImageView>(
        find.byKey(const Key('qr-image')),
      );
      expect(qrImage.size, lessThan(240));

      await tester.ensureVisible(find.byKey(const Key('copy-qr-link')));
      await tester.pumpAndSettle();
      expect(
        tester.getRect(find.byKey(const Key('copy-qr-link'))).bottom,
        lessThanOrEqualTo(640 - 280),
      );

      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pump();
      expect(editable.focusNode.hasFocus, isFalse);
    },
  );

  testWidgets(
    'TorchButton is 48x48, fires callback, and changes decoration color when toggled',
    (WidgetTester tester) async {
      var taps = 0;

      await tester.pumpWidget(
        MaterialApp(
          theme: GannetTheme.dark(),
          home: Scaffold(
            body: Center(
              child: TorchButton(
                on: false,
                onPressed: () => taps++,
              ),
            ),
          ),
        ),
      );

      expect(tester.getSize(find.byType(TorchButton)), const Size(48, 48));
      final offDecoration = tester
          .widget<DecoratedBox>(
            find.descendant(
              of: find.byType(TorchButton),
              matching: find.byType(DecoratedBox),
            ),
          )
          .decoration as BoxDecoration;

      await tester.tap(find.byKey(const Key('qr-torch-button')));
      await tester.pump();
      expect(taps, 1);

      await tester.pumpWidget(
        MaterialApp(
          theme: GannetTheme.dark(),
          home: Scaffold(
            body: Center(
              child: TorchButton(
                on: true,
                onPressed: () => taps++,
              ),
            ),
          ),
        ),
      );

      expect(tester.getSize(find.byType(TorchButton)), const Size(48, 48));
      final onDecoration = tester
          .widget<DecoratedBox>(
            find.descendant(
              of: find.byType(TorchButton),
              matching: find.byType(DecoratedBox),
            ),
          )
          .decoration as BoxDecoration;

      expect(onDecoration.color, isNot(offDecoration.color));
    },
  );
}
