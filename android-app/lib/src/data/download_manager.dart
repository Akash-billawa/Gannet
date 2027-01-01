import 'dart:async';
import 'dart:io';
import 'dart:math';

import 'package:flutter/widgets.dart';
import 'package:path/path.dart' as p;

import '../core/download_engine.dart';
import '../core/download_models.dart';
import '../core/file_category.dart';
import '../core/url_utils.dart';
import 'download_notifications.dart';
import 'download_store.dart';
import 'state_store.dart';

/// Lifecycle states for a managed download item.
enum DownloadStatus {
  queued,
  downloading,
  saving,
  paused,
  completed,
  failed,
  cancelled,
}

/// Immutable snapshot of a download managed by [DownloadManager].
class DownloadItem {
  static const Object _unset = Object();

  const DownloadItem({
    required this.id,
    required this.url,
    required this.fileName,
    this.receivedBytes = 0,
    this.totalBytes,
    this.bytesPerSecond = 0.0,
    required this.status,
    this.savedPath,
    this.savedUri,
    this.partialPath,
    this.etag,
    this.lastModified,
    this.error,
    this.startedAt,
    this.finishedAt,
  });

  final String id;
  final String url;
  final String fileName;
  final int receivedBytes;
  final int? totalBytes;
  final double bytesPerSecond;
  final DownloadStatus status;
  final String? savedPath;
  final String? savedUri;
  final String? partialPath;
  final String? etag;
  final String? lastModified;
  final String? error;
  final DateTime? startedAt;
  final DateTime? finishedAt;

  /// Transfer completion ratio in `0.0..1.0`, or `null` when [totalBytes] is
  /// unknown or non-positive.
  double? get fraction {
    final total = totalBytes;
    if (total == null || total <= 0) {
      return null;
    }
    return (receivedBytes / total).clamp(0.0, 1.0).toDouble();
  }

  /// Whether this download is currently transferring or saving to device storage.
  bool get isActive =>
      status == DownloadStatus.downloading || status == DownloadStatus.saving;

  /// Whether this download has reached a terminal state.
  bool get isFinished =>
      status == DownloadStatus.completed ||
      status == DownloadStatus.failed ||
      status == DownloadStatus.cancelled;

  /// Returns a copy of this item with the provided fields replaced.
  DownloadItem copyWith({
    String? id,
    String? url,
    String? fileName,
    int? receivedBytes,
    Object? totalBytes = _unset,
    double? bytesPerSecond,
    DownloadStatus? status,
    Object? savedPath = _unset,
    Object? savedUri = _unset,
    Object? partialPath = _unset,
    Object? etag = _unset,
    Object? lastModified = _unset,
    Object? error = _unset,
    Object? startedAt = _unset,
    Object? finishedAt = _unset,
  }) {
    return DownloadItem(
      id: id ?? this.id,
      url: url ?? this.url,
      fileName: fileName ?? this.fileName,
      receivedBytes: receivedBytes ?? this.receivedBytes,
      totalBytes:
          identical(totalBytes, _unset) ? this.totalBytes : totalBytes as int?,
      bytesPerSecond: bytesPerSecond ?? this.bytesPerSecond,
      status: status ?? this.status,
      savedPath:
          identical(savedPath, _unset) ? this.savedPath : savedPath as String?,
      savedUri:
          identical(savedUri, _unset) ? this.savedUri : savedUri as String?,
      partialPath: identical(partialPath, _unset)
          ? this.partialPath
          : partialPath as String?,
      etag: identical(etag, _unset) ? this.etag : etag as String?,
      lastModified: identical(lastModified, _unset)
          ? this.lastModified
          : lastModified as String?,
      error: identical(error, _unset) ? this.error : error as String?,
      startedAt: identical(startedAt, _unset)
          ? this.startedAt
          : startedAt as DateTime?,
      finishedAt: identical(finishedAt, _unset)
          ? this.finishedAt
          : finishedAt as DateTime?,
    );
  }
}

/// Function signature matching [DownloadEngine.download] for injectable download runners.
typedef DownloadRunner = Future<DownloadResult> Function(
  Uri uri, {
  required FileNameAllocator allocateName,
  void Function(DownloadProgress)? onProgress,
  CancelToken? cancelToken,
  DownloadResumeInfo? resume,
});

class _ManagedDownload {
  _ManagedDownload({
    required this.item,
    required this.cancelToken,
  });

  DownloadItem item;
  CancelToken cancelToken;
}

typedef _QueuedLaunch = ({
  String id,
  Uri uri,
  CancelToken cancelToken,
  DownloadResumeInfo? resume,
});

/// Coordinates active and finished downloads, filename de-duplication, and saving.
class DownloadManager extends ChangeNotifier with WidgetsBindingObserver {
  DownloadManager({
    required DownloadRunner download,
    required DownloadStore store,
    StateStore? stateStore,
    DownloadNotifications? notifications,
    DateTime Function()? clock,
    int? maxConcurrent,
  })  : _download = download,
        _store = store,
        _stateStore = stateStore,
        _notifications = notifications,
        _clock = clock ?? DateTime.now,
        _maxConcurrent = _normalizeMaxConcurrent(maxConcurrent) {
    try {
      WidgetsBinding.instance.addObserver(this);
    } catch (_) {
      // WidgetsBinding may be uninitialized in plain unit tests.
    }
    final activeNotifications = _notifications;
    if (activeNotifications != null) {
      _actionSubscription = activeNotifications.actions.listen(
        _handleNotificationAction,
        onError: (_) {},
      );
    }
  }

  static const String _interruptedMessage =
      'Interrupted. The app was closed before this finished.';

  final DownloadRunner _download;
  final DownloadStore _store;
  final StateStore? _stateStore;
  final DownloadNotifications? _notifications;
  final DateTime Function() _clock;
  final List<_ManagedDownload> _entries = <_ManagedDownload>[];
  final Map<String, String> _preferredFileNames = <String, String>{};
  final Map<String, bool> _fileExistsCache = <String, bool>{};
  final Set<String> _fileCheckInFlight = <String>{};

  StreamSubscription<DownloadNotificationAction>? _actionSubscription;
  int _nextId = 0;
  bool _disposed = false;
  bool _permissionRequested = false;
  bool _foregroundActive = false;
  DateTime? _lastNotificationUpdateAt;
  int? _lastNotifiedPercent;
  int _lastNotifiedActiveCount = 0;
  String? _lastNotifiedSingleId;
  String? _lastNotifiedSingleFileName;
  DownloadStatus? _lastNotifiedSingleStatus;
  String? _lastNotifiedSubtitle;
  Timer? _saveTimer;
  bool _savePending = false;
  DateTime? _lastWriteAt;
  int? _maxConcurrent;

  /// Maximum concurrent active transfers, or `null` for unlimited.
  int? get maxConcurrent => _maxConcurrent;

  /// Updates the concurrency limit (clamped to `>= 1` when non-null) and
  /// starts queued downloads when capacity is available.
  void setMaxConcurrent(int? value) {
    _maxConcurrent = _normalizeMaxConcurrent(value);
    if (!_disposed) {
      _pump();
    }
  }

  static int? _normalizeMaxConcurrent(int? value) {
    if (value == null) {
      return null;
    }
    return value < 1 ? 1 : value;
  }

  /// Unmodifiable snapshot of all tracked downloads in insertion order.
  List<DownloadItem> get items =>
      List<DownloadItem>.unmodifiable(_entries.map((entry) => entry.item));

  /// Whether any tracked download has finished.
  bool get hasFinished => _entries.any((entry) => entry.item.isFinished);

  /// Cached existence check result for [id], or `null` if not checked yet.
  bool? savedFileExists(String id) => _fileExistsCache[id];

  /// Checks whether the saved file for [id] still exists on device storage.
  Future<void> ensureSavedFileChecked(String id) async {
    if (_disposed ||
        _fileExistsCache.containsKey(id) ||
        _fileCheckInFlight.contains(id)) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null) {
      return;
    }
    final uri = entry.item.savedUri;
    if (uri == null || uri.isEmpty) {
      _fileExistsCache[id] = false;
      return;
    }
    _fileCheckInFlight.add(id);
    try {
      final ok = await _store.fileExists(uri);
      if (!_disposed && _findEntry(id) != null) {
        _fileExistsCache[id] = ok;
        _notify();
      }
    } catch (_) {
      if (!_disposed && _findEntry(id) != null) {
        _fileExistsCache[id] = false;
        _notify();
      }
    } finally {
      _fileCheckInFlight.remove(id);
    }
  }

  /// Restores persisted download history from [StateStore] and cleans stray temp files.
  Future<void> restore() async {
    final ss = _stateStore;
    if (ss == null) {
      return;
    }
    final state = await ss.load();
    _entries.clear();
    _preferredFileNames.clear();
    _fileExistsCache.clear();
    _fileCheckInFlight.clear();
    var maxId = 0;
    for (final d in state.downloads) {
      var (status, knownStatus) = _statusFromStored(d.status);
      String? error = d.error;
      if (status == DownloadStatus.downloading ||
          status == DownloadStatus.saving) {
        status = DownloadStatus.failed;
        error = _interruptedMessage;
      } else if (!knownStatus) {
        error = (error != null && error.isNotEmpty) ? error : _interruptedMessage;
      }
      final isPaused = status == DownloadStatus.paused;
      final item = DownloadItem(
        id: d.id,
        url: d.url,
        fileName: d.fileName,
        receivedBytes: d.receivedBytes,
        totalBytes: d.totalBytes,
        status: status,
        savedPath: d.savedPath,
        savedUri: d.savedUri,
        partialPath: isPaused ? d.partialPath : null,
        etag: isPaused ? d.etag : null,
        lastModified: isPaused ? d.lastModified : null,
        error: error,
        startedAt: _parseIso(d.startedAt),
        finishedAt: _parseIso(d.finishedAt),
      );
      _entries.add(_ManagedDownload(item: item, cancelToken: CancelToken()));
      maxId = max(maxId, _idSuffix(d.id));
    }
    _nextId = maxId;
    await _cleanupTempFiles();
    _trimToCap();
    final toLaunch = _promoteQueuedEntries();
    if (_entries.isNotEmpty) {
      _notify();
    }
    await _writeNow();
    _syncNotifications();
    _launchDownloads(toLaunch);
  }

  /// Flushes any pending download history state immediately to [StateStore].
  Future<void> flushSave() => _writeNow();

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.paused ||
        state == AppLifecycleState.hidden) {
      unawaited(flushSave());
    }
  }

  /// Starts a new download for [uri], notifying listeners immediately.
  ///
  /// Throws an [ArgumentError] if [uri] is not a valid HTTP/HTTPS URI with a
  /// non-empty host.
  DownloadItem start(Uri uri, {String? preferredFileName}) {
    final normalizedUri = parseDownloadUri(uri.toString());
    if (normalizedUri == null) {
      throw ArgumentError.value(
        uri,
        'uri',
        'Expected an http or https URI with a non-empty host.',
      );
    }

    final id = 'download-${++_nextId}';
    if (preferredFileName != null && preferredFileName.trim().isNotEmpty) {
      _preferredFileNames[id] = preferredFileName;
    }
    final initialItem = DownloadItem(
      id: id,
      url: normalizedUri.toString(),
      fileName: fileNameFromHeaders(url: normalizedUri),
      status: DownloadStatus.queued,
      startedAt: DateTime.now(),
    );
    final cancelToken = CancelToken();
    final entry = _ManagedDownload(item: initialItem, cancelToken: cancelToken);

    _entries.add(entry);
    final notifications = _notifications;
    if (notifications != null && !_permissionRequested) {
      _permissionRequested = true;
      unawaited(_safeNotificationCall(notifications.ensurePermission));
    }
    _pump(notifyIfIdle: true);

    return entry.item;
  }

  /// Requests pausing an active downloading item by [id].
  void pause(String id) {
    if (_disposed) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null || entry.item.status != DownloadStatus.downloading) {
      return;
    }
    entry.cancelToken.pause();
    _pump();
  }

  /// Re-queues a paused download in place under the same [id] and starts it
  /// when a concurrency slot is available.
  void resume(String id) {
    if (_disposed) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null || entry.item.status != DownloadStatus.paused) {
      return;
    }

    final current = entry.item;
    entry.item = current.copyWith(
      bytesPerSecond: 0.0,
      status: DownloadStatus.queued,
      error: null,
    );
    _preferredFileNames[id] = current.fileName;
    _pump(notifyIfIdle: true);
  }

  /// Requests cancellation of an active downloading item by [id], cancels a
  /// queued item immediately, or cancels a paused item and deletes its partial
  /// temp file.
  void cancel(String id) {
    if (_disposed) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null) {
      return;
    }
    if (entry.item.status == DownloadStatus.downloading) {
      entry.cancelToken.cancel();
      _pump();
      return;
    }
    if (entry.item.status == DownloadStatus.queued) {
      _deletePathSyncQuietly(entry.item.partialPath);
      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.cancelled,
          bytesPerSecond: 0.0,
          partialPath: null,
          etag: null,
          lastModified: null,
          error: null,
          finishedAt: DateTime.now(),
        ),
      );
      return;
    }
    if (entry.item.status == DownloadStatus.paused) {
      _deletePathSyncQuietly(entry.item.partialPath);
      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.cancelled,
          bytesPerSecond: 0.0,
          partialPath: null,
          etag: null,
          lastModified: null,
          error: null,
        ),
      );
    }
  }

  /// Retries a failed, cancelled, or missing-file completed download in place
  /// under the same [id].
  void retry(String id) {
    if (_disposed) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null) {
      return;
    }
    final status = entry.item.status;
    final allowRetry = status == DownloadStatus.failed ||
        status == DownloadStatus.cancelled ||
        (status == DownloadStatus.completed && _fileExistsCache[id] == false);
    if (!allowRetry) {
      return;
    }

    _fileExistsCache.remove(id);
    entry.cancelToken = CancelToken();
    entry.item = entry.item.copyWith(
      receivedBytes: 0,
      totalBytes: null,
      bytesPerSecond: 0,
      status: DownloadStatus.queued,
      savedPath: null,
      savedUri: null,
      partialPath: null,
      etag: null,
      lastModified: null,
      error: null,
      finishedAt: null,
    );
    _preferredFileNames[id] = entry.item.fileName;
    _pump(notifyIfIdle: true);
  }

  /// Removes a download entry by [id], cancelling it first if active or
  /// deleting its partial temp file if paused or queued.
  ({int index, DownloadItem item})? remove(String id) {
    if (_disposed) {
      return null;
    }
    final index = _entries.indexWhere((entry) => entry.item.id == id);
    if (index == -1) {
      return null;
    }
    final entry = _entries[index];
    if (entry.item.isActive) {
      entry.cancelToken.cancel();
    } else if (entry.item.status == DownloadStatus.paused ||
        entry.item.status == DownloadStatus.queued) {
      _deletePathSyncQuietly(entry.item.partialPath);
    }
    final item = entry.item;
    _entries.removeAt(index);
    _preferredFileNames.remove(id);
    _fileExistsCache.remove(id);
    _pump(notifyIfIdle: true);
    return (index: index, item: item);
  }

  /// Opens the saved file for download [id] using the platform viewer.
  Future<void> openSavedFile(String id) async {
    final uri = _requireSavedUri(id);
    await _store.openFile(uri: uri);
  }

  /// Shares the saved file for download [id] using the platform share sheet.
  Future<void> shareSavedFile(String id) async {
    final uri = _requireSavedUri(id);
    await _store.shareFile(uri: uri);
  }

  /// Removes all finished downloads and returns their original indices and items.
  List<({int index, DownloadItem item})> removeFinishedEntries() {
    if (_disposed) {
      return const <({int index, DownloadItem item})>[];
    }
    final removed = <({int index, DownloadItem item})>[];
    for (var i = _entries.length - 1; i >= 0; i--) {
      final item = _entries[i].item;
      if (item.isFinished) {
        removed.add((index: i, item: item));
        _preferredFileNames.remove(item.id);
        _fileExistsCache.remove(item.id);
        _entries.removeAt(i);
      }
    }
    if (removed.isEmpty) {
      return const <({int index, DownloadItem item})>[];
    }
    removed.sort((a, b) => a.index.compareTo(b.index));
    _pump(notifyIfIdle: true);
    return removed;
  }

  /// Removes all finished downloads and notifies listeners if the list changed.
  void clearFinished() {
    removeFinishedEntries();
  }

  /// Reinserts previously removed [entries] at their recorded indices and saves.
  void restoreEntries(List<({int index, DownloadItem item})> entries) {
    if (_disposed || entries.isEmpty) {
      return;
    }
    final sorted = <({int index, DownloadItem item})>[...entries]
      ..sort((a, b) => a.index.compareTo(b.index));
    var changed = false;
    for (final entry in sorted) {
      if (_findEntry(entry.item.id) != null) {
        continue;
      }
      final at = entry.index.clamp(0, _entries.length);
      _entries.insert(
        at,
        _ManagedDownload(item: entry.item, cancelToken: CancelToken()),
      );
      _fileExistsCache.remove(entry.item.id);
      changed = true;
    }
    if (changed) {
      _pump(notifyIfIdle: true);
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _saveTimer?.cancel();
    _saveTimer = null;
    _savePending = false;
    unawaited(_actionSubscription?.cancel());
    _actionSubscription = null;
    try {
      WidgetsBinding.instance.removeObserver(this);
    } catch (_) {
      // WidgetsBinding may be uninitialized in plain unit tests.
    }
    for (final entry in _entries) {
      if (entry.item.isActive) {
        entry.cancelToken.cancel();
      }
    }
    final notifications = _notifications;
    if (notifications != null) {
      _foregroundActive = false;
      _resetNotificationProgressState();
      unawaited(_safeNotificationCall(notifications.stopForeground));
      try {
        notifications.dispose();
      } catch (_) {}
    }
    _preferredFileNames.clear();
    _fileExistsCache.clear();
    _fileCheckInFlight.clear();
    super.dispose();
  }

  Future<void> _runDownload(
    String id,
    Uri uri,
    CancelToken cancelToken, {
    DownloadResumeInfo? resume,
  }) async {
    try {
      final result = await _download(
        uri,
        allocateName: (String suggestedName) async {
          return _allocateName(id, suggestedName);
        },
        onProgress: (DownloadProgress progress) {
          _handleProgress(id, progress);
        },
        cancelToken: cancelToken,
        resume: resume,
      );

      if (_disposed || _findEntry(id) == null) {
        await _deleteFileQuietly(result.file);
        return;
      }

      _updateItem(
        id,
        (item) => item.copyWith(
          fileName: result.fileName,
          status: DownloadStatus.saving,
        ),
      );

      final SavedFile saved;
      try {
        saved = await _store.saveToDownloads(
          file: result.file,
          fileName: result.fileName,
          mimeType: result.mimeType,
        );
      } finally {
        await _deleteFileQuietly(result.file);
      }

      if (_disposed) {
        return;
      }

      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.completed,
          receivedBytes: result.bytes,
          totalBytes: item.totalBytes ?? result.bytes,
          savedPath: saved.path,
          savedUri: saved.uri,
          partialPath: null,
          etag: null,
          lastModified: null,
          error: null,
          finishedAt: DateTime.now(),
        ),
      );
    } on DownloadPausedException catch (paused) {
      if (_disposed) {
        return;
      }
      if (_findEntry(id) == null) {
        if (paused.partialPath.isNotEmpty) {
          await _deleteFileQuietly(File(paused.partialPath));
        }
        return;
      }
      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.paused,
          receivedBytes: paused.receivedBytes,
          totalBytes: paused.totalBytes ?? item.totalBytes,
          bytesPerSecond: 0.0,
          partialPath: paused.partialPath.isEmpty ? null : paused.partialPath,
          etag: paused.etag ?? item.etag,
          lastModified: paused.lastModified ?? item.lastModified,
          error: null,
        ),
      );
    } on DownloadCancelledException {
      if (_disposed) {
        return;
      }
      final existingPartial = _findEntry(id)?.item.partialPath;
      if (existingPartial != null && existingPartial.isNotEmpty) {
        await _deleteFileQuietly(File(existingPartial));
      }
      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.cancelled,
          partialPath: null,
          etag: null,
          lastModified: null,
          error: null,
        ),
      );
    } catch (error) {
      if (_disposed) {
        return;
      }
      final existingPartial = _findEntry(id)?.item.partialPath;
      if (existingPartial != null && existingPartial.isNotEmpty) {
        await _deleteFileQuietly(File(existingPartial));
      }
      final message =
          error is DownloadException ? error.message : error.toString();
      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.failed,
          partialPath: null,
          etag: null,
          lastModified: null,
          error: message,
        ),
      );
    }
  }

  String _allocateName(String id, String suggestedName) {
    final preferred = _preferredFileNames[id];
    final candidate =
        (preferred != null && preferred.trim().isNotEmpty)
            ? preferred
            : suggestedName;
    final sanitized = sanitizeFileName(candidate);
    final otherNames = _entries
        .where((entry) => entry.item.id != id)
        .map((entry) => entry.item.fileName);
    final allocated = uniqueFileName(sanitized, otherNames);

    if (!_disposed) {
      final entry = _findEntry(id);
      if (entry != null && entry.item.fileName != allocated) {
        entry.item = entry.item.copyWith(fileName: allocated);
        _notify();
        _scheduleSave(immediate: false);
        _syncNotifications();
      }
    }

    return allocated;
  }

  void _handleProgress(String id, DownloadProgress progress) {
    if (_disposed) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null || entry.item.status != DownloadStatus.downloading) {
      return;
    }
    entry.item = entry.item.copyWith(
      receivedBytes: progress.receivedBytes,
      totalBytes: progress.totalBytes,
      bytesPerSecond: progress.bytesPerSecond,
    );
    _notify();
    _scheduleSave(immediate: false);
    _syncNotifications();
  }

  void _updateItem(
    String id,
    DownloadItem Function(DownloadItem current) transform,
  ) {
    if (_disposed) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null) {
      return;
    }
    final prevStatus = entry.item.status;
    entry.item = transform(entry.item);
    final updated = entry.item;
    if (!updated.isActive && updated.status != DownloadStatus.queued) {
      _preferredFileNames.remove(id);
    }
    final statusChanged = !identical(prevStatus, updated.status);
    final toLaunch = (statusChanged && !updated.isActive)
        ? _promoteQueuedEntries()
        : const <_QueuedLaunch>[];
    _notify();
    if (statusChanged) {
      _scheduleSave(immediate: true);
    }
    _syncNotifications(
      finishedItem: statusChanged ? updated : null,
    );
    _launchDownloads(toLaunch);
  }

  void _pump({bool notifyIfIdle = false}) {
    if (_disposed) {
      return;
    }
    final toLaunch = _promoteQueuedEntries();
    if (toLaunch.isEmpty && !notifyIfIdle) {
      return;
    }
    _notify();
    _scheduleSave(immediate: true);
    _syncNotifications();
    _launchDownloads(toLaunch);
  }

  List<_QueuedLaunch> _promoteQueuedEntries() {
    var activeCount = _entries.where((entry) => entry.item.isActive).length;
    final toLaunch = <_QueuedLaunch>[];
    for (final entry in _entries) {
      final cap = _maxConcurrent;
      if (cap != null && activeCount >= cap) {
        break;
      }
      if (entry.item.status != DownloadStatus.queued) {
        continue;
      }
      final current = entry.item;
      final uri = Uri.tryParse(current.url);
      if (uri == null) {
        continue;
      }
      final partialPath = current.partialPath;
      final resumeInfo = (partialPath != null && partialPath.isNotEmpty)
          ? DownloadResumeInfo(
              partialPath: partialPath,
              receivedBytes: current.receivedBytes,
              etag: current.etag,
              lastModified: current.lastModified,
            )
          : null;
      final cancelToken = CancelToken();
      entry.cancelToken = cancelToken;
      entry.item = current.copyWith(
        bytesPerSecond: 0.0,
        status: DownloadStatus.downloading,
        error: null,
      );
      activeCount++;
      toLaunch.add((
        id: current.id,
        uri: uri,
        cancelToken: cancelToken,
        resume: resumeInfo,
      ));
    }
    return toLaunch;
  }

  void _launchDownloads(List<_QueuedLaunch> launches) {
    if (launches.isEmpty || _disposed) {
      return;
    }
    final notifications = _notifications;
    if (notifications != null && !_permissionRequested) {
      _permissionRequested = true;
      unawaited(_safeNotificationCall(notifications.ensurePermission));
    }
    for (final launch in launches) {
      unawaited(
        _runDownload(
          launch.id,
          launch.uri,
          launch.cancelToken,
          resume: launch.resume,
        ),
      );
    }
  }

  void _handleNotificationAction(DownloadNotificationAction action) {
    if (_disposed) {
      return;
    }
    switch (action.type) {
      case DownloadNotificationActionType.pause:
        final id = action.downloadId;
        if (id != null) {
          pause(id);
        }
      case DownloadNotificationActionType.resume:
        final id = action.downloadId;
        if (id != null) {
          resume(id);
        }
      case DownloadNotificationActionType.cancel:
        final id = action.downloadId;
        if (id != null) {
          cancel(id);
        }
      case DownloadNotificationActionType.retry:
        final id = action.downloadId;
        if (id != null) {
          retry(id);
        }
      case DownloadNotificationActionType.pauseAll:
        final ids = _entries
            .where((entry) => entry.item.status == DownloadStatus.downloading)
            .map((entry) => entry.item.id)
            .toList(growable: false);
        for (final id in ids) {
          pause(id);
        }
      case DownloadNotificationActionType.cancelAll:
        final ids = _entries
            .where((entry) => entry.item.isActive)
            .map((entry) => entry.item.id)
            .toList(growable: false);
        for (final id in ids) {
          cancel(id);
        }
    }
  }

  void _syncNotifications({DownloadItem? finishedItem}) {
    final notifications = _notifications;
    if (notifications == null || _disposed) {
      return;
    }

    if (finishedItem != null) {
      if (finishedItem.status == DownloadStatus.completed) {
        unawaited(
          _safeNotificationCall(
            () => notifications.showFinished(
              downloadId: finishedItem.id,
              fileName: finishedItem.fileName,
              success: true,
            ),
          ),
        );
      } else if (finishedItem.status == DownloadStatus.failed) {
        unawaited(
          _safeNotificationCall(
            () => notifications.showFinished(
              downloadId: finishedItem.id,
              fileName: finishedItem.fileName,
              success: false,
              error: finishedItem.error,
            ),
          ),
        );
      }
    }

    final activeEntries =
        _entries.where((entry) => entry.item.isActive).toList(growable: false);
    final activeCount = activeEntries.length;

    if (activeCount == 0) {
      if (_foregroundActive) {
        _foregroundActive = false;
        _resetNotificationProgressState();
        unawaited(_safeNotificationCall(notifications.stopForeground));
      }
      return;
    }

    final startedNow = !_foregroundActive;
    if (startedNow) {
      _foregroundActive = true;
      unawaited(_safeNotificationCall(notifications.startForeground));
    }

    final now = _clock();
    if (activeCount == 1) {
      final single = activeEntries.single.item;
      final fraction = single.fraction;
      final percent =
          fraction == null ? null : (fraction * 100).round().clamp(0, 100);
      final subtitle = _singleNotificationSubtitle(single);

      final statusChanged = startedNow ||
          _lastNotifiedActiveCount != 1 ||
          _lastNotifiedSingleId != single.id ||
          _lastNotifiedSingleStatus != single.status ||
          _lastNotifiedSingleFileName != single.fileName;

      if (!statusChanged) {
        final lastAt = _lastNotificationUpdateAt;
        if (lastAt != null &&
            now.difference(lastAt) < const Duration(seconds: 1)) {
          return;
        }
        final percentChanged = percent != null
            ? (_lastNotifiedPercent == null ||
                (percent - _lastNotifiedPercent!).abs() >= 1)
            : (_lastNotifiedPercent != null ||
                subtitle != _lastNotifiedSubtitle);
        if (!percentChanged) {
          return;
        }
      }

      _lastNotificationUpdateAt = now;
      _lastNotifiedActiveCount = 1;
      _lastNotifiedSingleId = single.id;
      _lastNotifiedSingleFileName = single.fileName;
      _lastNotifiedSingleStatus = single.status;
      _lastNotifiedPercent = percent;
      _lastNotifiedSubtitle = subtitle;

      unawaited(
        _safeNotificationCall(
          () => notifications.updateProgress(
            activeCount: 1,
            singleId: single.id,
            singleFileName: single.fileName,
            percent: percent,
            subtitle: subtitle,
          ),
        ),
      );
    } else {
      final subtitle = '$activeCount downloads';
      final statusChanged = startedNow ||
          _lastNotifiedActiveCount != activeCount ||
          _lastNotifiedSingleId != null;

      if (!statusChanged) {
        return;
      }

      _lastNotificationUpdateAt = now;
      _lastNotifiedActiveCount = activeCount;
      _lastNotifiedSingleId = null;
      _lastNotifiedSingleFileName = null;
      _lastNotifiedSingleStatus = null;
      _lastNotifiedPercent = null;
      _lastNotifiedSubtitle = subtitle;

      unawaited(
        _safeNotificationCall(
          () => notifications.updateProgress(
            activeCount: activeCount,
            singleId: null,
            singleFileName: null,
            percent: null,
            subtitle: subtitle,
          ),
        ),
      );
    }
  }

  void _resetNotificationProgressState() {
    _lastNotificationUpdateAt = null;
    _lastNotifiedPercent = null;
    _lastNotifiedActiveCount = 0;
    _lastNotifiedSingleId = null;
    _lastNotifiedSingleFileName = null;
    _lastNotifiedSingleStatus = null;
    _lastNotifiedSubtitle = null;
  }

  Future<void> _safeNotificationCall(FutureOr<dynamic> Function() call) async {
    try {
      await call();
    } catch (_) {
      // Notification platform failures must never disrupt downloads.
    }
  }

  static String? _singleNotificationSubtitle(DownloadItem item) {
    if (item.status == DownloadStatus.saving) {
      return 'Saving...';
    }
    final speed = item.bytesPerSecond;
    if (!speed.isFinite || speed <= 0) {
      return null;
    }
    return _formatSpeed(speed);
  }

  static String _formatSpeed(double bytesPerSecond) {
    const int kb = 1024;
    const int mb = 1024 * 1024;
    const int gb = 1024 * 1024 * 1024;
    if (bytesPerSecond < kb) {
      return '${bytesPerSecond.round()} B/s';
    }
    if (bytesPerSecond < mb) {
      return '${(bytesPerSecond / kb).toStringAsFixed(1)} KB/s';
    }
    if (bytesPerSecond < gb) {
      return '${(bytesPerSecond / mb).toStringAsFixed(1)} MB/s';
    }
    return '${(bytesPerSecond / gb).toStringAsFixed(1)} GB/s';
  }

  String _requireSavedUri(String id) {
    final entry = _findEntry(id);
    final uri = entry?.item.savedUri;
    if (uri == null || uri.trim().isEmpty) {
      throw const DownloadStorageException(
        'No saved file is available for this download.',
      );
    }
    return uri;
  }

  _ManagedDownload? _findEntry(String id) {
    for (final entry in _entries) {
      if (entry.item.id == id) {
        return entry;
      }
    }
    return null;
  }

  Future<void> _deleteFileQuietly(File file) async {
    try {
      if (await file.exists()) {
        await file.delete();
      }
    } catch (_) {
      // Best-effort temp cleanup.
    }
  }

  void _deletePathSyncQuietly(String? path) {
    if (path == null || path.isEmpty) {
      return;
    }
    try {
      final file = File(path);
      if (file.existsSync()) {
        file.deleteSync();
      }
    } catch (_) {
      // Best-effort temp cleanup.
    }
  }

  void _scheduleSave({required bool immediate}) {
    final ss = _stateStore;
    if (ss == null || ss.isReadOnly) {
      return;
    }
    if (immediate) {
      unawaited(_writeNow());
      return;
    }
    final now = DateTime.now();
    if (_lastWriteAt == null ||
        now.difference(_lastWriteAt!) >= const Duration(seconds: 1)) {
      unawaited(_writeNow());
      return;
    }
    if (_savePending) {
      return;
    }
    _savePending = true;
    _saveTimer?.cancel();
    _saveTimer = Timer(const Duration(seconds: 1), () {
      _savePending = false;
      unawaited(_writeNow());
    });
  }

  Future<void> _writeNow() async {
    final ss = _stateStore;
    if (ss == null) {
      return;
    }
    _saveTimer?.cancel();
    _savePending = false;
    _lastWriteAt = DateTime.now();
    _trimToCap();
    await ss.updateDownloads(
      _entries.map((entry) => _toStored(entry.item)).toList(growable: false),
    );
  }

  void _trimToCap() {
    final stored = enforceDownloadCap(
      _entries.map((entry) => _toStored(entry.item)).toList(growable: false),
    );
    if (stored.length < _entries.length) {
      final keepIds = stored.map((item) => item.id).toSet();
      _entries.removeWhere((entry) => !keepIds.contains(entry.item.id));
      _preferredFileNames.removeWhere((id, _) => !keepIds.contains(id));
    }
  }

  Future<void> _cleanupTempFiles() async {
    try {
      final dir = await _store.temporaryDirectory();
      if (!await dir.exists()) {
        return;
      }
      final keepPaths = _entries
          .where(
            (entry) =>
                entry.item.status == DownloadStatus.paused &&
                entry.item.partialPath != null &&
                entry.item.partialPath!.isNotEmpty,
          )
          .map((entry) => p.canonicalize(entry.item.partialPath!))
          .toSet();
      await for (final entity in dir.list(followLinks: false)) {
        if (entity is File && !keepPaths.contains(p.canonicalize(entity.path))) {
          try {
            await entity.delete();
          } catch (_) {}
        }
      }
    } catch (_) {}
  }

  StoredDownload _toStored(DownloadItem item) {
    final category = gFileCategoryLabel(classifyFileExtension(item.fileName));
    return StoredDownload(
      id: item.id,
      url: item.url,
      fileName: item.fileName,
      category: category,
      status: item.status.name,
      receivedBytes: item.receivedBytes,
      totalBytes: item.totalBytes,
      savedPath: item.savedPath,
      savedUri: item.savedUri,
      partialPath: item.partialPath,
      etag: item.etag,
      lastModified: item.lastModified,
      error: item.error,
      startedAt: item.startedAt?.toIso8601String(),
      finishedAt: item.finishedAt?.toIso8601String(),
    );
  }

  static (DownloadStatus, bool) _statusFromStored(String rawStatus) {
    try {
      return (DownloadStatus.values.byName(rawStatus), true);
    } catch (_) {
      return (DownloadStatus.failed, false);
    }
  }

  static DateTime? _parseIso(String? raw) {
    if (raw == null || raw.isEmpty) {
      return null;
    }
    return DateTime.tryParse(raw);
  }

  static int _idSuffix(String id) {
    final dash = id.lastIndexOf('-');
    if (dash == -1 || dash + 1 >= id.length) {
      return int.tryParse(id) ?? 0;
    }
    return int.tryParse(id.substring(dash + 1)) ?? 0;
  }

  void _notify() {
    if (!_disposed) {
      notifyListeners();
    }
  }
}
