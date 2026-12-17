import 'dart:async';
import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_notifications.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/data/state_store.dart';

class _ProgressUpdateCall {
  const _ProgressUpdateCall({
    required this.activeCount,
    this.singleId,
    this.singleFileName,
    this.percent,
    this.subtitle,
  });

  final int activeCount;
  final String? singleId;
  final String? singleFileName;
  final int? percent;
  final String? subtitle;
}

class _FinishedCall {
  const _FinishedCall({
    required this.downloadId,
    required this.fileName,
    required this.success,
    this.error,
  });

  final String downloadId;
  final String fileName;
  final bool success;
  final String? error;
}

class _FakeDownloadNotifications implements DownloadNotifications {
  final StreamController<DownloadNotificationAction> actionController =
      StreamController<DownloadNotificationAction>.broadcast();

  int ensurePermissionCalls = 0;
  int startForegroundCalls = 0;
  int stopForegroundCalls = 0;
  int disposeCalls = 0;
  bool throwOnEnsurePermission = false;
  bool permissionResult = true;

  final List<_ProgressUpdateCall> progressUpdates = <_ProgressUpdateCall>[];
  final List<_FinishedCall> finishedCalls = <_FinishedCall>[];

  @override
  Future<bool> ensurePermission() async {
    ensurePermissionCalls++;
    if (throwOnEnsurePermission) {
      throw StateError('permission check failed');
    }
    return permissionResult;
  }

  @override
  Future<void> startForeground() async {
    startForegroundCalls++;
  }

  @override
  Future<void> updateProgress({
    required int activeCount,
    String? singleId,
    String? singleFileName,
    int? percent,
    String? subtitle,
  }) async {
    progressUpdates.add(
      _ProgressUpdateCall(
        activeCount: activeCount,
        singleId: singleId,
        singleFileName: singleFileName,
        percent: percent,
        subtitle: subtitle,
      ),
    );
  }

  @override
  Future<void> stopForeground() async {
    stopForegroundCalls++;
  }

  @override
  Future<void> showFinished({
    required String downloadId,
    required String fileName,
    required bool success,
    String? error,
  }) async {
    finishedCalls.add(
      _FinishedCall(
        downloadId: downloadId,
        fileName: fileName,
        success: success,
        error: error,
      ),
    );
  }

  @override
  Stream<DownloadNotificationAction> get actions => actionController.stream;

  @override
  void dispose() {
    disposeCalls++;
    unawaited(actionController.close());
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

class _RunnerInvocation {
  _RunnerInvocation({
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

Future<void> _waitUntil(
  DownloadManager manager,
  bool Function() predicate,
) {
  if (predicate()) {
    return Future<void>.value();
  }
  final completer = Completer<void>();
  void listener() {
    if (predicate() && !completer.isCompleted) {
      manager.removeListener(listener);
      completer.complete();
    }
  }

  manager.addListener(listener);
  return completer.future;
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  late Directory tempDir;
  late _FakeDownloadStore fakeStore;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_notifications_test_');
    fakeStore = _FakeDownloadStore(tempDir);
  });

  tearDown(() async {
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  group('DownloadManager notification integration', () {
    test('requests permission once, starts service once, and stops after last completes', () async {
      final notifications = _FakeDownloadNotifications()
        ..throwOnEnsurePermission = true;
      final invocations = <_RunnerInvocation>[];
      final manager = DownloadManager(
        store: fakeStore,
        notifications: notifications,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) {
          final call = _RunnerInvocation(
            uri: uri,
            allocateName: allocateName,
            onProgress: onProgress,
            cancelToken: cancelToken,
            resume: resume,
          );
          invocations.add(call);
          return call.completer.future;
        },
      );

      expect(notifications.ensurePermissionCalls, 0);
      expect(notifications.startForegroundCalls, 0);

      final first = manager.start(Uri.parse('https://example.com/one.zip'));
      expect(notifications.ensurePermissionCalls, 1);
      expect(notifications.startForegroundCalls, 1);
      expect(notifications.progressUpdates, hasLength(1));
      expect(notifications.progressUpdates.single.activeCount, 1);
      expect(notifications.progressUpdates.single.singleId, first.id);
      expect(notifications.progressUpdates.single.singleFileName, 'one.zip');
      expect(notifications.progressUpdates.single.percent, isNull);

      manager.start(Uri.parse('https://example.com/two.zip'));
      expect(notifications.ensurePermissionCalls, 1);
      expect(notifications.startForegroundCalls, 1);
      expect(notifications.progressUpdates.last.activeCount, 2);
      expect(notifications.progressUpdates.last.singleId, isNull);
      expect(notifications.progressUpdates.last.percent, isNull);
      expect(notifications.progressUpdates.last.subtitle, '2 downloads');

      final file1 = File.fromUri(tempDir.uri.resolve('one.tmp'));
      await file1.writeAsString('one');
      invocations[0].completer.complete(
        DownloadResult(file: file1, fileName: 'one.zip', bytes: 3),
      );
      await _waitUntil(
        manager,
        () => manager.items[0].status == DownloadStatus.completed,
      );

      // One active download remains, so foreground must stay active.
      expect(notifications.stopForegroundCalls, 0);
      expect(notifications.finishedCalls, hasLength(1));
      expect(notifications.finishedCalls.single.downloadId, first.id);
      expect(notifications.finishedCalls.single.fileName, 'one.zip');
      expect(notifications.finishedCalls.single.success, isTrue);
      expect(notifications.finishedCalls.single.error, isNull);

      final file2 = File.fromUri(tempDir.uri.resolve('two.tmp'));
      await file2.writeAsString('two');
      invocations[1].completer.complete(
        DownloadResult(file: file2, fileName: 'two.zip', bytes: 3),
      );
      await _waitUntil(
        manager,
        () => manager.items[1].status == DownloadStatus.completed,
      );

      expect(notifications.stopForegroundCalls, 1);
      expect(notifications.finishedCalls, hasLength(2));
      expect(notifications.finishedCalls[1].success, isTrue);

      manager.dispose();
      expect(notifications.disposeCalls, 1);
      expect(notifications.stopForegroundCalls, 2);
    });

    test('throttles updateProgress to 1/sec and >=1% change with speed subtitle', () async {
      var currentTime = DateTime(2026, 12, 16, 12, 0, 0);
      final notifications = _FakeDownloadNotifications();
      final invocations = <_RunnerInvocation>[];
      final manager = DownloadManager(
        store: fakeStore,
        notifications: notifications,
        clock: () => currentTime,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) {
          final call = _RunnerInvocation(
            uri: uri,
            allocateName: allocateName,
            onProgress: onProgress,
            cancelToken: cancelToken,
            resume: resume,
          );
          invocations.add(call);
          return call.completer.future;
        },
      );

      final item = manager.start(Uri.parse('https://example.com/big.iso'));
      expect(notifications.progressUpdates, hasLength(1));

      // Within 1 second: throttled even though percent changes.
      currentTime = currentTime.add(const Duration(milliseconds: 300));
      invocations.single.onProgress!(
        DownloadProgress(
          receivedBytes: 200,
          totalBytes: 1000,
          bytesPerSecond: 1024 * 1024 * 1.2,
        ),
      );
      expect(notifications.progressUpdates, hasLength(1));

      // After 1 second: emitted with percent and formatted speed subtitle.
      currentTime = currentTime.add(const Duration(milliseconds: 800));
      invocations.single.onProgress!(
        DownloadProgress(
          receivedBytes: 500,
          totalBytes: 1000,
          bytesPerSecond: 1024 * 1024 * 1.2,
        ),
      );
      expect(notifications.progressUpdates, hasLength(2));
      expect(notifications.progressUpdates.last.singleId, item.id);
      expect(notifications.progressUpdates.last.percent, 50);
      expect(notifications.progressUpdates.last.subtitle, '1.2 MB/s');

      // After another 1.5 seconds, but percent unchanged (504/1000 -> 50%): skipped.
      currentTime = currentTime.add(const Duration(milliseconds: 1500));
      invocations.single.onProgress!(
        DownloadProgress(
          receivedBytes: 504,
          totalBytes: 1000,
          bytesPerSecond: 1024 * 1024 * 2.0,
        ),
      );
      expect(notifications.progressUpdates, hasLength(2));

      // Percent changes by >=1% (510/1000 -> 51%): emitted.
      currentTime = currentTime.add(const Duration(milliseconds: 100));
      invocations.single.onProgress!(
        DownloadProgress(
          receivedBytes: 510,
          totalBytes: 1000,
          bytesPerSecond: 1024 * 1024 * 2.0,
        ),
      );
      expect(notifications.progressUpdates, hasLength(3));
      expect(notifications.progressUpdates.last.percent, 51);
      expect(notifications.progressUpdates.last.subtitle, '2.0 MB/s');

      manager.dispose();
    });

    test('showFinished reports failure with error and skips cancelled', () async {
      final notifications = _FakeDownloadNotifications();
      final invocations = <_RunnerInvocation>[];
      final manager = DownloadManager(
        store: fakeStore,
        notifications: notifications,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) {
          final call = _RunnerInvocation(
            uri: uri,
            allocateName: allocateName,
            onProgress: onProgress,
            cancelToken: cancelToken,
            resume: resume,
          );
          invocations.add(call);
          return call.completer.future;
        },
      );

      final failItem = manager.start(Uri.parse('https://example.com/fail.zip'));
      invocations[0].completer.completeError(const DownloadException('HTTP 503'));
      await _waitUntil(
        manager,
        () => manager.items[0].status == DownloadStatus.failed,
      );

      expect(notifications.stopForegroundCalls, 1);
      expect(notifications.finishedCalls, hasLength(1));
      expect(notifications.finishedCalls.single.downloadId, failItem.id);
      expect(notifications.finishedCalls.single.fileName, 'fail.zip');
      expect(notifications.finishedCalls.single.success, isFalse);
      expect(notifications.finishedCalls.single.error, 'HTTP 503');

      final cancelItem = manager.start(Uri.parse('https://example.com/cancel.zip'));
      expect(notifications.startForegroundCalls, 2);
      manager.cancel(cancelItem.id);
      invocations[1].completer.completeError(const DownloadCancelledException());
      await _waitUntil(
        manager,
        () => manager.items[1].status == DownloadStatus.cancelled,
      );

      expect(notifications.stopForegroundCalls, 2);
      expect(notifications.finishedCalls, hasLength(1));

      manager.dispose();
    });

    test('restore with no active items does not start foreground service', () async {
      final stateDir = await Directory.systemTemp.createTemp('readm_notif_restore_');
      addTearDown(() async {
        if (await stateDir.exists()) {
          await stateDir.delete(recursive: true);
        }
      });

      final seedStore = StateStore(directoryProvider: () async => stateDir);
      await seedStore.updateDownloads(const <StoredDownload>[
        StoredDownload(
          id: 'download-1',
          url: 'https://example.com/paused.zip',
          fileName: 'paused.zip',
          category: 'Programs',
          status: 'paused',
          receivedBytes: 10,
          totalBytes: 100,
        ),
        StoredDownload(
          id: 'download-2',
          url: 'https://example.com/done.zip',
          fileName: 'done.zip',
          category: 'Programs',
          status: 'completed',
          receivedBytes: 100,
          totalBytes: 100,
        ),
      ]);

      final notifications = _FakeDownloadNotifications();
      final manager = DownloadManager(
        store: fakeStore,
        stateStore: StateStore(directoryProvider: () async => stateDir),
        notifications: notifications,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) =>
            Completer<DownloadResult>().future,
      );

      await manager.restore();

      expect(manager.items, hasLength(2));
      expect(notifications.startForegroundCalls, 0);
      expect(notifications.ensurePermissionCalls, 0);
      expect(notifications.finishedCalls, isEmpty);

      manager.dispose();
    });

    test('action stream routes pause, resume, cancel, retry, pauseAll, cancelAll and ignores unknown ids', () async {
      final notifications = _FakeDownloadNotifications();
      final invocations = <_RunnerInvocation>[];
      final manager = DownloadManager(
        store: fakeStore,
        notifications: notifications,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) {
          final call = _RunnerInvocation(
            uri: uri,
            allocateName: allocateName,
            onProgress: onProgress,
            cancelToken: cancelToken,
            resume: resume,
          );
          invocations.add(call);
          return call.completer.future;
        },
      );

      final item1 = manager.start(Uri.parse('https://example.com/a.zip'));
      final item2 = manager.start(Uri.parse('https://example.com/b.zip'));
      manager.start(Uri.parse('https://example.com/c.zip'));

      // Unknown id is ignored without error.
      notifications.actionController.add(
        const DownloadNotificationAction(
          type: DownloadNotificationActionType.pause,
          downloadId: 'missing-id',
        ),
      );
      await Future<void>.microtask(() {});
      expect(invocations[0].cancelToken!.isPaused, isFalse);

      // pause -> item1
      notifications.actionController.add(
        DownloadNotificationAction(
          type: DownloadNotificationActionType.pause,
          downloadId: item1.id,
        ),
      );
      await Future<void>.microtask(() {});
      expect(invocations[0].cancelToken!.isPaused, isTrue);

      invocations[0].completer.completeError(
        const DownloadPausedException(
          partialPath: '',
          receivedBytes: 10,
          totalBytes: 100,
        ),
      );
      await _waitUntil(
        manager,
        () => manager.items[0].status == DownloadStatus.paused,
      );

      // resume -> item1
      notifications.actionController.add(
        DownloadNotificationAction(
          type: DownloadNotificationActionType.resume,
          downloadId: item1.id,
        ),
      );
      await Future<void>.microtask(() {});
      expect(invocations, hasLength(4));
      expect(manager.items[0].status, DownloadStatus.downloading);

      // pauseAll -> pauses all downloading items (item1, item2, item3)
      notifications.actionController.add(
        const DownloadNotificationAction(
          type: DownloadNotificationActionType.pauseAll,
        ),
      );
      await Future<void>.microtask(() {});
      expect(invocations[3].cancelToken!.isPaused, isTrue);
      expect(invocations[1].cancelToken!.isPaused, isTrue);
      expect(invocations[2].cancelToken!.isPaused, isTrue);

      invocations[3].completer.completeError(
        const DownloadPausedException(partialPath: '', receivedBytes: 10),
      );
      invocations[1].completer.completeError(const DownloadException('err'));
      invocations[2].completer.completeError(const DownloadCancelledException());
      await _waitUntil(
        manager,
        () =>
            manager.items[0].status == DownloadStatus.paused &&
            manager.items[1].status == DownloadStatus.failed &&
            manager.items[2].status == DownloadStatus.cancelled,
      );

      // cancel -> paused item1 becomes cancelled
      notifications.actionController.add(
        DownloadNotificationAction(
          type: DownloadNotificationActionType.cancel,
          downloadId: item1.id,
        ),
      );
      await Future<void>.microtask(() {});
      expect(manager.items[0].status, DownloadStatus.cancelled);

      // retry -> failed item2 restarts
      notifications.actionController.add(
        DownloadNotificationAction(
          type: DownloadNotificationActionType.retry,
          downloadId: item2.id,
        ),
      );
      await Future<void>.microtask(() {});
      expect(invocations, hasLength(5));
      expect(manager.items[1].status, DownloadStatus.downloading);

      // cancelAll -> cancels active item2
      notifications.actionController.add(
        const DownloadNotificationAction(
          type: DownloadNotificationActionType.cancelAll,
        ),
      );
      await Future<void>.microtask(() {});
      expect(invocations[4].cancelToken!.isCancelled, isTrue);

      manager.dispose();
    });

    test('DownloadManager without notifications still functions identically', () async {
      final invocations = <_RunnerInvocation>[];
      final manager = DownloadManager(
        store: fakeStore,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) {
          final call = _RunnerInvocation(
            uri: uri,
            allocateName: allocateName,
            onProgress: onProgress,
            cancelToken: cancelToken,
            resume: resume,
          );
          invocations.add(call);
          return call.completer.future;
        },
      );

      final item = manager.start(Uri.parse('https://example.com/plain.zip'));
      final file = File.fromUri(tempDir.uri.resolve('plain.tmp'));
      await file.writeAsString('ok');
      invocations.single.completer.complete(
        DownloadResult(file: file, fileName: 'plain.zip', bytes: 2),
      );
      await _waitUntil(
        manager,
        () => manager.items.single.status == DownloadStatus.completed,
      );

      expect(manager.items.single.id, item.id);
      expect(manager.items.single.status, DownloadStatus.completed);

      manager.dispose();
    });
  });

  group('PlatformDownloadNotifications', () {
    const channel = MethodChannel('com.gannet.downloader/notifications');
    const actionsChannel =
        EventChannel('com.gannet.downloader/notifications/actions');

    tearDown(() {
      final messenger =
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
      messenger.setMockMethodCallHandler(channel, null);
      messenger.setMockStreamHandler(actionsChannel, null);
    });

    test('treats MissingPluginException as no-op, false, and empty stream', () async {
      final platform = PlatformDownloadNotifications();

      expect(await platform.ensurePermission(), isFalse);
      await platform.startForeground();
      await platform.updateProgress(
        activeCount: 1,
        singleId: 'download-1',
        singleFileName: 'file.zip',
        percent: 42,
        subtitle: '1.0 MB/s',
      );
      await platform.stopForeground();
      await platform.showFinished(
        downloadId: 'download-1',
        fileName: 'file.zip',
        success: true,
      );

      final received = <DownloadNotificationAction>[];
      final sub = platform.actions.listen(received.add);
      await Future<void>.delayed(Duration.zero);
      await sub.cancel();

      expect(received, isEmpty);
      platform.dispose();
    });

    test('invokes expected method channel names/args and parses action events', () async {
      final recordedCalls = <MethodCall>[];
      final messenger =
          TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
      messenger.setMockMethodCallHandler(channel, (MethodCall call) async {
        recordedCalls.add(call);
        if (call.method == 'ensurePermission') {
          return true;
        }
        return null;
      });

      MockStreamHandlerEventSink? eventSink;
      messenger.setMockStreamHandler(
        actionsChannel,
        MockStreamHandler.inline(
          onListen: (Object? arguments, MockStreamHandlerEventSink events) {
            eventSink = events;
          },
          onCancel: (Object? arguments) {
            eventSink = null;
          },
        ),
      );

      final platform = PlatformDownloadNotifications();
      expect(await platform.ensurePermission(), isTrue);
      await platform.startForeground();
      await platform.updateProgress(
        activeCount: 1,
        singleId: 'download-7',
        singleFileName: 'movie.mp4',
        percent: 65,
        subtitle: '3.4 MB/s',
      );
      await platform.showFinished(
        downloadId: 'download-7',
        fileName: 'movie.mp4',
        success: false,
        error: 'Timed out',
      );
      await platform.stopForeground();

      expect(
        recordedCalls.map((call) => call.method).toList(),
        <String>['ensurePermission', 'start', 'update', 'finished', 'stop'],
      );
      expect(
        recordedCalls[2].arguments,
        <String, dynamic>{
          'activeCount': 1,
          'singleId': 'download-7',
          'singleFileName': 'movie.mp4',
          'percent': 65,
          'subtitle': '3.4 MB/s',
        },
      );
      expect(
        recordedCalls[3].arguments,
        <String, dynamic>{
          'downloadId': 'download-7',
          'fileName': 'movie.mp4',
          'success': false,
          'error': 'Timed out',
        },
      );

      final received = <DownloadNotificationAction>[];
      final sub = platform.actions.listen(received.add);

      eventSink!.success(<String, dynamic>{
        'action': 'pause',
        'downloadId': 'download-7',
      });
      eventSink!.success(<String, dynamic>{
        'action': 'pauseAll',
        'downloadId': null,
      });
      eventSink!.success(<String, dynamic>{
        'action': 'unknownAction',
        'downloadId': 'download-7',
      });
      eventSink!.success('invalid');

      await Future<void>.delayed(Duration.zero);
      expect(received, <DownloadNotificationAction>[
        const DownloadNotificationAction(
          type: DownloadNotificationActionType.pause,
          downloadId: 'download-7',
        ),
        const DownloadNotificationAction(
          type: DownloadNotificationActionType.pauseAll,
        ),
      ]);

      await sub.cancel();
      platform.dispose();
    });
  });
}
