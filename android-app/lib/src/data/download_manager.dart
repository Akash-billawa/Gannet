import 'dart:async';
import 'dart:io';

import 'package:flutter/foundation.dart';

import '../core/download_engine.dart';
import '../core/download_models.dart';
import '../core/url_utils.dart';
import 'download_store.dart';

/// Lifecycle states for a managed download item.
enum DownloadStatus { downloading, saving, completed, failed, cancelled }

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
    this.error,
  });

  final String id;
  final String url;
  final String fileName;
  final int receivedBytes;
  final int? totalBytes;
  final double bytesPerSecond;
  final DownloadStatus status;
  final String? savedPath;
  final String? error;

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
    Object? error = _unset,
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
      error: identical(error, _unset) ? this.error : error as String?,
    );
  }
}

/// Function signature matching [DownloadEngine.download] for injectable download runners.
typedef DownloadRunner = Future<DownloadResult> Function(
  Uri uri, {
  required FileNameAllocator allocateName,
  void Function(DownloadProgress)? onProgress,
  CancelToken? cancelToken,
});

class _ManagedDownload {
  _ManagedDownload({
    required this.item,
    required this.cancelToken,
  });

  DownloadItem item;
  final CancelToken cancelToken;
}

/// Coordinates active and finished downloads, filename de-duplication, and saving.
class DownloadManager extends ChangeNotifier {
  DownloadManager({
    required DownloadRunner download,
    required DownloadStore store,
  })  : _download = download,
        _store = store;

  final DownloadRunner _download;
  final DownloadStore _store;
  final List<_ManagedDownload> _entries = <_ManagedDownload>[];
  final Map<String, String> _preferredFileNames = <String, String>{};

  int _nextId = 0;
  bool _disposed = false;

  /// Unmodifiable snapshot of all tracked downloads in insertion order.
  List<DownloadItem> get items =>
      List<DownloadItem>.unmodifiable(_entries.map((entry) => entry.item));

  /// Whether any tracked download has finished.
  bool get hasFinished => _entries.any((entry) => entry.item.isFinished);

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
      status: DownloadStatus.downloading,
    );
    final cancelToken = CancelToken();

    _entries.add(_ManagedDownload(item: initialItem, cancelToken: cancelToken));
    _notify();
    unawaited(_runDownload(id, normalizedUri, cancelToken));

    return initialItem;
  }

  /// Requests cancellation of an active downloading item by [id].
  void cancel(String id) {
    if (_disposed) {
      return;
    }
    final entry = _findEntry(id);
    if (entry == null || entry.item.status != DownloadStatus.downloading) {
      return;
    }
    entry.cancelToken.cancel();
  }

  /// Removes all finished downloads and notifies listeners if the list changed.
  void clearFinished() {
    if (_disposed) {
      return;
    }
    final beforeCount = _entries.length;
    _entries.removeWhere((entry) {
      if (entry.item.isFinished) {
        _preferredFileNames.remove(entry.item.id);
        return true;
      }
      return false;
    });
    if (_entries.length != beforeCount) {
      _notify();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    for (final entry in _entries) {
      if (entry.item.isActive) {
        entry.cancelToken.cancel();
      }
    }
    _preferredFileNames.clear();
    super.dispose();
  }

  Future<void> _runDownload(
    String id,
    Uri uri,
    CancelToken cancelToken,
  ) async {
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
      );

      if (_disposed) {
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

      final String savedPath;
      try {
        savedPath = await _store.saveToDownloads(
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
          savedPath: savedPath,
          error: null,
        ),
      );
    } on DownloadCancelledException {
      if (_disposed) {
        return;
      }
      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.cancelled,
          error: null,
        ),
      );
    } catch (error) {
      if (_disposed) {
        return;
      }
      final message =
          error is DownloadException ? error.message : error.toString();
      _updateItem(
        id,
        (item) => item.copyWith(
          status: DownloadStatus.failed,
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
    entry.item = transform(entry.item);
    if (!entry.item.isActive) {
      _preferredFileNames.remove(id);
    }
    _notify();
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

  void _notify() {
    if (!_disposed) {
      notifyListeners();
    }
  }
}
