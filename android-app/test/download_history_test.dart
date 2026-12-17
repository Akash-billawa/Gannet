import 'dart:async';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/data/state_store.dart';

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
  late Directory stateDir;
  late Directory tempDir;
  late _FakeDownloadStore fakeStore;

  setUp(() async {
    stateDir = await Directory.systemTemp.createTemp('readm_history_state_');
    tempDir = await Directory.systemTemp.createTemp('readm_history_temp_');
    fakeStore = _FakeDownloadStore(tempDir);
  });

  tearDown(() async {
    if (await stateDir.exists()) {
      await stateDir.delete(recursive: true);
    }
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  test('restoreRoundTrip preserves finished statuses and advances nextId', () async {
    final dir = stateDir;
    final invocationsA = <_RunnerInvocation>[];
    final storeA = StateStore(directoryProvider: () async => dir);
    final managerA = DownloadManager(
      store: fakeStore,
      stateStore: storeA,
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
        );
        invocationsA.add(call);
        return call.completer.future;
      },
    );

    final item1 = managerA.start(Uri.parse('https://example.com/one.pdf'));
    final item2 = managerA.start(Uri.parse('https://example.com/two.bin'));
    final item3 = managerA.start(Uri.parse('https://example.com/three.zip'));

    final payload = File('${tempDir.path}/one.tmp');
    await payload.writeAsString('pdf');
    invocationsA[0].completer.complete(
      DownloadResult(file: payload, fileName: 'one.pdf', bytes: 3),
    );
    invocationsA[1].completer.completeError(const DownloadException('HTTP 503'));
    invocationsA[2].completer.completeError(const DownloadCancelledException());

    await _waitUntil(
      managerA,
      () =>
          managerA.items[0].status == DownloadStatus.completed &&
          managerA.items[1].status == DownloadStatus.failed &&
          managerA.items[2].status == DownloadStatus.cancelled,
    );
    await managerA.flushSave();
    managerA.dispose();

    final invocationsB = <_RunnerInvocation>[];
    final storeB = StateStore(directoryProvider: () async => dir);
    final managerB = DownloadManager(
      store: fakeStore,
      stateStore: storeB,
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
        );
        invocationsB.add(call);
        return call.completer.future;
      },
    );

    await managerB.restore();

    expect(managerB.items, hasLength(3));
    expect(managerB.items[0].id, item1.id);
    expect(managerB.items[0].url, item1.url);
    expect(managerB.items[0].status, DownloadStatus.completed);
    expect(managerB.items[0].savedPath, 'Download/Gannet/one.pdf');
    expect(managerB.items[0].savedUri, 'content://media/test/one.pdf');
    expect(managerB.items[0].finishedAt, isNotNull);

    expect(managerB.items[1].id, item2.id);
    expect(managerB.items[1].url, item2.url);
    expect(managerB.items[1].status, DownloadStatus.failed);
    expect(managerB.items[1].error, 'HTTP 503');

    expect(managerB.items[2].id, item3.id);
    expect(managerB.items[2].url, item3.url);
    expect(managerB.items[2].status, DownloadStatus.cancelled);

    final nextItem = managerB.start(Uri.parse('https://example.com/four.txt'));
    expect(nextItem.id, 'download-4');

    await managerB.flushSave();
    managerB.dispose();
  });

  test('interrupted active downloads fail on restore, stray temp files are deleted, and retry completes', () async {
    final dir = stateDir;
    final seedStore = StateStore(directoryProvider: () async => dir);
    await seedStore.updateDownloads(const <StoredDownload>[
      StoredDownload(
        id: 'download-1',
        url: 'https://example.com/part.zip',
        fileName: 'part.zip',
        category: 'Programs',
        status: 'downloading',
        receivedBytes: 256,
        totalBytes: 1024,
        startedAt: '2026-12-15T12:00:00.000Z',
      ),
      StoredDownload(
        id: 'download-2',
        url: 'https://example.com/saving.bin',
        fileName: 'saving.bin',
        category: 'General',
        status: 'saving',
        receivedBytes: 512,
        totalBytes: 512,
        startedAt: '2026-12-15T12:01:00.000Z',
      ),
    ]);

    final strayTemp = File('${tempDir.path}/stray.part');
    await strayTemp.writeAsString('leftover');

    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => dir),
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
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    await manager.restore();

    expect(manager.items, hasLength(2));
    expect(manager.items[0].status, DownloadStatus.failed);
    expect(
      manager.items[0].error,
      'Interrupted. The app was closed before this finished.',
    );
    expect(manager.items[1].status, DownloadStatus.failed);
    expect(
      manager.items[1].error,
      'Interrupted. The app was closed before this finished.',
    );
    expect(await strayTemp.exists(), isFalse);

    manager.retry('download-1');
    expect(invocations, hasLength(1));
    expect(invocations.single.uri.toString(), 'https://example.com/part.zip');

    final retryPayload = File('${tempDir.path}/retry_part.tmp');
    await retryPayload.writeAsString('complete');
    invocations.single.completer.complete(
      DownloadResult(file: retryPayload, fileName: 'part.zip', bytes: 8),
    );
    await _waitUntil(
      manager,
      () => manager.items[0].status == DownloadStatus.completed,
    );
    expect(manager.items[0].status, DownloadStatus.completed);

    await manager.flushSave();
    manager.dispose();
  });

  test('capOnRestore trims 505 completed downloads down to newest 500', () async {
    final dir = stateDir;
    final seeded = List<StoredDownload>.generate(505, (index) {
      final ts = DateTime.utc(2026, 1, 1).add(Duration(minutes: index));
      return StoredDownload(
        id: 'download-${index + 1}',
        url: 'https://example.com/${index + 1}.zip',
        fileName: '${index + 1}.zip',
        category: 'Programs',
        status: 'completed',
        savedPath: 'Download/Gannet/${index + 1}.zip',
        savedUri: 'content://media/test/${index + 1}.zip',
        startedAt: ts.toIso8601String(),
        finishedAt: ts.toIso8601String(),
      );
    });

    // Seed directly with 505 entries on disk to verify restore-time capping.
    final rawFile = File('${dir.path}/gannet_state.json');
    await rawFile.writeAsString(
      '{"version":1,"appearance":null,"downloads":[${seeded.map((d) => '{"id":"${d.id}","url":"${d.url}","fileName":"${d.fileName}","category":"${d.category}","status":"${d.status}","receivedBytes":0,"startedAt":"${d.startedAt}","finishedAt":"${d.finishedAt}"}').join(',')}]}',
    );

    final manager = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => dir),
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

    expect(manager.items, hasLength(500));
    expect(manager.items.any((item) => item.id == 'download-1'), isFalse);
    expect(manager.items.any((item) => item.id == 'download-505'), isTrue);

    await manager.flushSave();
    manager.dispose();
  });

  test('undoEntriesPersist supports removeFinishedEntries, remove, and restoreEntries with persistence', () async {
    final dir = stateDir;
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => dir),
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
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    final first = manager.start(Uri.parse('https://example.com/1.pdf'));
    final active = manager.start(Uri.parse('https://example.com/2.zip'));
    final third = manager.start(Uri.parse('https://example.com/3.mp3'));

    final file1 = File('${tempDir.path}/1.tmp');
    await file1.writeAsString('1');
    invocations[0].completer.complete(
      DownloadResult(file: file1, fileName: '1.pdf', bytes: 1),
    );
    invocations[2].completer.completeError(const DownloadException('boom'));

    await _waitUntil(
      manager,
      () =>
          manager.items[0].status == DownloadStatus.completed &&
          manager.items[2].status == DownloadStatus.failed,
    );

    final removedFinished = manager.removeFinishedEntries();
    expect(removedFinished, hasLength(2));
    expect(removedFinished.map((e) => e.index).toList(), <int>[0, 2]);
    expect(removedFinished.map((e) => e.item.id).toList(), <String>[
      first.id,
      third.id,
    ]);
    expect(manager.items.map((e) => e.id).toList(), <String>[active.id]);

    manager.restoreEntries(removedFinished);
    expect(manager.items.map((e) => e.id).toList(), <String>[
      first.id,
      active.id,
      third.id,
    ]);

    final removedActive = manager.remove(active.id);
    expect(removedActive, isNotNull);
    expect(removedActive!.index, 1);
    expect(removedActive.item.id, active.id);
    expect(manager.items.map((e) => e.id).toList(), <String>[
      first.id,
      third.id,
    ]);

    manager.restoreEntries(<({int index, DownloadItem item})>[removedActive]);
    expect(manager.items.map((e) => e.id).toList(), <String>[
      first.id,
      active.id,
      third.id,
    ]);
    expect(manager.remove('unknown'), isNull);

    await manager.flushSave();
    manager.dispose();

    final restoredManager = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => dir),
      download: (
        uri, {
        required allocateName,
        onProgress,
        cancelToken,
        resume,
      }) =>
          Completer<DownloadResult>().future,
    );
    await restoredManager.restore();

    expect(restoredManager.items.map((e) => e.id).toList(), <String>[
      first.id,
      active.id,
      third.id,
    ]);
    restoredManager.dispose();
  });

  test('statusChangeSavedImmediately persists failure without explicit flush', () async {
    final dir = stateDir;
    final invocations = <_RunnerInvocation>[];
    final manager = DownloadManager(
      store: fakeStore,
      stateStore: StateStore(directoryProvider: () async => dir),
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
        );
        invocations.add(call);
        return call.completer.future;
      },
    );

    manager.start(Uri.parse('https://example.com/fail.bin'));
    invocations.single.completer.completeError(const DownloadException('HTTP 502'));

    await _waitUntil(
      manager,
      () => manager.items.single.status == DownloadStatus.failed,
    );
    await Future<void>.delayed(const Duration(milliseconds: 100));

    final freshStore = StateStore(directoryProvider: () async => dir);
    final loaded = await freshStore.load();
    expect(loaded.downloads, hasLength(1));
    expect(loaded.downloads.single.status, 'failed');
    expect(loaded.downloads.single.error, 'HTTP 502');

    manager.dispose();
  });
}
