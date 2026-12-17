import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/data/state_store.dart';

void main() {
  late Directory tempDir;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_state_store_');
  });

  tearDown(() async {
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  test('roundTripAllStatuses persists and reloads every field and status', () async {
    final store1 = StateStore(directoryProvider: () async => tempDir);
    await store1.load();

    final entries = <StoredDownload>[
      const StoredDownload(
        id: 'download-1',
        url: 'https://example.com/a.zip',
        fileName: 'a.zip',
        category: 'Programs',
        status: 'downloading',
        receivedBytes: 512,
        totalBytes: 2048,
        startedAt: '2026-12-15T10:00:00.000Z',
      ),
      const StoredDownload(
        id: 'download-2',
        url: 'https://example.com/b.pdf',
        fileName: 'b.pdf',
        category: 'Documents',
        status: 'saving',
        receivedBytes: 4096,
        totalBytes: 4096,
        startedAt: '2026-12-15T10:01:00.000Z',
      ),
      const StoredDownload(
        id: 'download-3',
        url: 'https://example.com/c.mp3',
        fileName: 'c.mp3',
        category: 'Music',
        status: 'completed',
        receivedBytes: 8192,
        totalBytes: 8192,
        savedPath: 'Download/Gannet/c.mp3',
        savedUri: 'content://media/external/downloads/3',
        startedAt: '2026-12-15T10:02:00.000Z',
        finishedAt: '2026-12-15T10:03:00.000Z',
      ),
      const StoredDownload(
        id: 'download-4',
        url: 'https://example.com/d.mkv',
        fileName: 'd.mkv',
        category: 'Video',
        status: 'failed',
        receivedBytes: 128,
        totalBytes: 1024,
        error: 'HTTP 503',
        startedAt: '2026-12-15T10:04:00.000Z',
      ),
      const StoredDownload(
        id: 'download-5',
        url: 'https://example.com/e.7z',
        fileName: 'e.7z',
        category: 'Compressed',
        status: 'cancelled',
        receivedBytes: 64,
        totalBytes: 512,
        startedAt: '2026-12-15T10:05:00.000Z',
      ),
    ];

    await store1.updateAppearance('dark');
    await store1.updateDownloads(entries);

    final store2 = StateStore(directoryProvider: () async => tempDir);
    final loaded = await store2.load();

    expect(store2.isReadOnly, isFalse);
    expect(loaded.schemaVersion, 1);
    expect(loaded.appearance, 'dark');
    expect(loaded.downloads, hasLength(5));

    for (var i = 0; i < entries.length; i++) {
      final expected = entries[i];
      final actual = loaded.downloads[i];
      expect(actual.id, expected.id);
      expect(actual.url, expected.url);
      expect(actual.fileName, expected.fileName);
      expect(actual.category, expected.category);
      expect(actual.status, expected.status);
      expect(actual.receivedBytes, expected.receivedBytes);
      expect(actual.totalBytes, expected.totalBytes);
      expect(actual.savedPath, expected.savedPath);
      expect(actual.savedUri, expected.savedUri);
      expect(actual.error, expected.error);
      expect(actual.startedAt, expected.startedAt);
      expect(actual.finishedAt, expected.finishedAt);
    }
  });

  test('missingFileEmpty returns empty v1 state and is not readOnly', () async {
    final store = StateStore(directoryProvider: () async => tempDir);
    final loaded = await store.load();

    expect(loaded.schemaVersion, 1);
    expect(loaded.appearance, isNull);
    expect(loaded.downloads, isEmpty);
    expect(store.isReadOnly, isFalse);
  });

  test('corruptRenamed quarantines corrupt file with timestamp and returns empty state', () async {
    final stateFile = File('${tempDir.path}/gannet_state.json');
    await stateFile.writeAsString('{not json');

    final store = StateStore(
      directoryProvider: () async => tempDir,
      clock: () => DateTime(2026, 12, 15, 17, 5, 9),
    );
    final loaded = await store.load();

    expect(loaded.schemaVersion, 1);
    expect(loaded.appearance, isNull);
    expect(loaded.downloads, isEmpty);
    expect(store.isReadOnly, isFalse);
    expect(await stateFile.exists(), isFalse);

    final names = tempDir
        .listSync()
        .whereType<File>()
        .map((file) => file.uri.pathSegments.last)
        .toList();
    expect(
      names.any((name) => RegExp(r'^gannet_state\.corrupt-\d{14}\.json$').hasMatch(name)),
      isTrue,
    );
    expect(names, contains('gannet_state.corrupt-20261215170509.json'));
  });

  test('futureVersionUntouched sets readOnly and never overwrites file', () async {
    final stateFile = File('${tempDir.path}/gannet_state.json');
    const rawFuture = '{"version":99,"appearance":"dark","downloads":[{"id":"download-1","url":"https://example.com/a.zip","fileName":"a.zip","category":"Programs","status":"completed"}]}';
    await stateFile.writeAsString(rawFuture);

    final store = StateStore(directoryProvider: () async => tempDir);
    final loaded = await store.load();

    expect(loaded.downloads, isEmpty);
    expect(loaded.appearance, isNull);
    expect(store.isReadOnly, isTrue);

    await store.updateDownloads(const <StoredDownload>[
      StoredDownload(
        id: 'download-2',
        url: 'https://example.com/b.zip',
        fileName: 'b.zip',
        category: 'Programs',
        status: 'completed',
      ),
    ]);
    final saved = await store.save();

    expect(saved, isFalse);
    expect(await stateFile.readAsString(), rawFuture);
  });

  test('readOnly future schema ignores updateDismissedVersion writes and preserves file', () async {
    final stateFile = File('${tempDir.path}/gannet_state.json');
    const rawFuture = '{"version":99,"appearance":"dark","updateDismissedVersion":null,"downloads":[]}';
    await stateFile.writeAsString(rawFuture);

    final store = StateStore(directoryProvider: () async => tempDir);
    await store.load();
    expect(store.isReadOnly, isTrue);

    await expectLater(store.updateUpdateDismissedVersion('9.9.9'), completes);
    expect(await store.save(), isFalse);
    expect(store.current.updateDismissedVersion, isNull);
    expect(await stateFile.readAsString(), rawFuture);
  });

  test('crashSafetyFailedRename preserves previous state and cleans tmp file', () async {
    final store1 = StateStore(directoryProvider: () async => tempDir);
    await store1.updateAppearance('light');
    await store1.updateDownloads(const <StoredDownload>[
      StoredDownload(
        id: 'download-1',
        url: 'https://example.com/original.zip',
        fileName: 'original.zip',
        category: 'Programs',
        status: 'completed',
      ),
    ]);

    final failingStore = StateStore(
      directoryProvider: () async => tempDir,
      renameFile: (File from, File to) async {
        throw const FileSystemException('simulated rename failure');
      },
    );
    await failingStore.load();
    await failingStore.updateDownloads(const <StoredDownload>[
      StoredDownload(
        id: 'download-2',
        url: 'https://example.com/replacement.zip',
        fileName: 'replacement.zip',
        category: 'Programs',
        status: 'failed',
      ),
    ]);
    final saveResult = await failingStore.save();
    expect(saveResult, isFalse);
    expect(await File('${tempDir.path}/gannet_state.json.tmp').exists(), isFalse);

    final verifyStore = StateStore(directoryProvider: () async => tempDir);
    final verified = await verifyStore.load();
    expect(verified.appearance, 'light');
    expect(verified.downloads, hasLength(1));
    expect(verified.downloads.single.id, 'download-1');
    expect(verified.downloads.single.url, 'https://example.com/original.zip');
  });

  test('enforceDownloadCap drops oldest finished items without mutating input and preserves active items', () {
    final finished502 = List<StoredDownload>.generate(502, (index) {
      final ts = DateTime.utc(2026, 1, 1).add(Duration(minutes: index));
      return StoredDownload(
        id: 'download-${index + 1}',
        url: 'https://example.com/${index + 1}.bin',
        fileName: '${index + 1}.bin',
        category: 'General',
        status: 'completed',
        startedAt: ts.toIso8601String(),
      );
    });

    final cappedFinished = enforceDownloadCap(finished502);
    expect(finished502, hasLength(502));
    expect(cappedFinished, hasLength(500));
    expect(cappedFinished.any((d) => d.id == 'download-1'), isFalse);
    expect(cappedFinished.any((d) => d.id == 'download-2'), isFalse);
    expect(cappedFinished.first.id, 'download-3');
    expect(cappedFinished.last.id, 'download-502');

    final mixed = <StoredDownload>[
      ...List<StoredDownload>.generate(499, (index) {
        final ts = DateTime.utc(2026, 1, 1).add(Duration(minutes: index));
        return StoredDownload(
          id: 'fin-${index + 1}',
          url: 'https://example.com/fin-${index + 1}.bin',
          fileName: 'fin-${index + 1}.bin',
          category: 'General',
          status: 'completed',
          finishedAt: ts.toIso8601String(),
        );
      }),
      const StoredDownload(
        id: 'active-1',
        url: 'https://example.com/active-1.bin',
        fileName: 'active-1.bin',
        category: 'General',
        status: 'downloading',
        startedAt: '2025-01-01T00:00:00.000Z',
      ),
      const StoredDownload(
        id: 'active-2',
        url: 'https://example.com/active-2.bin',
        fileName: 'active-2.bin',
        category: 'General',
        status: 'saving',
        startedAt: '2025-01-01T00:01:00.000Z',
      ),
    ];

    final cappedMixed = enforceDownloadCap(mixed);
    expect(cappedMixed, hasLength(500));
    expect(cappedMixed.any((d) => d.id == 'active-1'), isTrue);
    expect(cappedMixed.any((d) => d.id == 'active-2'), isTrue);
    expect(cappedMixed.any((d) => d.id == 'fin-1'), isFalse);
    expect(cappedMixed.any((d) => d.id == 'fin-2'), isTrue);
  });

  test('StoredDownload.fromJson tolerates missing optional fields', () {
    final decoded = jsonDecode('{"id":"d1"}') as Map<String, dynamic>;
    final item = StoredDownload.fromJson(decoded);
    expect(item.id, 'd1');
    expect(item.url, '');
    expect(item.fileName, '');
    expect(item.category, '');
    expect(item.status, '');
    expect(item.receivedBytes, 0);
    expect(item.totalBytes, isNull);
    expect(item.savedPath, isNull);
    expect(item.savedUri, isNull);
    expect(item.error, isNull);
    expect(item.startedAt, isNull);
    expect(item.finishedAt, isNull);
    expect(item.partialPath, isNull);
    expect(item.etag, isNull);
    expect(item.lastModified, isNull);
  });

  test('roundTrips paused status with partial metadata and preserves paused in cap', () async {
    final store1 = StateStore(directoryProvider: () async => tempDir);
    await store1.load();
    await store1.updateDownloads(const <StoredDownload>[
      StoredDownload(
        id: 'download-paused',
        url: 'https://example.com/paused.zip',
        fileName: 'paused.zip',
        category: 'Programs',
        status: 'paused',
        receivedBytes: 512,
        totalBytes: 2048,
        partialPath: '/tmp/paused.zip',
        etag: '"abc-123"',
        lastModified: 'Wed, 21 Oct 2015 07:28:00 GMT',
        startedAt: '2026-12-16T10:00:00.000Z',
      ),
    ]);

    final store2 = StateStore(directoryProvider: () async => tempDir);
    final loaded = await store2.load();
    expect(loaded.downloads, hasLength(1));
    final d = loaded.downloads.single;
    expect(d.status, 'paused');
    expect(d.partialPath, '/tmp/paused.zip');
    expect(d.etag, '"abc-123"');
    expect(d.lastModified, 'Wed, 21 Oct 2015 07:28:00 GMT');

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
      d,
    ];
    final capped = enforceDownloadCap(mixed);
    expect(capped, hasLength(500));
    expect(capped.any((e) => e.id == 'download-paused'), isTrue);
    expect(capped.any((e) => e.id == 'fin-0'), isFalse);
  });

  test('roundTrips updateDismissedVersion and preserves it across appearance and download updates', () async {
    final store1 = StateStore(directoryProvider: () async => tempDir);
    final initial = await store1.load();
    expect(initial.updateDismissedVersion, isNull);

    await store1.updateUpdateDismissedVersion('1.0.1');
    await store1.updateAppearance('dark');
    await store1.updateDownloads(const <StoredDownload>[
      StoredDownload(
        id: 'download-1',
        url: 'https://example.com/a.zip',
        fileName: 'a.zip',
        category: 'Programs',
        status: 'completed',
      ),
    ]);

    final store2 = StateStore(directoryProvider: () async => tempDir);
    final loaded = await store2.load();
    expect(loaded.updateDismissedVersion, '1.0.1');
    expect(loaded.appearance, 'dark');
    expect(loaded.downloads, hasLength(1));
  });

  test('quarantines state file when updateDismissedVersion is non-string', () async {
    final stateFile = File('${tempDir.path}/gannet_state.json');
    await stateFile.writeAsString(
      '{"version":1,"appearance":"dark","updateDismissedVersion":123,"downloads":[]}',
    );

    final store = StateStore(
      directoryProvider: () async => tempDir,
      clock: () => DateTime(2026, 12, 16, 9, 8, 7),
    );
    final loaded = await store.load();

    expect(loaded.schemaVersion, 1);
    expect(loaded.appearance, isNull);
    expect(loaded.updateDismissedVersion, isNull);
    expect(loaded.downloads, isEmpty);
    expect(store.isReadOnly, isFalse);
    expect(await stateFile.exists(), isFalse);

    final names = tempDir
        .listSync()
        .whereType<File>()
        .map((file) => file.uri.pathSegments.last)
        .toList();
    expect(names, contains('gannet_state.corrupt-20261216090807.json'));
  });
}
