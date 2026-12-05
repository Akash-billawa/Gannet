import 'dart:async';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';

class _SavedCall {
  const _SavedCall({
    required this.file,
    required this.fileName,
    this.mimeType,
  });

  final File file;
  final String fileName;
  final String? mimeType;
}

class _FakeDownloadStore implements DownloadStore {
  _FakeDownloadStore(this.tempDir);

  final Directory tempDir;
  final List<_SavedCall> calls = <_SavedCall>[];
  Future<String> Function({
    required File file,
    required String fileName,
    String? mimeType,
  })? onSave;

  @override
  Future<Directory> temporaryDirectory() async => tempDir;

  @override
  Future<String> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  }) async {
    calls.add(_SavedCall(file: file, fileName: fileName, mimeType: mimeType));
    final handler = onSave;
    if (handler != null) {
      return handler(file: file, fileName: fileName, mimeType: mimeType);
    }
    return 'Download/Gannet/$fileName';
  }
}

class _RunnerInvocation {
  _RunnerInvocation({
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
  late Directory tempDir;
  late _FakeDownloadStore fakeStore;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_download_manager_');
    fakeStore = _FakeDownloadStore(tempDir);
  });

  tearDown(() async {
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  test('start adds a downloading item with normalized URL and invokes runner', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    var notifications = 0;
    manager.addListener(() => notifications++);

    final first = manager.start(
      Uri.parse('HTTPS://Example.COM/files/report%20v1.pdf#page=2'),
    );
    final second = manager.start(Uri.parse('https://example.com/'));

    expect(notifications, 2);
    expect(first.id, 'download-1');
    expect(first.url, 'https://example.com/files/report%20v1.pdf');
    expect(first.fileName, 'report v1.pdf');
    expect(first.status, DownloadStatus.downloading);
    expect(first.isActive, isTrue);
    expect(first.isFinished, isFalse);
    expect(first.fraction, isNull);

    expect(second.id, 'download-2');
    expect(second.fileName, 'download');
    expect(manager.items, hasLength(2));
    expect(
      () => manager.items.add(first),
      throwsUnsupportedError,
    );

    expect(invocations, hasLength(2));
    expect(
      invocations.first.uri.toString(),
      'https://example.com/files/report%20v1.pdf',
    );
    expect(invocations.first.cancelToken, isNotNull);

    manager.dispose();
  });

  test('progress events update received, total, bytesPerSecond, and notify listeners', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(Uri.parse('https://example.com/archive.zip'));
    var notifications = 0;
    manager.addListener(() => notifications++);

    invocations.single.onProgress!(
      DownloadProgress(
        receivedBytes: 250,
        totalBytes: 1000,
        bytesPerSecond: 512.5,
      ),
    );

    var current = manager.items.single;
    expect(notifications, 1);
    expect(current.receivedBytes, 250);
    expect(current.totalBytes, 1000);
    expect(current.bytesPerSecond, 512.5);
    expect(current.fraction, 0.25);

    invocations.single.onProgress!(
      DownloadProgress(
        receivedBytes: 1500,
        totalBytes: 1000,
        bytesPerSecond: 1024.0,
      ),
    );

    current = manager.items.single;
    expect(notifications, 2);
    expect(current.fraction, 1.0);

    invocations.single.onProgress!(
      DownloadProgress(
        receivedBytes: 50,
        totalBytes: 0,
        bytesPerSecond: 100.0,
      ),
    );

    current = manager.items.single;
    expect(notifications, 3);
    expect(current.fraction, isNull);

    manager.dispose();
  });

  test('allocateName de-duplicates repeated suggested filenames with (1)', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(Uri.parse('https://example.com/a'));
    manager.start(Uri.parse('https://example.com/b'));

    final firstAllocated = await invocations[0].allocateName('report.pdf');
    final secondAllocated = await invocations[1].allocateName('report.pdf');
    final thirdCandidate = await invocations[1].allocateName('..//report.pdf');

    expect(firstAllocated, 'report.pdf');
    expect(secondAllocated, 'report (1).pdf');
    expect(thirdCandidate, 'report (1).pdf');
    expect(manager.items[0].fileName, 'report.pdf');
    expect(manager.items[1].fileName, 'report (1).pdf');

    manager.dispose();
  });

  test('success saves via store, marks completed with savedPath, and deletes temp file', () async {
    final invocations = <_RunnerInvocation>[];
    final saveCompleter = Completer<String>();
    fakeStore.onSave = ({
      required file,
      required fileName,
      mimeType,
    }) =>
        saveCompleter.future;

    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    final observedStatuses = <DownloadStatus>[];
    manager.addListener(() {
      if (manager.items.isNotEmpty) {
        observedStatuses.add(manager.items.single.status);
      }
    });

    manager.start(Uri.parse('https://example.com/raw'));
    final tempFile = File.fromUri(tempDir.uri.resolve('payload.tmp'));
    await tempFile.writeAsString('hello world');

    invocations.single.completer.complete(
      DownloadResult(
        file: tempFile,
        fileName: 'final-report.pdf',
        mimeType: 'application/pdf',
        bytes: 11,
      ),
    );

    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.saving,
    );
    expect(manager.items.single.fileName, 'final-report.pdf');
    expect(manager.items.single.isActive, isTrue);

    saveCompleter.complete('Download/Gannet/final-report.pdf');
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.completed,
    );

    final completed = manager.items.single;
    expect(observedStatuses, <DownloadStatus>[
      DownloadStatus.downloading,
      DownloadStatus.saving,
      DownloadStatus.completed,
    ]);
    expect(completed.savedPath, 'Download/Gannet/final-report.pdf');
    expect(completed.error, isNull);
    expect(completed.isActive, isFalse);
    expect(completed.isFinished, isTrue);
    expect(manager.hasFinished, isTrue);

    expect(fakeStore.calls, hasLength(1));
    expect(fakeStore.calls.single.file.path, tempFile.path);
    expect(fakeStore.calls.single.fileName, 'final-report.pdf');
    expect(fakeStore.calls.single.mimeType, 'application/pdf');
    expect(await tempFile.exists(), isFalse);

    manager.dispose();
  });

  test('DownloadException marks item failed with its message and other errors use toString', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(Uri.parse('https://example.com/a.bin'));
    manager.start(Uri.parse('https://example.com/b.bin'));

    invocations[0].completer.completeError(
      const DownloadException('HTTP 503 Service Unavailable'),
    );
    invocations[1].completer.completeError(StateError('unexpected failure'));

    await _waitUntil(
      manager,
      () =>
          manager.items[0].status == DownloadStatus.failed &&
          manager.items[1].status == DownloadStatus.failed,
    );

    expect(manager.items[0].error, 'HTTP 503 Service Unavailable');
    expect(manager.items[0].isFinished, isTrue);
    expect(manager.items[1].error, StateError('unexpected failure').toString());
    expect(manager.items[1].isFinished, isTrue);

    manager.dispose();
  });

  test('DownloadCancelledException marks item cancelled with null error', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(Uri.parse('https://example.com/video.mp4'));
    invocations.single.completer.completeError(const DownloadCancelledException());

    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.cancelled,
    );

    final item = manager.items.single;
    expect(item.status, DownloadStatus.cancelled);
    expect(item.error, isNull);
    expect(item.isFinished, isTrue);
    expect(item.isActive, isFalse);

    manager.dispose();
  });

  test('cancel cancels active token and ignores unknown or non-downloading ids', () async {
    final invocations = <_RunnerInvocation>[];
    final saveCompleter = Completer<String>();
    fakeStore.onSave = ({
      required file,
      required fileName,
      mimeType,
    }) =>
        saveCompleter.future;

    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    final activeItem = manager.start(Uri.parse('https://example.com/active.bin'));
    final savingItem = manager.start(Uri.parse('https://example.com/saving.bin'));
    final doneItem = manager.start(Uri.parse('https://example.com/done.bin'));

    manager.cancel('unknown-id');
    expect(invocations[0].cancelToken!.isCancelled, isFalse);

    manager.cancel(activeItem.id);
    expect(invocations[0].cancelToken!.isCancelled, isTrue);

    final savingFile = File.fromUri(tempDir.uri.resolve('saving.tmp'));
    await savingFile.writeAsString('saving');
    invocations[1].completer.complete(
      DownloadResult(
        file: savingFile,
        fileName: 'saving.bin',
        bytes: 6,
      ),
    );
    await _waitUntil(
      manager,
      () => manager.items[1].status == DownloadStatus.saving,
    );
    manager.cancel(savingItem.id);
    expect(invocations[1].cancelToken!.isCancelled, isFalse);

    invocations[2].completer.completeError(const DownloadException('boom'));
    await _waitUntil(
      manager,
      () => manager.items[2].status == DownloadStatus.failed,
    );
    manager.cancel(doneItem.id);
    expect(invocations[2].cancelToken!.isCancelled, isFalse);

    saveCompleter.complete('Download/Gannet/saving.bin');
    await _waitUntil(
      manager,
      () => manager.items[1].status == DownloadStatus.completed,
    );

    manager.dispose();
  });

  test('clearFinished removes only finished items and notifies only when changed', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    final active = manager.start(Uri.parse('https://example.com/active.zip'));
    final completed = manager.start(Uri.parse('https://example.com/done.zip'));
    final failed = manager.start(Uri.parse('https://example.com/fail.zip'));
    final cancelled = manager.start(Uri.parse('https://example.com/cancel.zip'));

    var notifications = 0;
    manager.addListener(() => notifications++);

    manager.clearFinished();
    expect(notifications, 0);
    expect(manager.hasFinished, isFalse);

    final doneFile = File.fromUri(tempDir.uri.resolve('done.tmp'));
    await doneFile.writeAsString('ok');
    invocations[1].completer.complete(
      DownloadResult(file: doneFile, fileName: 'done.zip', bytes: 2),
    );
    invocations[2].completer.completeError(const DownloadException('err'));
    invocations[3].completer.completeError(const DownloadCancelledException());

    await _waitUntil(
      manager,
      () =>
          manager.items[1].status == DownloadStatus.completed &&
          manager.items[2].status == DownloadStatus.failed &&
          manager.items[3].status == DownloadStatus.cancelled,
    );

    expect(manager.hasFinished, isTrue);
    final beforeClearNotifications = notifications;

    manager.clearFinished();
    expect(notifications, beforeClearNotifications + 1);
    expect(manager.items.map((item) => item.id).toList(), <String>[active.id]);
    expect(completed.id, 'download-2');
    expect(failed.id, 'download-3');
    expect(cancelled.id, 'download-4');
    expect(manager.hasFinished, isFalse);

    manager.clearFinished();
    expect(notifications, beforeClearNotifications + 1);

    manager.dispose();
  });

  test('start rejects ftp, missing-host, and relative URIs with ArgumentError', () {
    var runnerCalls = 0;
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        runnerCalls++;
        return Completer<DownloadResult>().future;
      },
    );

    var notifications = 0;
    manager.addListener(() => notifications++);

    expect(
      () => manager.start(Uri.parse('ftp://example.com/file.zip')),
      throwsArgumentError,
    );
    expect(
      () => manager.start(Uri.parse('https:///missing-host.zip')),
      throwsArgumentError,
    );
    expect(
      () => manager.start(Uri.parse('/relative/path.zip')),
      throwsArgumentError,
    );

    expect(manager.items, isEmpty);
    expect(runnerCalls, 0);
    expect(notifications, 0);

    manager.dispose();
  });

  test('dispose cancels active tokens, does not throw, and ignores late events', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(Uri.parse('https://example.com/one.bin'));
    manager.start(Uri.parse('https://example.com/two.bin'));

    invocations[1].completer.completeError(const DownloadException('failed early'));
    await _waitUntil(
      manager,
      () => manager.items[1].status == DownloadStatus.failed,
    );

    var lateNotifications = 0;
    manager.addListener(() => lateNotifications++);

    expect(() => manager.dispose(), returnsNormally);
    expect(invocations[0].cancelToken!.isCancelled, isTrue);
    expect(invocations[1].cancelToken!.isCancelled, isFalse);

    invocations[0].onProgress!(
      DownloadProgress(receivedBytes: 10, totalBytes: 100, bytesPerSecond: 10),
    );
    invocations[0].completer.completeError(const DownloadCancelledException());
    await Future<void>.microtask(() {});

    expect(lateNotifications, 0);
  });

  test('start uses preferredFileName for allocation and deduplicates it', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(
      Uri.parse('https://example.com/one'),
      preferredFileName: 'qr name.zip',
    );
    manager.start(
      Uri.parse('https://example.com/two'),
      preferredFileName: 'qr name.zip',
    );

    final firstAllocated = await invocations[0].allocateName('server.bin');
    final secondAllocated = await invocations[1].allocateName('server2.bin');

    expect(firstAllocated, 'qr name.zip');
    expect(secondAllocated, 'qr name (1).zip');
    expect(manager.items[0].fileName, 'qr name.zip');
    expect(manager.items[1].fileName, 'qr name (1).zip');

    manager.dispose();
  });

  test('start sanitizes preferredFileName', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
      }) {
        final call = _RunnerInvocation(
          uri: uri,
          allocateName: allocateName,
          onProgress: onProgress,
          cancelToken: cancelToken,
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(
      Uri.parse('https://example.com/evil'),
      preferredFileName: '../evil?.bin',
    );

    final allocated = await invocations.single.allocateName('server.bin');
    expect(allocated, 'evil.bin');
    expect(manager.items.single.fileName, 'evil.bin');

    manager.dispose();
  });
}
