import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:path/path.dart' as p;
import 'package:readm/src/data/download_store.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  const channel = MethodChannel('com.gannet.downloader/storage');
  late Directory tempDir;
  late PlatformDownloadStore store;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_download_store_');
    store = PlatformDownloadStore(
      temporaryDirectoryProvider: () async => tempDir,
    );
  });

  tearDown(() async {
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  test(
    'saveToDownloads invokes saveToDownloads with sanitized fileName and MIME type and returns platform path',
    () async {
      final sourceFile = File(p.join(tempDir.path, 'payload.tmp'));
      await sourceFile.writeAsBytes(<int>[1, 2, 3, 4]);

      final recordedCalls = <MethodCall>[];
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(channel, (MethodCall call) async {
        recordedCalls.add(call);
        return 'Download/Gannet/myreport.pdf';
      });

      final saved = await store.saveToDownloads(
        file: sourceFile,
        fileName: '../nested/my:report?.pdf',
        mimeType: 'application/pdf',
      );

      expect(saved.path, 'Download/Gannet/myreport.pdf');
      expect(saved.uri, isNull);
      expect(recordedCalls, hasLength(1));
      expect(recordedCalls.single.method, 'saveToDownloads');
      expect(recordedCalls.single.arguments, <String, dynamic>{
        'tempPath': sourceFile.path,
        'fileName': 'myreport.pdf',
        'mimeType': 'application/pdf',
      });
      expect(await sourceFile.exists(), isTrue);
    },
  );

  test('saveToDownloads defaults MIME type to application/octet-stream', () async {
    final sourceFile = File(p.join(tempDir.path, 'archive.tmp'));
    await sourceFile.writeAsString('data');

    Map<Object?, Object?>? capturedArgs;
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      capturedArgs = call.arguments as Map<Object?, Object?>?;
      return 'Download/Gannet/archive.bin';
    });

    final saved = await store.saveToDownloads(
      file: sourceFile,
      fileName: 'archive.bin',
    );

    expect(saved.path, 'Download/Gannet/archive.bin');
    expect(saved.uri, isNull);
    expect(capturedArgs, <String, dynamic>{
      'tempPath': sourceFile.path,
      'fileName': 'archive.bin',
      'mimeType': 'application/octet-stream',
    });
  });

  test('saveToDownloads parses map result with path and optional uri', () async {
    final sourceFile = File(p.join(tempDir.path, 'map_res.tmp'));
    await sourceFile.writeAsString('data');

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      return <String, dynamic>{
        'path': 'Download/Gannet/video.mp4',
        'uri': 'content://media/external/downloads/42',
      };
    });

    final savedWithUri = await store.saveToDownloads(
      file: sourceFile,
      fileName: 'video.mp4',
      mimeType: 'video/mp4',
    );
    expect(savedWithUri.path, 'Download/Gannet/video.mp4');
    expect(savedWithUri.uri, 'content://media/external/downloads/42');

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      return <String, dynamic>{
        'path': 'Download/Gannet/doc.pdf',
      };
    });

    final savedWithoutUri = await store.saveToDownloads(
      file: sourceFile,
      fileName: 'doc.pdf',
    );
    expect(savedWithoutUri.path, 'Download/Gannet/doc.pdf');
    expect(savedWithoutUri.uri, isNull);
  });

  test('saveToDownloads throws DownloadStorageException on null or empty platform result', () async {
    final sourceFile = File(p.join(tempDir.path, 'empty_res.tmp'));
    await sourceFile.writeAsString('data');

    for (final mockResult in <Object?>[
      null,
      '',
      '   ',
      <String, dynamic>{},
      <String, dynamic>{'path': ''},
      <String, dynamic>{'path': '   '},
      123,
    ]) {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(channel, (MethodCall call) async {
        return mockResult;
      });

      await expectLater(
        store.saveToDownloads(
          file: sourceFile,
          fileName: 'sample.txt',
        ),
        throwsA(isA<DownloadStorageException>()),
      );
    }
  });

  test('saveToDownloads wraps PlatformException in DownloadStorageException', () async {
    final sourceFile = File(p.join(tempDir.path, 'platform_err.tmp'));
    await sourceFile.writeAsString('data');

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      throw PlatformException(
        code: 'save_failed',
        message: 'Insufficient storage space',
      );
    });

    await expectLater(
      store.saveToDownloads(
        file: sourceFile,
        fileName: 'video.mp4',
        mimeType: 'video/mp4',
      ),
      throwsA(
        isA<DownloadStorageException>().having(
          (e) => e.message,
          'message',
          'Insufficient storage space',
        ),
      ),
    );
  });

  test('saveToDownloads throws DownloadStorageException before channel call when source file is missing', () async {
    final missingFile = File(p.join(tempDir.path, 'does_not_exist.bin'));
    var channelCalls = 0;

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      channelCalls += 1;
      return 'Download/Gannet/does_not_exist.bin';
    });

    await expectLater(
      store.saveToDownloads(
        file: missingFile,
        fileName: 'does_not_exist.bin',
      ),
      throwsA(isA<DownloadStorageException>()),
    );
    expect(channelCalls, 0);
  });

  test('saveToDownloads wraps MissingPluginException in DownloadStorageException', () async {
    final sourceFile = File(p.join(tempDir.path, 'missing_plugin.tmp'));
    await sourceFile.writeAsString('data');

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);

    await expectLater(
      store.saveToDownloads(
        file: sourceFile,
        fileName: 'notes.txt',
      ),
      throwsA(isA<DownloadStorageException>()),
    );
  });

  test('temporaryDirectory uses the injected provider', () async {
    var providerCalls = 0;
    final customStore = PlatformDownloadStore(
      temporaryDirectoryProvider: () async {
        providerCalls += 1;
        return tempDir;
      },
    );

    final resolved = await customStore.temporaryDirectory();

    expect(providerCalls, 1);
    expect(resolved.path, tempDir.path);
  });

  test('openFile sends openFile method and arguments', () async {
    final recordedCalls = <MethodCall>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      recordedCalls.add(call);
      return null;
    });

    await store.openFile(
      uri: 'content://media/external/downloads/42',
      mimeType: 'application/pdf',
    );

    expect(recordedCalls, hasLength(1));
    expect(recordedCalls.single.method, 'openFile');
    expect(recordedCalls.single.arguments, <String, dynamic>{
      'uri': 'content://media/external/downloads/42',
      'mimeType': 'application/pdf',
    });
  });

  test('openFile rejects blank uri and wraps platform errors', () async {
    var channelCalls = 0;
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      channelCalls += 1;
      throw PlatformException(
        code: 'open_failed',
        message: 'No app found to open this file.',
      );
    });

    await expectLater(
      store.openFile(uri: '   '),
      throwsA(isA<DownloadStorageException>()),
    );
    expect(channelCalls, 0);

    await expectLater(
      store.openFile(uri: 'content://media/external/downloads/42'),
      throwsA(
        isA<DownloadStorageException>().having(
          (e) => e.message,
          'message',
          'No app found to open this file.',
        ),
      ),
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);
    await expectLater(
      store.openFile(uri: 'content://media/external/downloads/42'),
      throwsA(isA<DownloadStorageException>()),
    );
  });

  test('shareFile sends shareFile method and arguments and wraps errors', () async {
    final recordedCalls = <MethodCall>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      recordedCalls.add(call);
      return null;
    });

    await store.shareFile(
      uri: 'content://com.gannet.downloader.fileprovider/public_downloads/Gannet/a.zip',
    );

    expect(recordedCalls, hasLength(1));
    expect(recordedCalls.single.method, 'shareFile');
    expect(recordedCalls.single.arguments, <String, dynamic>{
      'uri': 'content://com.gannet.downloader.fileprovider/public_downloads/Gannet/a.zip',
      'mimeType': null,
    });

    await expectLater(
      store.shareFile(uri: ''),
      throwsA(isA<DownloadStorageException>()),
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      throw PlatformException(code: 'share_failed');
    });

    await expectLater(
      store.shareFile(uri: 'content://media/external/downloads/99'),
      throwsA(
        isA<DownloadStorageException>().having(
          (e) => e.message,
          'message',
          contains('share_failed'),
        ),
      ),
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);
    await expectLater(
      store.shareFile(uri: 'content://media/external/downloads/99'),
      throwsA(isA<DownloadStorageException>()),
    );
  });

  test('shareText sends shareText method and arguments and wraps errors', () async {
    final recordedCalls = <MethodCall>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      recordedCalls.add(call);
      return null;
    });

    await store.shareText('https://example.com/file.zip');

    expect(recordedCalls, hasLength(1));
    expect(recordedCalls.single.method, 'shareText');
    expect(recordedCalls.single.arguments, <String, dynamic>{
      'text': 'https://example.com/file.zip',
    });

    await expectLater(
      store.shareText('   '),
      throwsA(isA<DownloadStorageException>()),
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      throw PlatformException(
        code: 'share_failed',
        message: 'Unable to start share chooser',
      );
    });

    await expectLater(
      store.shareText('https://example.com/file.zip'),
      throwsA(
        isA<DownloadStorageException>().having(
          (e) => e.message,
          'message',
          'Unable to start share chooser',
        ),
      ),
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);
    await expectLater(
      store.shareText('https://example.com/file.zip'),
      throwsA(isA<DownloadStorageException>()),
    );
  });

  test('fileExists invokes fileExists channel method and returns false on null, PlatformException, or MissingPluginException', () async {
    final recordedCalls = <MethodCall>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      recordedCalls.add(call);
      return true;
    });

    expect(
      await store.fileExists('content://media/external/downloads/42'),
      isTrue,
    );
    expect(recordedCalls, hasLength(1));
    expect(recordedCalls.single.method, 'fileExists');
    expect(recordedCalls.single.arguments, <String, dynamic>{
      'uri': 'content://media/external/downloads/42',
    });

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async => false);
    expect(
      await store.fileExists('content://media/external/downloads/42'),
      isFalse,
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async => null);
    expect(
      await store.fileExists('content://media/external/downloads/42'),
      isFalse,
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, (MethodCall call) async {
      throw PlatformException(code: 'err', message: 'boom');
    });
    expect(
      await store.fileExists('content://media/external/downloads/42'),
      isFalse,
    );

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);
    expect(
      await store.fileExists('content://media/external/downloads/42'),
      isFalse,
    );
  });
}
