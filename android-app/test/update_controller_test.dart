import 'dart:async';
import 'dart:collection';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/app_version.dart';
import 'package:readm/src/data/state_store.dart';
import 'package:readm/src/data/update_controller.dart';
import 'package:readm/src/data/update_service.dart';

class _FakeChecker implements UpdateChecker {
  final Queue<Future<UpdateCheckResult> Function()> _outcomes =
      Queue<Future<UpdateCheckResult> Function()>();
  int callCount = 0;

  void enqueue(Future<UpdateCheckResult> Function() fn) {
    _outcomes.add(fn);
  }

  @override
  Future<UpdateCheckResult> check() {
    callCount += 1;
    if (_outcomes.isEmpty) {
      throw StateError('No fake outcome queued');
    }
    return _outcomes.removeFirst()();
  }
}

AppRelease _release(int major, int minor, int patch) {
  final version = AppVersion(major, minor, patch);
  return AppRelease(
    version: version,
    tagName: 'android-v${version.display}',
    title: 'Gannet Android ${version.display}',
    notes: 'Release notes',
    pageUrl:
        'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v${version.display}',
    apkUrl:
        'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v${version.display}/Gannet-${version.display}.apk',
    apkName: 'Gannet-${version.display}.apk',
  );
}

void main() {
  late Directory tempDir;

  setUp(() async {
    tempDir = await Directory.systemTemp.createTemp('readm_update_ctrl_');
  });

  tearDown(() async {
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  test('check transitions idle -> checking -> updateAvailable with listener notifications and coalescing', () async {
    final checker = _FakeChecker();
    final completer = Completer<UpdateCheckResult>();
    checker.enqueue(() => completer.future);

    final store = StateStore(directoryProvider: () async => tempDir);
    await store.load();

    final controller = UpdateController(
      checker: checker,
      stateStore: store,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    final phases = <UpdateCheckPhase>[];
    controller.addListener(() {
      phases.add(controller.phase);
    });

    expect(controller.phase, UpdateCheckPhase.idle);
    expect(controller.isChecking, isFalse);
    expect(controller.hasAvailableUpdate, isFalse);

    final firstCall = controller.check();
    final concurrentCall = controller.check();

    expect(checker.callCount, 1);
    expect(controller.phase, UpdateCheckPhase.checking);
    expect(controller.isChecking, isTrue);

    completer.complete(UpdateCheckResult.available(_release(1, 0, 1)));
    await Future.wait(<Future<void>>[firstCall, concurrentCall]);

    expect(phases, <UpdateCheckPhase>[
      UpdateCheckPhase.checking,
      UpdateCheckPhase.updateAvailable,
    ]);
    expect(controller.isChecking, isFalse);
    expect(controller.release?.version, const AppVersion(1, 0, 1));
    expect(controller.hasAvailableUpdate, isTrue);
  });

  test('failed check preserves previous release and keeps hasAvailableUpdate true', () async {
    final checker = _FakeChecker()
      ..enqueue(() async => UpdateCheckResult.available(_release(1, 1, 0)))
      ..enqueue(() async => const UpdateCheckResult.failed('Network down'));

    final store = StateStore(directoryProvider: () async => tempDir);
    await store.load();

    final controller = UpdateController(
      checker: checker,
      stateStore: store,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller.dispose);

    await controller.check();
    expect(controller.hasAvailableUpdate, isTrue);

    await controller.check();
    expect(controller.phase, UpdateCheckPhase.failed);
    expect(controller.errorMessage, 'Network down');
    expect(controller.release?.version, const AppVersion(1, 1, 0));
    expect(controller.hasAvailableUpdate, isTrue);
  });

  test('dismissCurrent persists across StateStore reload and newer release surfaces again', () async {
    final release101 = _release(1, 0, 1);
    final release102 = _release(1, 0, 2);
    final checker = _FakeChecker()
      ..enqueue(() async => UpdateCheckResult.available(release101))
      ..enqueue(() async => UpdateCheckResult.available(release102));

    final store1 = StateStore(directoryProvider: () async => tempDir);
    await store1.load();

    final controller1 = UpdateController(
      checker: checker,
      stateStore: store1,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller1.dispose);

    await controller1.check();
    expect(controller1.hasAvailableUpdate, isTrue);

    await controller1.dismissCurrent();
    expect(controller1.dismissedVersion, '1.0.1');
    expect(controller1.hasAvailableUpdate, isFalse);

    final store2 = StateStore(directoryProvider: () async => tempDir);
    final reloaded = await store2.load();
    expect(reloaded.updateDismissedVersion, '1.0.1');

    final controller2 = UpdateController(
      checker: checker,
      stateStore: store2,
      currentVersion: const AppVersion(1, 0, 0),
    );
    addTearDown(controller2.dispose);
    expect(controller2.dismissedVersion, '1.0.1');

    await controller2.check();
    expect(controller2.release?.version, const AppVersion(1, 0, 2));
    expect(controller2.hasAvailableUpdate, isTrue);
  });
}
