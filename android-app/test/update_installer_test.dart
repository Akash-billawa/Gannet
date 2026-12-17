import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:path/path.dart' as p;
import 'package:readm/src/core/app_version.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/update_installer.dart';
import 'package:readm/src/data/update_service.dart';

class _FakeUpdateInstaller implements UpdateInstaller {
  final List<String> installedPaths = <String>[];
  Object? errorToThrow;

  @override
  Future<void> install({required String filePath}) async {
    installedPaths.add(filePath);
    if (errorToThrow != null) {
      throw errorToThrow!;
    }
  }
}

AppRelease _release(int major, int minor, int patch, {String? apkUrl}) {
  final version = AppVersion(major, minor, patch);
  return AppRelease(
    version: version,
    tagName: 'android-v${version.display}',
    title: 'Gannet Android ${version.display}',
    notes: 'Release notes',
    pageUrl:
        'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v${version.display}',
    apkUrl: apkUrl ??
        'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v${version.display}/Gannet-${version.display}.apk',
    apkName: 'Gannet-${version.display}.apk',
  );
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  late Directory stagingDir;

  setUp(() async {
    stagingDir = await Directory.systemTemp.createTemp('readm_update_stage_');
  });

  tearDown(() async {
    if (await stagingDir.exists()) {
      await stagingDir.delete(recursive: true);
    }
  });

  test('start() downloads staged APK, captures progress, and ends ready', () async {
    final controller = UpdateDownloadController(
      stagingDirectoryProvider: () async => stagingDir,
      download: (
        uri, {
        required FileNameAllocator allocateName,
        void Function(DownloadProgress)? onProgress,
        CancelToken? cancelToken,
      }) async {
        final name = await allocateName('ignored.apk');
        final file = File(p.join(stagingDir.path, name));
        await file.writeAsBytes(List<int>.filled(10, 1));
        onProgress?.call(
          DownloadProgress(
            receivedBytes: 5,
            totalBytes: 10,
            bytesPerSecond: 1,
          ),
        );
        return DownloadResult(
          file: file,
          fileName: name,
          mimeType: 'application/vnd.android.package-archive',
          bytes: 10,
        );
      },
      installer: _FakeUpdateInstaller(),
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    final progressSnapshots = <double?>[];
    controller.addListener(() {
      if (controller.isDownloading && controller.totalBytes != null) {
        progressSnapshots.add(controller.progress);
      }
    });

    await controller.start(_release(1, 1, 0));

    final expectedPath = p.join(stagingDir.path, 'Gannet-1.1.0.apk');
    expect(controller.phase, UpdateDownloadPhase.ready);
    expect(controller.isReady, isTrue);
    expect(controller.isDownloading, isFalse);
    expect(controller.receivedBytes, 5);
    expect(controller.totalBytes, 10);
    expect(controller.progress, 0.5);
    expect(progressSnapshots, contains(0.5));
    expect(controller.stagedPath, expectedPath);
    expect(File(expectedPath).existsSync(), isTrue);
    expect(controller.hasStagedFor(const AppVersion(1, 1, 0)), isTrue);
  });

  test('start() failure sets phase failed and captures DownloadException message', () async {
    final controller = UpdateDownloadController(
      stagingDirectoryProvider: () async => stagingDir,
      download: (
        uri, {
        required FileNameAllocator allocateName,
        void Function(DownloadProgress)? onProgress,
        CancelToken? cancelToken,
      }) async {
        throw const DownloadException('boom');
      },
      installer: _FakeUpdateInstaller(),
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    await controller.start(_release(1, 1, 0));

    expect(controller.phase, UpdateDownloadPhase.failed);
    expect(controller.errorMessage, 'boom');
    expect(controller.stagedPath, isNull);
  });

  test('install() invokes installer on ready APK and preserves file on failure', () async {
    final installer = _FakeUpdateInstaller();
    final controller = UpdateDownloadController(
      stagingDirectoryProvider: () async => stagingDir,
      download: (
        uri, {
        required FileNameAllocator allocateName,
        void Function(DownloadProgress)? onProgress,
        CancelToken? cancelToken,
      }) async {
        final name = await allocateName('ignored.apk');
        final file = File(p.join(stagingDir.path, name));
        await file.writeAsBytes(<int>[1, 2, 3, 4]);
        return DownloadResult(
          file: file,
          fileName: name,
          mimeType: 'application/vnd.android.package-archive',
          bytes: 4,
        );
      },
      installer: installer,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    await controller.start(_release(1, 1, 0));
    final expectedPath = controller.stagedPath!;

    expect(await controller.install(), isTrue);
    expect(installer.installedPaths, <String>[expectedPath]);

    installer.errorToThrow = const UpdateInstallException('Install blocked');
    expect(await controller.install(), isFalse);
    expect(controller.errorMessage, 'Install blocked');
    expect(controller.phase, UpdateDownloadPhase.ready);
    expect(File(expectedPath).existsSync(), isTrue);
  });

  test('pruneStale() deletes versions <= currentVersion and keeps newer and unrelated files', () async {
    final file100 = File(p.join(stagingDir.path, 'Gannet-1.0.0.apk'))
      ..writeAsStringSync('old');
    final file101 = File(p.join(stagingDir.path, 'Gannet-1.0.1.apk'))
      ..writeAsStringSync('same');
    final file110 = File(p.join(stagingDir.path, 'Gannet-1.1.0.apk'))
      ..writeAsStringSync('newer');
    final notesFile = File(p.join(stagingDir.path, 'notes.txt'))
      ..writeAsStringSync('keep');

    final controller = UpdateDownloadController(
      stagingDirectoryProvider: () async => stagingDir,
      download: (
        uri, {
        required FileNameAllocator allocateName,
        void Function(DownloadProgress)? onProgress,
        CancelToken? cancelToken,
      }) {
        throw UnimplementedError();
      },
      installer: _FakeUpdateInstaller(),
      currentVersion: const AppVersion(1, 0, 1),
    );
    addTearDown(controller.dispose);

    await controller.pruneStale();

    expect(file100.existsSync(), isFalse);
    expect(file101.existsSync(), isFalse);
    expect(file110.existsSync(), isTrue);
    expect(notesFile.existsSync(), isTrue);
  });

  test('pruneTo() keeps matching newer version and deletes all when null', () async {
    final controller = UpdateDownloadController(
      stagingDirectoryProvider: () async => stagingDir,
      download: (
        uri, {
        required FileNameAllocator allocateName,
        void Function(DownloadProgress)? onProgress,
        CancelToken? cancelToken,
      }) async {
        final name = await allocateName('ignored.apk');
        final file = File(p.join(stagingDir.path, name));
        await file.writeAsBytes(<int>[1, 2, 3]);
        return DownloadResult(
          file: file,
          fileName: name,
          mimeType: 'application/vnd.android.package-archive',
          bytes: 3,
        );
      },
      installer: _FakeUpdateInstaller(),
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    await controller.start(_release(1, 1, 0));
    final stagedFile = File(controller.stagedPath!);
    expect(stagedFile.existsSync(), isTrue);

    await controller.pruneTo(const AppVersion(1, 1, 0));
    expect(stagedFile.existsSync(), isTrue);
    expect(controller.phase, UpdateDownloadPhase.ready);
    expect(controller.stagedPath, stagedFile.path);

    await controller.pruneTo(null);
    expect(stagedFile.existsSync(), isFalse);
    expect(controller.phase, UpdateDownloadPhase.idle);
    expect(controller.stagedPath, isNull);
  });

  test('PlatformUpdateInstaller maps PlatformException and handles true result', () async {
    const channel = MethodChannel('com.gannet.downloader/storage');
    final messenger =
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;

    var throwPlatformError = true;
    messenger.setMockMethodCallHandler(channel, (call) async {
      expect(call.method, 'installApk');
      expect(call.arguments, <String, dynamic>{
        'path': '/tmp/Gannet-1.1.0.apk',
        'mimeType': 'application/vnd.android.package-archive',
      });
      if (throwPlatformError) {
        throw PlatformException(code: 'install_failed', message: 'No installer');
      }
      return true;
    });
    addTearDown(() => messenger.setMockMethodCallHandler(channel, null));

    const installer = PlatformUpdateInstaller();

    await expectLater(
      installer.install(filePath: '/tmp/Gannet-1.1.0.apk'),
      throwsA(
        isA<UpdateInstallException>().having(
          (e) => e.message,
          'message',
          'No installer',
        ),
      ),
    );

    throwPlatformError = false;
    await installer.install(filePath: '/tmp/Gannet-1.1.0.apk');
  });

  test('start() adopts existing staged APK on disk without re-downloading', () async {
    final existingFile = File(p.join(stagingDir.path, 'Gannet-1.1.0.apk'))
      ..writeAsStringSync('already-staged');
    var downloadCalls = 0;

    final controller = UpdateDownloadController(
      stagingDirectoryProvider: () async => stagingDir,
      download: (
        uri, {
        required FileNameAllocator allocateName,
        void Function(DownloadProgress)? onProgress,
        CancelToken? cancelToken,
      }) {
        downloadCalls += 1;
        throw UnimplementedError();
      },
      installer: _FakeUpdateInstaller(),
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    await controller.start(_release(1, 1, 0));

    expect(downloadCalls, 0);
    expect(controller.phase, UpdateDownloadPhase.ready);
    expect(controller.stagedPath, existingFile.path);
    expect(controller.hasStagedFor(const AppVersion(1, 1, 0)), isTrue);

    await controller.pruneTo(const AppVersion(1, 1, 0));
    expect(existingFile.existsSync(), isTrue);
  });

  test('start() resets in-flight handle when release has null apkUrl', () async {
    var downloadCalls = 0;
    final controller = UpdateDownloadController(
      stagingDirectoryProvider: () async => stagingDir,
      download: (
        uri, {
        required FileNameAllocator allocateName,
        void Function(DownloadProgress)? onProgress,
        CancelToken? cancelToken,
      }) async {
        downloadCalls += 1;
        final name = await allocateName('ignored.apk');
        final file = File(p.join(stagingDir.path, name));
        await file.writeAsBytes(<int>[1, 2, 3]);
        return DownloadResult(
          file: file,
          fileName: name,
          mimeType: 'application/vnd.android.package-archive',
          bytes: 3,
        );
      },
      installer: _FakeUpdateInstaller(),
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    const noApkRelease = AppRelease(
      version: AppVersion(1, 1, 0),
      tagName: 'android-v1.1.0',
      title: 'Gannet Android 1.1.0',
      notes: 'No APK asset',
      pageUrl:
          'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v1.1.0',
    );

    await controller.start(noApkRelease);
    expect(controller.phase, UpdateDownloadPhase.failed);
    expect(downloadCalls, 0);

    await controller.start(_release(1, 1, 0));
    expect(downloadCalls, 1);
    expect(controller.phase, UpdateDownloadPhase.ready);
  });
}
