import 'dart:async';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/data/state_store.dart';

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

class _UriActionCall {
  const _UriActionCall({required this.uri, this.mimeType});

  final String uri;
  final String? mimeType;
}

class _FakeDownloadStore implements DownloadStore {
  _FakeDownloadStore(this.tempDir);

  final Directory tempDir;
  final List<_SavedCall> calls = <_SavedCall>[];
  final List<_UriActionCall> openCalls = <_UriActionCall>[];
  final List<_UriActionCall> shareFileCalls = <_UriActionCall>[];
  final List<String> shareTextCalls = <String>[];
  Future<SavedFile> Function({
    required File file,
    required String fileName,
    String? mimeType,
  })? onSave;
  bool Function(String uri)? fileExistsHandler;

  @override
  Future<Directory> temporaryDirectory() async => tempDir;

  @override
  Future<SavedFile> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  }) async {
    calls.add(_SavedCall(file: file, fileName: fileName, mimeType: mimeType));
    final handler = onSave;
    if (handler != null) {
      return handler(file: file, fileName: fileName, mimeType: mimeType);
    }
    return SavedFile(
      path: 'Download/Gannet/$fileName',
      uri: 'content://media/test/$fileName',
    );
  }

  @override
  Future<void> openFile({required String uri, String? mimeType}) async {
    openCalls.add(_UriActionCall(uri: uri, mimeType: mimeType));
  }

  @override
  Future<void> shareFile({required String uri, String? mimeType}) async {
    shareFileCalls.add(_UriActionCall(uri: uri, mimeType: mimeType));
  }

  @override
  Future<void> shareText(String text) async {
    shareTextCalls.add(text);
  }

  @override
  Future<bool> fileExists(String uri) async =>
      fileExistsHandler?.call(uri) ?? true;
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
    final saveCompleter = Completer<SavedFile>();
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

    saveCompleter.complete(
      const SavedFile(
        path: 'Download/Gannet/final-report.pdf',
        uri: 'content://media/test/final-report.pdf',
      ),
    );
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
    expect(completed.savedUri, 'content://media/test/final-report.pdf');
    expect(completed.error, isNull);
    expect(completed.finishedAt, isNotNull);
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
    final saveCompleter = Completer<SavedFile>();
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

    saveCompleter.complete(
      const SavedFile(
        path: 'Download/Gannet/saving.bin',
        uri: 'content://media/test/saving.bin',
      ),
    );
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
        resume,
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

    manager.start(
      Uri.parse('https://example.com/evil'),
      preferredFileName: '../evil?.bin',
    );

    final allocated = await invocations.single.allocateName('server.bin');
    expect(allocated, 'evil.bin');
    expect(manager.items.single.fileName, 'evil.bin');

    manager.dispose();
  });

  test('retry after failure reruns with the same id and url and completes', () async {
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

    final started = manager.start(
      Uri.parse('https://example.com/retry.zip'),
      preferredFileName: 'custom-retry.zip',
    );
    await invocations[0].allocateName('server.bin');
    invocations[0].onProgress!(
      DownloadProgress(receivedBytes: 128, totalBytes: 512, bytesPerSecond: 64),
    );
    invocations[0].completer.completeError(const DownloadException('HTTP 503'));

    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.failed,
    );
    expect(manager.items.single.error, 'HTTP 503');

    manager.retry(started.id);

    expect(invocations, hasLength(2));
    expect(invocations[1].uri.toString(), 'https://example.com/retry.zip');
    expect(invocations[1].cancelToken, isNot(same(invocations[0].cancelToken)));

    final retriedItem = manager.items.single;
    expect(retriedItem.id, started.id);
    expect(retriedItem.url, started.url);
    expect(retriedItem.status, DownloadStatus.downloading);
    expect(retriedItem.receivedBytes, 0);
    expect(retriedItem.totalBytes, isNull);
    expect(retriedItem.bytesPerSecond, 0.0);
    expect(retriedItem.savedPath, isNull);
    expect(retriedItem.savedUri, isNull);
    expect(retriedItem.error, isNull);
    expect(retriedItem.finishedAt, isNull);

    final allocatedRetryName = await invocations[1].allocateName('other.bin');
    expect(allocatedRetryName, 'custom-retry.zip');

    final tempFile = File.fromUri(tempDir.uri.resolve('retry.tmp'));
    await tempFile.writeAsString('ok');
    invocations[1].completer.complete(
      DownloadResult(
        file: tempFile,
        fileName: allocatedRetryName,
        bytes: 2,
      ),
    );

    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.completed,
    );
    expect(manager.items.single.id, started.id);
    expect(manager.items.single.savedPath, 'Download/Gannet/custom-retry.zip');
    expect(manager.items.single.savedUri, 'content://media/test/custom-retry.zip');

    manager.dispose();
  });

  test('retry after cancellation reruns and while downloading or completed does nothing', () async {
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

    final active = manager.start(Uri.parse('https://example.com/active.bin'));
    final cancelled = manager.start(Uri.parse('https://example.com/cancel.bin'));
    final completed = manager.start(Uri.parse('https://example.com/done.bin'));

    invocations[1].completer.completeError(const DownloadCancelledException());
    final doneFile = File.fromUri(tempDir.uri.resolve('done_retry.tmp'));
    await doneFile.writeAsString('done');
    invocations[2].completer.complete(
      DownloadResult(file: doneFile, fileName: 'done.bin', bytes: 4),
    );

    await _waitUntil(
      manager,
      () =>
          manager.items[1].status == DownloadStatus.cancelled &&
          manager.items[2].status == DownloadStatus.completed,
    );

    var notifications = 0;
    manager.addListener(() => notifications++);

    manager.retry(active.id);
    manager.retry(completed.id);
    manager.retry('unknown-id');
    expect(invocations, hasLength(3));
    expect(notifications, 0);

    manager.retry(cancelled.id);
    expect(invocations, hasLength(4));
    expect(notifications, 1);
    expect(manager.items[1].id, cancelled.id);
    expect(manager.items[1].status, DownloadStatus.downloading);

    manager.dispose();
  });

  test('remove failed removes item and notifies', () async {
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

    final item = manager.start(Uri.parse('https://example.com/fail.zip'));
    invocations.single.completer.completeError(const DownloadException('boom'));
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.failed,
    );

    var notifications = 0;
    manager.addListener(() => notifications++);

    manager.remove(item.id);

    expect(manager.items, isEmpty);
    expect(notifications, 1);

    manager.dispose();
  });

  test('remove active cancels token, removes item, and ignores late callbacks', () async {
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

    final item = manager.start(Uri.parse('https://example.com/active.zip'));
    var notifications = 0;
    manager.addListener(() => notifications++);

    manager.remove(item.id);

    expect(invocations.single.cancelToken!.isCancelled, isTrue);
    expect(manager.items, isEmpty);
    expect(notifications, 1);

    manager.cancel(item.id);
    manager.retry(item.id);
    invocations.single.onProgress!(
      DownloadProgress(receivedBytes: 50, totalBytes: 100, bytesPerSecond: 10),
    );
    invocations.single.completer.completeError(const DownloadCancelledException());
    await Future<void>.microtask(() {});

    expect(manager.items, isEmpty);
    expect(notifications, 1);

    manager.dispose();
  });

  test('remove unknown id is a no-op without notifying', () {
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
        resume,
      }) =>
          Completer<DownloadResult>().future,
    );

    var notifications = 0;
    manager.addListener(() => notifications++);

    manager.remove('does-not-exist');
    expect(notifications, 0);
    expect(manager.items, isEmpty);

    manager.dispose();
  });

  test('openSavedFile delegates uri to store', () async {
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

    final item = manager.start(Uri.parse('https://example.com/manual.pdf'));
    final tempFile = File.fromUri(tempDir.uri.resolve('manual.tmp'));
    await tempFile.writeAsString('pdf');
    invocations.single.completer.complete(
      DownloadResult(file: tempFile, fileName: 'manual.pdf', bytes: 3),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.completed,
    );

    await manager.openSavedFile(item.id);

    expect(fakeStore.openCalls, hasLength(1));
    expect(fakeStore.openCalls.single.uri, 'content://media/test/manual.pdf');
    expect(fakeStore.openCalls.single.mimeType, isNull);

    manager.dispose();
  });

  test('shareSavedFile delegates uri to store', () async {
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

    final item = manager.start(Uri.parse('https://example.com/clip.mp4'));
    final tempFile = File.fromUri(tempDir.uri.resolve('clip.tmp'));
    await tempFile.writeAsString('mp4');
    invocations.single.completer.complete(
      DownloadResult(file: tempFile, fileName: 'clip.mp4', bytes: 3),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.completed,
    );

    await manager.shareSavedFile(item.id);

    expect(fakeStore.shareFileCalls, hasLength(1));
    expect(
      fakeStore.shareFileCalls.single.uri,
      'content://media/test/clip.mp4',
    );
    expect(fakeStore.shareFileCalls.single.mimeType, isNull);

    manager.dispose();
  });

  test('openSavedFile with null uri throws DownloadStorageException', () async {
    fakeStore.onSave = ({
      required file,
      required fileName,
      mimeType,
    }) async {
      return SavedFile(path: 'Download/Gannet/$fileName');
    };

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

    final item = manager.start(Uri.parse('https://example.com/no-uri.bin'));
    final tempFile = File.fromUri(tempDir.uri.resolve('no_uri.tmp'));
    await tempFile.writeAsString('bin');
    invocations.single.completer.complete(
      DownloadResult(file: tempFile, fileName: 'no-uri.bin', bytes: 3),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.completed,
    );

    expect(manager.items.single.savedUri, isNull);
    await expectLater(
      manager.openSavedFile(item.id),
      throwsA(isA<DownloadStorageException>()),
    );
    await expectLater(
      manager.shareSavedFile(item.id),
      throwsA(isA<DownloadStorageException>()),
    );
    expect(fakeStore.openCalls, isEmpty);
    expect(fakeStore.shareFileCalls, isEmpty);

    manager.dispose();
  });

  test('openSavedFile with unknown id throws DownloadStorageException', () async {
    final manager = DownloadManager(
      store: fakeStore,
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
        resume,
      }) =>
          Completer<DownloadResult>().future,
    );

    await expectLater(
      manager.openSavedFile('unknown-id'),
      throwsA(isA<DownloadStorageException>()),
    );
    await expectLater(
      manager.shareSavedFile('unknown-id'),
      throwsA(isA<DownloadStorageException>()),
    );

    manager.dispose();
  });

  test('pause sets token paused, preserves partial file and metadata, and resume completes', () async {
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

    final started = manager.start(Uri.parse('https://example.com/big.zip'));
    final partialFile = File('${tempDir.path}/big.zip');
    await partialFile.writeAsString('part1');

    manager.pause(started.id);
    expect(invocations[0].cancelToken!.isPaused, isTrue);
    expect(invocations[0].cancelToken!.isCancelled, isTrue);

    invocations[0].completer.completeError(
      DownloadPausedException(
        partialPath: partialFile.path,
        receivedBytes: 5,
        totalBytes: 12,
        etag: '"e1"',
        lastModified: 'Mon, 01 Jan 2026 00:00:00 GMT',
      ),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.paused,
    );

    final paused = manager.items.single;
    expect(paused.isActive, isFalse);
    expect(paused.isFinished, isFalse);
    expect(paused.partialPath, partialFile.path);
    expect(paused.receivedBytes, 5);
    expect(paused.totalBytes, 12);
    expect(paused.etag, '"e1"');
    expect(paused.lastModified, 'Mon, 01 Jan 2026 00:00:00 GMT');
    expect(paused.bytesPerSecond, 0.0);
    expect(await partialFile.exists(), isTrue);

    // clearFinished must ignore paused items.
    manager.clearFinished();
    expect(manager.items, hasLength(1));

    manager.resume(started.id);
    expect(invocations, hasLength(2));
    expect(manager.items.single.status, DownloadStatus.downloading);
    expect(invocations[1].resume, isNotNull);
    expect(invocations[1].resume!.partialPath, partialFile.path);
    expect(invocations[1].resume!.receivedBytes, 5);
    expect(invocations[1].resume!.etag, '"e1"');
    expect(invocations[1].resume!.lastModified, 'Mon, 01 Jan 2026 00:00:00 GMT');

    await partialFile.writeAsString('part1+part2!!');
    invocations[1].completer.complete(
      DownloadResult(
        file: partialFile,
        fileName: 'big.zip',
        bytes: 13,
      ),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.completed,
    );

    final completed = manager.items.single;
    expect(completed.partialPath, isNull);
    expect(completed.etag, isNull);
    expect(completed.lastModified, isNull);
    expect(completed.receivedBytes, 13);

    manager.dispose();
  });

  test('cancel on paused item deletes partial file and marks cancelled', () async {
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

    final item = manager.start(Uri.parse('https://example.com/part.bin'));
    final partialFile = File('${tempDir.path}/part.bin');
    await partialFile.writeAsString('partial');

    invocations.single.completer.completeError(
      DownloadPausedException(
        partialPath: partialFile.path,
        receivedBytes: 7,
        totalBytes: 20,
      ),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.paused,
    );

    manager.cancel(item.id);
    expect(manager.items.single.status, DownloadStatus.cancelled);
    expect(manager.items.single.partialPath, isNull);
    expect(await partialFile.exists(), isFalse);

    manager.dispose();
  });

  test('remove on paused item deletes partial file', () async {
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

    final item = manager.start(Uri.parse('https://example.com/remove_me.bin'));
    final partialFile = File('${tempDir.path}/remove_me.bin');
    await partialFile.writeAsString('partial');

    invocations.single.completer.completeError(
      DownloadPausedException(
        partialPath: partialFile.path,
        receivedBytes: 7,
      ),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.paused,
    );

    final removed = manager.remove(item.id);
    expect(removed, isNotNull);
    expect(manager.items, isEmpty);
    expect(await partialFile.exists(), isFalse);

    manager.dispose();
  });

  test('retry clears partial fields', () async {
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

    final item = manager.start(Uri.parse('https://example.com/retry_clear.bin'));
    final partialFile = File('${tempDir.path}/retry_clear.bin');
    await partialFile.writeAsString('partial');

    invocations[0].completer.completeError(
      DownloadPausedException(
        partialPath: partialFile.path,
        receivedBytes: 7,
        totalBytes: 20,
        etag: '"e1"',
      ),
    );
    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.paused,
    );

    // retry on paused is a no-op; cancel first, then retry.
    manager.retry(item.id);
    expect(invocations, hasLength(1));

    manager.cancel(item.id);
    manager.retry(item.id);
    expect(invocations, hasLength(2));
    expect(invocations[1].resume, isNull);
    final retried = manager.items.single;
    expect(retried.status, DownloadStatus.downloading);
    expect(retried.partialPath, isNull);
    expect(retried.etag, isNull);
    expect(retried.lastModified, isNull);
    expect(retried.receivedBytes, 0);

    manager.dispose();
  });

  test('restore keeps paused with metadata and _cleanupTempFiles keeps paused partial while deleting stray temp', () async {
    final stateDir = await Directory.systemTemp.createTemp('readm_mgr_restore_');
    addTearDown(() async {
      for (var attempt = 0; attempt < 5; attempt++) {
        if (!await stateDir.exists()) {
          return;
        }
        try {
          await stateDir.delete(recursive: true);
          return;
        } on FileSystemException {
          if (attempt == 4) {
            rethrow;
          }
          await Future<void>.delayed(const Duration(milliseconds: 50));
        }
      }
    });

    final pausedPartial = File('${tempDir.path}/keep_me.zip');
    await pausedPartial.writeAsString('kept-bytes');
    final strayFile = File('${tempDir.path}/stray_leftover.part');
    await strayFile.writeAsString('delete-me');

    final seedStore = StateStore(directoryProvider: () async => stateDir);
    await seedStore.updateDownloads(<StoredDownload>[
      StoredDownload(
        id: 'download-1',
        url: 'https://example.com/keep_me.zip',
        fileName: 'keep_me.zip',
        category: 'Programs',
        status: 'paused',
        receivedBytes: 10,
        totalBytes: 100,
        partialPath: pausedPartial.path,
        etag: '"etag-keep"',
        lastModified: 'Tue, 02 Jan 2026 00:00:00 GMT',
        startedAt: '2026-12-16T10:00:00.000Z',
      ),
      const StoredDownload(
        id: 'download-2',
        url: 'https://example.com/interrupted.bin',
        fileName: 'interrupted.bin',
        category: 'General',
        status: 'downloading',
        receivedBytes: 5,
        totalBytes: 50,
        startedAt: '2026-12-16T10:01:00.000Z',
      ),
    ]);

    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => stateDir),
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

    await manager.restore();

    expect(manager.items, hasLength(2));
    final restoredPaused = manager.items[0];
    expect(restoredPaused.status, DownloadStatus.paused);
    expect(restoredPaused.partialPath, pausedPartial.path);
    expect(restoredPaused.etag, '"etag-keep"');
    expect(restoredPaused.lastModified, 'Tue, 02 Jan 2026 00:00:00 GMT');
    expect(manager.items[1].status, DownloadStatus.failed);

    expect(await pausedPartial.exists(), isTrue);
    expect(await strayFile.exists(), isFalse);

    manager.resume(restoredPaused.id);
    expect(invocations, hasLength(1));
    expect(invocations.single.resume?.partialPath, pausedPartial.path);
    expect(invocations.single.resume?.receivedBytes, 10);
    expect(invocations.single.resume?.etag, '"etag-keep"');

    await manager.flushSave();
    manager.dispose();
  });

  test('cap 2 with 4 starts queues extras and pumps in FIFO order on completion', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      maxConcurrent: 2,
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

    final first = manager.start(Uri.parse('https://example.com/1.zip'));
    final second = manager.start(Uri.parse('https://example.com/2.zip'));
    final third = manager.start(Uri.parse('https://example.com/3.zip'));
    final fourth = manager.start(Uri.parse('https://example.com/4.zip'));

    expect(first.status, DownloadStatus.downloading);
    expect(second.status, DownloadStatus.downloading);
    expect(third.status, DownloadStatus.queued);
    expect(fourth.status, DownloadStatus.queued);
    expect(third.isActive, isFalse);
    expect(third.isFinished, isFalse);
    expect(invocations, hasLength(2));

    final file1 = File('${tempDir.path}/1.tmp');
    await file1.writeAsString('one');
    invocations[0].completer.complete(
      DownloadResult(file: file1, fileName: '1.zip', bytes: 3),
    );

    await _waitUntil(
      manager,
      () => manager.items[0].status == DownloadStatus.completed,
    );

    expect(invocations, hasLength(3));
    expect(invocations[2].uri.toString(), 'https://example.com/3.zip');
    expect(manager.items[2].status, DownloadStatus.downloading);
    expect(manager.items[3].status, DownloadStatus.queued);

    final file2 = File('${tempDir.path}/2.tmp');
    await file2.writeAsString('two');
    invocations[1].completer.complete(
      DownloadResult(file: file2, fileName: '2.zip', bytes: 3),
    );
    await _waitUntil(
      manager,
      () => manager.items[1].status == DownloadStatus.completed,
    );

    expect(invocations, hasLength(4));
    expect(invocations[3].uri.toString(), 'https://example.com/4.zip');
    expect(manager.items[3].status, DownloadStatus.downloading);

    manager.dispose();
  });

  test('cancel on queued marks cancelled with finishedAt and cancelling active starts next queued', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      maxConcurrent: 1,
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

    final first = manager.start(Uri.parse('https://example.com/1.zip'));
    final second = manager.start(Uri.parse('https://example.com/2.zip'));
    final third = manager.start(Uri.parse('https://example.com/3.zip'));

    expect(invocations, hasLength(1));
    expect(manager.items[1].status, DownloadStatus.queued);
    expect(manager.items[2].status, DownloadStatus.queued);

    // Pause on queued is a no-op.
    manager.pause(second.id);
    expect(manager.items[1].status, DownloadStatus.queued);

    // Cancel queued item -> cancelled, finishedAt set, no partial, third still queued.
    manager.cancel(second.id);
    expect(manager.items[1].status, DownloadStatus.cancelled);
    expect(manager.items[1].finishedAt, isNotNull);
    expect(manager.items[1].partialPath, isNull);
    expect(manager.items[2].status, DownloadStatus.queued);
    expect(invocations, hasLength(1));

    // Cancel active item -> once it finishes cancelling, third starts.
    manager.cancel(first.id);
    invocations[0].completer.completeError(const DownloadCancelledException());
    await _waitUntil(
      manager,
      () => manager.items[0].status == DownloadStatus.cancelled,
    );

    expect(invocations, hasLength(2));
    expect(invocations[1].uri.toString(), 'https://example.com/3.zip');
    expect(manager.items[2].status, DownloadStatus.downloading);
    expect(third.id, 'download-3');

    manager.dispose();
  });

  test('retry under cap queues then runs when slot frees', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      maxConcurrent: 1,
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

    final first = manager.start(Uri.parse('https://example.com/first.zip'));
    final second = manager.start(Uri.parse('https://example.com/second.zip'));

    invocations[0].completer.completeError(const DownloadException('HTTP 500'));
    await _waitUntil(
      manager,
      () =>
          manager.items[0].status == DownloadStatus.failed &&
          manager.items[1].status == DownloadStatus.downloading,
    );

    manager.retry(first.id);
    expect(manager.items[0].status, DownloadStatus.queued);
    expect(invocations, hasLength(2));

    final file2 = File('${tempDir.path}/second.tmp');
    await file2.writeAsString('ok');
    invocations[1].completer.complete(
      DownloadResult(file: file2, fileName: 'second.zip', bytes: 2),
    );
    await _waitUntil(
      manager,
      () => manager.items[1].status == DownloadStatus.completed,
    );

    expect(invocations, hasLength(3));
    expect(invocations[2].uri.toString(), 'https://example.com/first.zip');
    expect(manager.items[0].status, DownloadStatus.downloading);
    expect(second.id, 'download-2');

    manager.dispose();
  });

  test('resume under cap queues keeping partial metadata then runs with resume info', () async {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      maxConcurrent: 1,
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

    final first = manager.start(Uri.parse('https://example.com/first.zip'));
    final second = manager.start(Uri.parse('https://example.com/second.zip'));

    final partial = File('${tempDir.path}/first.zip');
    await partial.writeAsString('partial');
    manager.pause(first.id);
    invocations[0].completer.completeError(
      DownloadPausedException(
        partialPath: partial.path,
        receivedBytes: 7,
        totalBytes: 20,
        etag: '"e-resume"',
        lastModified: 'Mon, 01 Jan 2026 00:00:00 GMT',
      ),
    );
    await _waitUntil(
      manager,
      () =>
          manager.items[0].status == DownloadStatus.paused &&
          manager.items[1].status == DownloadStatus.downloading,
    );

    manager.resume(first.id);
    expect(manager.items[0].status, DownloadStatus.queued);
    expect(manager.items[0].partialPath, partial.path);
    expect(invocations, hasLength(2));

    final file2 = File('${tempDir.path}/second.tmp');
    await file2.writeAsString('ok');
    invocations[1].completer.complete(
      DownloadResult(file: file2, fileName: 'second.zip', bytes: 2),
    );
    await _waitUntil(
      manager,
      () => manager.items[1].status == DownloadStatus.completed,
    );

    expect(invocations, hasLength(3));
    expect(manager.items[0].status, DownloadStatus.downloading);
    expect(invocations[2].resume, isNotNull);
    expect(invocations[2].resume!.partialPath, partial.path);
    expect(invocations[2].resume!.receivedBytes, 7);
    expect(invocations[2].resume!.etag, '"e-resume"');
    expect(second.id, 'download-2');

    manager.dispose();
  });

  test('setMaxConcurrent clamps <=0 to 1, pumps on increase, and null removes cap', () {
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      maxConcurrent: 0,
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

    expect(manager.maxConcurrent, 1);

    manager.start(Uri.parse('https://example.com/1.zip'));
    manager.start(Uri.parse('https://example.com/2.zip'));
    manager.start(Uri.parse('https://example.com/3.zip'));
    manager.start(Uri.parse('https://example.com/4.zip'));

    expect(invocations, hasLength(1));

    manager.setMaxConcurrent(-5);
    expect(manager.maxConcurrent, 1);
    expect(invocations, hasLength(1));

    manager.setMaxConcurrent(2);
    expect(manager.maxConcurrent, 2);
    expect(invocations, hasLength(2));
    expect(manager.items[1].status, DownloadStatus.downloading);
    expect(manager.items[2].status, DownloadStatus.queued);

    manager.setMaxConcurrent(null);
    expect(manager.maxConcurrent, isNull);
    expect(invocations, hasLength(4));
    expect(manager.items[2].status, DownloadStatus.downloading);
    expect(manager.items[3].status, DownloadStatus.downloading);

    manager.dispose();
  });

  test('queued persistence round-trip, restore pumps respecting cap, remove/clearFinished/enforceDownloadCap', () async {
    final stateDir = await Directory.systemTemp.createTemp('readm_mgr_queue_');
    addTearDown(() async {
      if (await stateDir.exists()) {
        await stateDir.delete(recursive: true);
      }
    });

    final invocationsA = <_RunnerInvocation>[];
    final managerA = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => stateDir),
      maxConcurrent: 1,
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
        invocationsA.add(call);
        return call.completer.future;
      },
    );

    final active = managerA.start(Uri.parse('https://example.com/active.zip'));
    final queued1 = managerA.start(Uri.parse('https://example.com/q1.zip'));
    final queued2 = managerA.start(Uri.parse('https://example.com/q2.zip'));
    final queued3 = managerA.start(Uri.parse('https://example.com/q3.zip'));

    // clearFinished ignores queued.
    managerA.clearFinished();
    expect(managerA.items, hasLength(4));

    // remove(queued) removes entry without starting another.
    final removedQ2 = managerA.remove(queued2.id);
    expect(removedQ2, isNotNull);
    expect(removedQ2!.item.status, DownloadStatus.queued);
    expect(managerA.items.map((e) => e.id).toList(), <String>[
      active.id,
      queued1.id,
      queued3.id,
    ]);

    await managerA.flushSave();
    managerA.dispose();

    // Verify 'queued' persisted in StateStore JSON.
    final rawStore = StateStore(directoryProvider: () async => stateDir);
    final rawLoaded = await rawStore.load();
    expect(rawLoaded.downloads[1].status, 'queued');
    expect(rawLoaded.downloads[2].status, 'queued');

    // Restore under cap 1 -> interrupted active fails, q1 starts downloading, q3 stays queued.
    final invocationsB = <_RunnerInvocation>[];
    final managerB = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => stateDir),
      maxConcurrent: 1,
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
        invocationsB.add(call);
        return call.completer.future;
      },
    );

    await managerB.restore();
    expect(managerB.items, hasLength(3));
    expect(managerB.items[0].status, DownloadStatus.failed);
    expect(managerB.items[1].status, DownloadStatus.downloading);
    expect(managerB.items[1].error, isNull);
    expect(managerB.items[2].status, DownloadStatus.queued);
    expect(managerB.items[2].error, isNull);
    expect(invocationsB, hasLength(1));
    expect(invocationsB.single.uri.toString(), 'https://example.com/q1.zip');
    managerB.dispose();

    // enforceDownloadCap preserves queued entries.
    final mixed = <StoredDownload>[
      ...List<StoredDownload>.generate(
        500,
        (index) => StoredDownload(
          id: 'fin-$index',
          url: 'https://example.com/$index.bin',
          fileName: '$index.bin',
          category: 'General',
          status: 'completed',
          finishedAt: DateTime.utc(2026, 1, 1)
              .add(Duration(minutes: index))
              .toIso8601String(),
        ),
      ),
      const StoredDownload(
        id: 'queued-keep',
        url: 'https://example.com/keep.bin',
        fileName: 'keep.bin',
        category: 'General',
        status: 'queued',
        startedAt: '2025-01-01T00:00:00.000Z',
      ),
    ];
    final capped = enforceDownloadCap(mixed);
    expect(capped, hasLength(500));
    expect(capped.any((d) => d.id == 'queued-keep'), isTrue);
    expect(capped.any((d) => d.id == 'fin-0'), isFalse);
  });
}
