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
import 'package:readm/src/data/share_intent_bridge.dart';
import 'package:readm/src/ui/theme/gannet_components.dart';

class _FakeShareIntentBridge implements ShareIntentBridge {
  _FakeShareIntentBridge({this.initialPayload});

  SharedLinkPayload? initialPayload;
  int consumeInitialCalls = 0;
  final StreamController<SharedLinkPayload> _controller =
      StreamController<SharedLinkPayload>.broadcast();

  bool get hasListener => _controller.hasListener;

  void emit(SharedLinkPayload payload) {
    _controller.add(payload);
  }

  @override
  Future<SharedLinkPayload?> consumeInitial() async {
    consumeInitialCalls++;
    final value = initialPayload;
    initialPayload = null;
    return value;
  }

  @override
  Stream<SharedLinkPayload> get links => _controller.stream;

  @override
  void dispose() {
    unawaited(_controller.close());
  }
}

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
  TestWidgetsFlutterBinding.ensureInitialized();

  group('HomeScreen share intent wiring', () {
    late Directory tempDir;
    late List<_RunnerCall> calls;
    late DownloadManager manager;

    setUp(() async {
      tempDir = await Directory.systemTemp.createTemp('readm_share_intent_');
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
          final call = _RunnerCall(uri: uri, allocateName: allocateName);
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

    testWidgets(
      'initial share opens Add URL sheet prefilled with Continue enabled and does not auto-start',
      (WidgetTester tester) async {
        final bridge = _FakeShareIntentBridge(
          initialPayload: const SharedLinkPayload(
            text: 'Check out https://example.com/installer.apk.',
            fromView: false,
          ),
        );
        addTearDown(bridge.dispose);

        await tester.pumpWidget(
          GannetApp(manager: manager, shareIntents: bridge),
        );
        await tester.pumpAndSettle();

        expect(bridge.consumeInitialCalls, 1);
        final fieldFinder = find.byKey(const Key('url-field'));
        expect(fieldFinder, findsOneWidget);
        expect(
          tester.widget<TextField>(fieldFinder).controller!.text,
          'https://example.com/installer.apk',
        );
        expect(find.byKey(const Key('add-url-preview')), findsOneWidget);

        final continueButton = tester.widget<GPrimaryButton>(
          find.byKey(const Key('download-button')),
        );
        expect(continueButton.onPressed, isNotNull);
        expect(calls, isEmpty);

        // User confirms in the sheet to start download.
        await tester.tap(find.byKey(const Key('download-button')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 400));

        expect(calls, hasLength(1));
        expect(
          calls.single.uri.toString(),
          'https://example.com/installer.apk',
        );
        expect(bridge.consumeInitialCalls, 1);
      },
    );

    testWidgets(
      'streamed share opens Add URL sheet prefilled and ignores shares while sheet is open',
      (WidgetTester tester) async {
        final bridge = _FakeShareIntentBridge();
        addTearDown(bridge.dispose);

        await tester.pumpWidget(
          GannetApp(manager: manager, shareIntents: bridge),
        );
        await tester.pumpAndSettle();

        expect(bridge.consumeInitialCalls, 1);
        expect(find.byKey(const Key('url-field')), findsNothing);
        expect(bridge.hasListener, isTrue);

        bridge.emit(
          const SharedLinkPayload(
            text: 'https://example.com/warm-start.zip',
            fromView: true,
          ),
        );
        await tester.pumpAndSettle();

        final fieldFinder = find.byKey(const Key('url-field'));
        expect(fieldFinder, findsOneWidget);
        expect(
          tester.widget<TextField>(fieldFinder).controller!.text,
          'https://example.com/warm-start.zip',
        );
        expect(
          tester
              .widget<GPrimaryButton>(find.byKey(const Key('download-button')))
              .onPressed,
          isNotNull,
        );
        expect(calls, isEmpty);

        // A share arriving while another sheet is already open is ignored.
        bridge.emit(
          const SharedLinkPayload(
            text: 'https://example.com/second-ignored.zip',
            fromView: false,
          ),
        );
        await tester.pumpAndSettle();

        expect(
          tester.widget<TextField>(fieldFinder).controller!.text,
          'https://example.com/warm-start.zip',
        );
        expect(calls, isEmpty);
      },
    );

    testWidgets('share without a valid http(s) URL does nothing', (
      WidgetTester tester,
    ) async {
      final bridge = _FakeShareIntentBridge(
        initialPayload: const SharedLinkPayload(
          text: 'ftp://example.com/ignored.zip',
          fromView: false,
        ),
      );
      addTearDown(bridge.dispose);

      await tester.pumpWidget(
        GannetApp(manager: manager, shareIntents: bridge),
      );
      await tester.pumpAndSettle();

      expect(bridge.consumeInitialCalls, 1);
      expect(find.byKey(const Key('url-field')), findsNothing);

      bridge.emit(
        const SharedLinkPayload(
          text: 'No link in this shared note',
          fromView: false,
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byKey(const Key('url-field')), findsNothing);
      expect(calls, isEmpty);
    });

    testWidgets('disposing HomeScreen cancels share stream subscription', (
      WidgetTester tester,
    ) async {
      final bridge = _FakeShareIntentBridge();
      addTearDown(bridge.dispose);

      await tester.pumpWidget(
        GannetApp(manager: manager, shareIntents: bridge),
      );
      await tester.pumpAndSettle();
      expect(bridge.hasListener, isTrue);

      await tester.pumpWidget(const SizedBox.shrink());
      await tester.pumpAndSettle();
      expect(bridge.hasListener, isFalse);
    });
  });

  group('PlatformShareIntentBridge', () {
    const channel = MethodChannel('com.gannet.downloader/share');
    const eventsChannel = EventChannel('com.gannet.downloader/share/events');

    tearDown(() {
      final messenger =
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
      messenger.setMockMethodCallHandler(channel, null);
      messenger.setMockStreamHandler(eventsChannel, null);
    });

    test('treats MissingPluginException as safe no-op', () async {
      final bridge = PlatformShareIntentBridge();

      expect(await bridge.consumeInitial(), isNull);

      final received = <SharedLinkPayload>[];
      final sub = bridge.links.listen(received.add);
      await Future<void>.delayed(Duration.zero);
      await sub.cancel();

      expect(received, isEmpty);
      bridge.dispose();
    });

    test('invokes consumeInitial and parses MethodChannel and EventChannel payloads', () async {
      final recordedCalls = <MethodCall>[];
      final messenger =
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;

      Object? nextInitialResponse = <String, dynamic>{
        'text': 'https://example.com/initial.zip',
        'fromView': true,
      };
      messenger.setMockMethodCallHandler(channel, (MethodCall call) async {
        recordedCalls.add(call);
        if (call.method == 'consumeInitial') {
          final current = nextInitialResponse;
          nextInitialResponse = null;
          return current;
        }
        return null;
      });

      MockStreamHandlerEventSink? eventSink;
      messenger.setMockStreamHandler(
        eventsChannel,
        MockStreamHandler.inline(
          onListen: (Object? arguments, MockStreamHandlerEventSink events) {
            eventSink = events;
          },
          onCancel: (Object? arguments) {
            eventSink = null;
          },
        ),
      );

      final bridge = PlatformShareIntentBridge();

      final initial = await bridge.consumeInitial();
      expect(
        initial,
        const SharedLinkPayload(
          text: 'https://example.com/initial.zip',
          fromView: true,
        ),
      );
      expect(await bridge.consumeInitial(), isNull);

      expect(recordedCalls, hasLength(2));
      expect(recordedCalls[0].method, 'consumeInitial');
      expect(recordedCalls[0].arguments, isNull);
      expect(recordedCalls[1].method, 'consumeInitial');

      final received = <SharedLinkPayload>[];
      final sub = bridge.links.listen(received.add);

      eventSink!.success(<String, dynamic>{
        'text': 'Check https://example.com/shared.apk',
        'fromView': false,
      });
      eventSink!.success(<String, dynamic>{
        'text': 'https://example.com/viewed.tar.gz',
        'fromView': true,
      });
      eventSink!.success(<String, dynamic>{
        'text': '',
        'fromView': false,
      });
      eventSink!.success('invalid');

      await Future<void>.delayed(Duration.zero);

      expect(received, const <SharedLinkPayload>[
        SharedLinkPayload(
          text: 'Check https://example.com/shared.apk',
          fromView: false,
        ),
        SharedLinkPayload(
          text: 'https://example.com/viewed.tar.gz',
          fromView: true,
        ),
      ]);

      await sub.cancel();
      bridge.dispose();
    });
  });
}
