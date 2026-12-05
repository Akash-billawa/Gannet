import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:path/path.dart' as p;
import 'package:readm/src/data/download_store.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  const channel = MethodChannel('com.rea.readm/storage');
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

      final savedPath = await store.saveToDownloads(
        file: sourceFile,
        fileName: '../nested/my:report?.pdf',
        mimeType: 'application/pdf',
      );

      expect(savedPath, 'Download/Gannet/myreport.pdf');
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

    final savedPath = await store.saveToDownloads(
      file: sourceFile,
      fileName: 'archive.bin',
    );

    expect(savedPath, 'Download/Gannet/archive.bin');
    expect(capturedArgs, <String, dynamic>{
      'tempPath': sourceFile.path,
      'fileName': 'archive.bin',
      'mimeType': 'application/octet-stream',
    });
  });

  test('saveToDownloads throws DownloadStorageException on null or empty platform result', () async {
    final sourceFile = File(p.join(tempDir.path, 'empty_res.tmp'));
    await sourceFile.writeAsString('data');

    for (final mockResult in <Object?>[null, '', '   ']) {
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
}
