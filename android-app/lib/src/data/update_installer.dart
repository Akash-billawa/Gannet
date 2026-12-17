import 'dart:async';
import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:path/path.dart' as p;

import '../core/app_version.dart';
import '../core/download_engine.dart';
import '../core/download_models.dart';
import 'update_service.dart';

/// Exception thrown when launching the Android APK package installer fails.
class UpdateInstallException implements Exception {
  const UpdateInstallException(this.message);

  final String message;

  @override
  String toString() => 'UpdateInstallException: $message';
}

/// Platform seam for launching installation of a downloaded update APK.
abstract class UpdateInstaller {
  Future<void> install({required String filePath});
}

/// Android [MethodChannel]-backed [UpdateInstaller].
class PlatformUpdateInstaller implements UpdateInstaller {
  const PlatformUpdateInstaller({
    MethodChannel channel = const MethodChannel('com.gannet.downloader/storage'),
  }) : _channel = channel;

  final MethodChannel _channel;

  @override
  Future<void> install({required String filePath}) async {
    try {
      final ok = await _channel.invokeMethod<bool>(
        'installApk',
        <String, dynamic>{
          'path': filePath,
          'mimeType': 'application/vnd.android.package-archive',
        },
      );
      if (ok != true) {
        throw const UpdateInstallException('Could not start the installer.');
      }
    } on PlatformException catch (e) {
      throw UpdateInstallException(
        e.message?.trim().isNotEmpty == true
            ? e.message!.trim()
            : 'Could not start the installer.',
      );
    }
  }
}

/// Lifecycle phase of an in-app update APK download.
enum UpdateDownloadPhase { idle, downloading, ready, failed }

/// Function signature matching [DownloadEngine.download] for update downloads.
typedef UpdateDownloadFunction = Future<DownloadResult> Function(
  Uri uri, {
  required FileNameAllocator allocateName,
  void Function(DownloadProgress)? onProgress,
  CancelToken? cancelToken,
});

/// Coordinates downloading, staging, pruning, and installing app update APKs.
class UpdateDownloadController extends ChangeNotifier {
  UpdateDownloadController({
    required Future<Directory> Function() stagingDirectoryProvider,
    required UpdateDownloadFunction download,
    UpdateInstaller? installer,
    AppVersion currentVersion = currentAppVersion,
  })  : _stagingDirectoryProvider = stagingDirectoryProvider,
        _download = download,
        _installer = installer ?? const PlatformUpdateInstaller(),
        _currentVersion = currentVersion;

  static final RegExp _stagedFilePattern = RegExp(r'^Gannet-(.+)\.apk$');

  final Future<Directory> Function() _stagingDirectoryProvider;
  final UpdateDownloadFunction _download;
  final UpdateInstaller _installer;
  final AppVersion _currentVersion;

  UpdateDownloadPhase _phase = UpdateDownloadPhase.idle;
  AppRelease? _release;
  int _receivedBytes = 0;
  int? _totalBytes;
  String? _stagedPath;
  String? _errorMessage;
  Future<void>? _inFlightDownload;
  CancelToken? _activeCancelToken;
  bool _disposed = false;

  static String stagedFileName(AppVersion version) =>
      'Gannet-${version.display}.apk';

  UpdateDownloadPhase get phase => _phase;

  AppRelease? get release => _release;

  int get receivedBytes => _receivedBytes;

  int? get totalBytes => _totalBytes;

  String? get stagedPath => _stagedPath;

  String? get errorMessage => _errorMessage;

  bool get isDownloading => _phase == UpdateDownloadPhase.downloading;

  bool get isReady => _phase == UpdateDownloadPhase.ready;

  double? get progress {
    final total = _totalBytes;
    if (total == null || total <= 0) {
      return null;
    }
    return _receivedBytes / total;
  }

  bool hasStagedFor(AppVersion version) {
    final path = _stagedPath;
    return _phase == UpdateDownloadPhase.ready &&
        _release?.version.display == version.display &&
        path != null &&
        File(path).existsSync();
  }

  /// Downloads the APK for [release] into the staging directory.
  Future<void> start(AppRelease release) {
    final existing = _inFlightDownload;
    if (existing != null) {
      return existing;
    }

    final future = _runStart(release);
    _inFlightDownload = future;
    unawaited(
      future.whenComplete(() {
        if (identical(_inFlightDownload, future)) {
          _inFlightDownload = null;
        }
      }),
    );
    return future;
  }

  Future<void> _runStart(AppRelease release) async {
    try {
      final apkUrl = release.apkUrl;
      if (apkUrl == null) {
        _release = release;
        _phase = UpdateDownloadPhase.failed;
        _errorMessage = 'This release has no APK asset.';
        _notify();
        return;
      }

      if (_phase == UpdateDownloadPhase.ready &&
          _release?.version.display == release.version.display &&
          _stagedPath != null &&
          await File(_stagedPath!).exists()) {
        return;
      }

      _errorMessage = null;
      _receivedBytes = 0;
      _totalBytes = null;
      _stagedPath = null;
      _release = release;
      _phase = UpdateDownloadPhase.downloading;
      _notify();

      final dir = await _stagingDirectoryProvider();
      await dir.create(recursive: true);

      final existing = File(p.join(dir.path, stagedFileName(release.version)));
      if (await existing.exists()) {
        _stagedPath = existing.path;
        _phase = UpdateDownloadPhase.ready;
        _notify();
        return;
      }

      final cancelToken = CancelToken();
      _activeCancelToken = cancelToken;

      final result = await _download(
        Uri.parse(apkUrl),
        allocateName: (_) async => stagedFileName(release.version),
        onProgress: (p) {
          _receivedBytes = p.receivedBytes;
          _totalBytes = p.totalBytes;
          _notify();
        },
        cancelToken: cancelToken,
      );

      _stagedPath = result.file.path;
      _phase = UpdateDownloadPhase.ready;
      _notify();
    } on DownloadCancelledException {
      _phase = UpdateDownloadPhase.idle;
      _stagedPath = null;
      _errorMessage = null;
      _notify();
    } on DownloadException catch (error) {
      _phase = UpdateDownloadPhase.failed;
      _errorMessage = error.message;
      _notify();
    } catch (_) {
      _phase = UpdateDownloadPhase.failed;
      _errorMessage = "Couldn't download the update.";
      _notify();
    } finally {
      _activeCancelToken = null;
    }
  }

  /// Starts the Android package installer for the staged APK.
  Future<bool> install() async {
    final path = _stagedPath;
    if (_phase != UpdateDownloadPhase.ready || path == null) {
      return false;
    }

    final file = File(path);
    if (!await file.exists()) {
      _phase = UpdateDownloadPhase.idle;
      _stagedPath = null;
      _notify();
      return false;
    }

    try {
      await _installer.install(filePath: file.path);
      return true;
    } on UpdateInstallException catch (e) {
      _errorMessage = e.message;
      _notify();
      return false;
    } on Exception {
      _errorMessage = "Couldn't start the installer.";
      _notify();
      return false;
    }
  }

  /// Deletes staged APK files whose parsed version is <= [_currentVersion]
  /// or cannot be parsed.
  Future<void> pruneStale() async {
    await _pruneMatching((parsed) {
      if (parsed == null) {
        return true;
      }
      return parsed.compareTo(_currentVersion) <= 0;
    });
  }

  /// Deletes staged APK files except [availableVersion] when it is newer than
  /// [_currentVersion]. When [availableVersion] is `null`, deletes all staged
  /// APK files.
  Future<void> pruneTo(AppVersion? availableVersion) async {
    if (_inFlightDownload != null) {
      return;
    }

    final keepVersion = availableVersion != null &&
            availableVersion.compareTo(_currentVersion) > 0
        ? availableVersion
        : null;

    await _pruneMatching((parsed) {
      if (keepVersion == null || parsed == null) {
        return true;
      }
      return parsed != keepVersion;
    });
  }

  Future<void> _pruneMatching(bool Function(AppVersion? parsed) shouldDelete) async {
    var deletedCurrentStaged = false;
    try {
      final dir = await _stagingDirectoryProvider();
      if (!await dir.exists()) {
        return;
      }

      await for (final entity in dir.list(followLinks: false)) {
        if (entity is! File) {
          continue;
        }
        final name = p.basename(entity.path);
        final match = _stagedFilePattern.firstMatch(name);
        if (match == null) {
          continue;
        }
        final parsed = AppVersion.tryParse(match.group(1)!);
        if (!shouldDelete(parsed)) {
          continue;
        }

        try {
          await entity.delete();
          if (_stagedPath != null && p.equals(entity.path, _stagedPath!)) {
            deletedCurrentStaged = true;
          }
        } catch (_) {
          // Ignore IO errors during best-effort staging cleanup.
        }
      }
    } catch (_) {
      // Ignore IO errors during best-effort staging cleanup.
    }

    if (deletedCurrentStaged) {
      _phase = UpdateDownloadPhase.idle;
      _stagedPath = null;
      _release = null;
      _receivedBytes = 0;
      _totalBytes = null;
      _errorMessage = null;
      _notify();
    }
  }

  void _notify() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _activeCancelToken?.cancel();
    super.dispose();
  }
}
