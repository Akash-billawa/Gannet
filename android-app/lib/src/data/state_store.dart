import 'dart:convert';
import 'dart:io';

import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';

/// Function signature for atomically replacing a state file with a temp file.
typedef StateFileRename = Future<void> Function(File from, File to);

/// Serializable snapshot of a download record persisted in [GannetState].
class StoredDownload {
  const StoredDownload({
    required this.id,
    required this.url,
    required this.fileName,
    required this.category,
    required this.status,
    this.receivedBytes = 0,
    this.totalBytes,
    this.savedPath,
    this.savedUri,
    this.error,
    this.startedAt,
    this.finishedAt,
    this.partialPath,
    this.etag,
    this.lastModified,
  });

  /// Creates a [StoredDownload] from decoded JSON, defaulting missing optionals.
  factory StoredDownload.fromJson(Map<String, dynamic> json) {
    return StoredDownload(
      id: _asString(json['id']) ?? '',
      url: _asString(json['url']) ?? '',
      fileName: _asString(json['fileName']) ?? '',
      category: _asString(json['category']) ?? '',
      status: _asString(json['status']) ?? '',
      receivedBytes: _asInt(json['receivedBytes']) ?? 0,
      totalBytes: _asInt(json['totalBytes']),
      savedPath: _asString(json['savedPath']),
      savedUri: _asString(json['savedUri']),
      error: _asString(json['error']),
      startedAt: _asString(json['startedAt']),
      finishedAt: _asString(json['finishedAt']),
      partialPath: _asString(json['partialPath']),
      etag: _asString(json['etag']),
      lastModified: _asString(json['lastModified']),
    );
  }

  final String id;
  final String url;
  final String fileName;
  final String category;
  final String status;
  final int receivedBytes;
  final int? totalBytes;
  final String? savedPath;
  final String? savedUri;
  final String? error;
  final String? startedAt;
  final String? finishedAt;
  final String? partialPath;
  final String? etag;
  final String? lastModified;

  /// Converts this record into a JSON-encodable map.
  Map<String, dynamic> toJson() {
    return <String, dynamic>{
      'id': id,
      'url': url,
      'fileName': fileName,
      'category': category,
      'status': status,
      'receivedBytes': receivedBytes,
      'totalBytes': totalBytes,
      'savedPath': savedPath,
      'savedUri': savedUri,
      'error': error,
      'startedAt': startedAt,
      'finishedAt': finishedAt,
      'partialPath': partialPath,
      'etag': etag,
      'lastModified': lastModified,
    };
  }

  static String? _asString(dynamic value) => value is String ? value : null;

  static int? _asInt(dynamic value) {
    if (value is int) {
      return value;
    }
    if (value is num) {
      return value.toInt();
    }
    return null;
  }
}

/// Top-level persisted Gannet state document.
class GannetState {
  GannetState({
    this.schemaVersion = 1,
    this.appearance,
    this.updateDismissedVersion,
    this.maxConcurrentDownloads,
    List<StoredDownload>? downloads,
  }) : downloads = downloads ?? <StoredDownload>[];

  int schemaVersion;
  String? appearance;
  String? updateDismissedVersion;
  int? maxConcurrentDownloads;
  List<StoredDownload> downloads;
}

/// Returns a new list capped at [cap] entries by dropping oldest finished items
/// first (`status` not `queued`, `downloading`, `saving`, or `paused`), never
/// mutating [list].
List<StoredDownload> enforceDownloadCap(
  List<StoredDownload> list, {
  int cap = 500,
}) {
  final result = List<StoredDownload>.of(list);
  while (result.length > cap) {
    var oldestIndex = -1;
    var oldestKey = '';
    for (var i = 0; i < result.length; i++) {
      final entry = result[i];
      if (entry.status == 'queued' ||
          entry.status == 'downloading' ||
          entry.status == 'saving' ||
          entry.status == 'paused') {
        continue;
      }
      final key = entry.finishedAt ?? entry.startedAt ?? '';
      if (oldestIndex == -1 || key.compareTo(oldestKey) < 0) {
        oldestIndex = i;
        oldestKey = key;
      }
    }
    if (oldestIndex == -1) {
      break;
    }
    result.removeAt(oldestIndex);
  }
  return result;
}

/// Atomic JSON persistence store for Gannet appearance and download history.
class StateStore {
  StateStore({
    Future<Directory> Function()? directoryProvider,
    this.fileName = 'gannet_state.json',
    StateFileRename? renameFile,
    DateTime Function()? clock,
  })  : _directoryProvider = directoryProvider,
        _renameFile = renameFile ?? _defaultRename,
        _clock = clock ?? DateTime.now;

  final Future<Directory> Function()? _directoryProvider;
  final String fileName;
  final StateFileRename _renameFile;
  final DateTime Function() _clock;

  GannetState _state = GannetState();
  bool _isReadOnly = false;
  bool _loaded = false;
  Future<GannetState>? _inFlightLoad;
  Future<void> _saveQueue = Future<void>.value();

  /// Current in-memory state snapshot.
  GannetState get current => _state;

  /// Whether disk writes are disabled because a newer schema version was found.
  bool get isReadOnly => _isReadOnly;

  /// Loads and memoizes state from disk, recovering corrupt files safely.
  Future<GannetState> load() async {
    if (_loaded) {
      return _state;
    }
    final existing = _inFlightLoad;
    if (existing != null) {
      return existing;
    }
    final future = _loadInternal();
    _inFlightLoad = future;
    try {
      return await future;
    } finally {
      _inFlightLoad = null;
    }
  }

  /// Atomically writes [current] to disk unless [isReadOnly] is true.
  Future<bool> save() {
    final next = _saveQueue.then((_) => _performSave());
    _saveQueue = next.then((_) {}, onError: (_) {});
    return next;
  }

  /// Replaces persisted downloads (enforcing the cap) and saves to disk.
  Future<void> updateDownloads(List<StoredDownload> downloads) async {
    if (_isReadOnly) {
      return;
    }
    _state.downloads = enforceDownloadCap(downloads);
    await save();
  }

  /// Updates persisted appearance mode and saves to disk.
  Future<void> updateAppearance(String? mode) async {
    if (_isReadOnly) {
      return;
    }
    _state.appearance = mode;
    await save();
  }

  /// Updates persisted dismissed update version and saves to disk.
  Future<void> updateUpdateDismissedVersion(String? version) async {
    if (_isReadOnly) {
      return;
    }
    _state.updateDismissedVersion = version;
    await save();
  }

  /// Updates persisted max concurrent downloads limit and saves to disk.
  Future<void> updateMaxConcurrentDownloads(int? value) async {
    if (_isReadOnly) {
      return;
    }
    _state.maxConcurrentDownloads =
        (value != null && value >= 1 && value <= 3) ? value : null;
    await save();
  }

  Future<GannetState> _loadInternal() async {
    final dir = await _resolveDirectory();
    final file = File(p.join(dir.path, fileName));
    if (!await file.exists()) {
      _state = GannetState();
      _isReadOnly = false;
      _loaded = true;
      return _state;
    }

    try {
      final raw = await file.readAsString();
      final decoded = jsonDecode(raw);
      if (decoded is! Map<String, dynamic>) {
        throw const FormatException('State root must be a JSON object.');
      }

      final rawVersion = decoded['version'];
      if (rawVersion is! int) {
        throw const FormatException('State version must be an integer.');
      }
      if (rawVersion > 1) {
        _state = GannetState();
        _isReadOnly = true;
        _loaded = true;
        return _state;
      }
      if (rawVersion != 1) {
        throw FormatException('Unsupported state version: $rawVersion');
      }

      final rawAppearance = decoded['appearance'];
      if (rawAppearance != null && rawAppearance is! String) {
        throw const FormatException('Appearance must be a string or null.');
      }

      final rawUpdateDismissedVersion = decoded['updateDismissedVersion'];
      if (rawUpdateDismissedVersion != null &&
          rawUpdateDismissedVersion is! String) {
        throw const FormatException(
          'updateDismissedVersion must be a string or null.',
        );
      }

      final rawMaxConcurrent = decoded['maxConcurrentDownloads'];
      final int? maxConcurrentDownloads;
      if (rawMaxConcurrent is int &&
          rawMaxConcurrent >= 1 &&
          rawMaxConcurrent <= 3) {
        maxConcurrentDownloads = rawMaxConcurrent;
      } else {
        maxConcurrentDownloads = null;
      }

      final rawDownloads = decoded['downloads'];
      if (rawDownloads is! List) {
        throw const FormatException('Downloads must be a list.');
      }

      final downloads = <StoredDownload>[];
      for (final entry in rawDownloads) {
        if (entry is Map<String, dynamic>) {
          downloads.add(StoredDownload.fromJson(entry));
        } else if (entry is Map) {
          downloads.add(
            StoredDownload.fromJson(Map<String, dynamic>.from(entry)),
          );
        } else {
          throw const FormatException('Download entry must be a JSON object.');
        }
      }

      _state = GannetState(
        schemaVersion: 1,
        appearance: rawAppearance as String?,
        updateDismissedVersion: rawUpdateDismissedVersion as String?,
        maxConcurrentDownloads: maxConcurrentDownloads,
        downloads: downloads,
      );
      _isReadOnly = false;
      _loaded = true;
      return _state;
    } catch (_) {
      await _quarantineCorruptFile(dir, file);
      _state = GannetState();
      _isReadOnly = false;
      _loaded = true;
      return _state;
    }
  }

  Future<bool> _performSave() async {
    if (_isReadOnly) {
      return false;
    }
    File? tmpFile;
    try {
      final dir = await _resolveDirectory();
      final targetFile = File(p.join(dir.path, fileName));
      tmpFile = File(p.join(dir.path, '$fileName.tmp'));
      await tmpFile.parent.create(recursive: true);

      final payload = jsonEncode(<String, dynamic>{
        'version': 1,
        'appearance': _state.appearance,
        'updateDismissedVersion': _state.updateDismissedVersion,
        'maxConcurrentDownloads': _state.maxConcurrentDownloads,
        'downloads': _state.downloads
            .map((download) => download.toJson())
            .toList(growable: false),
      });
      await tmpFile.writeAsString(payload, flush: true);
      await _renameFile(tmpFile, targetFile);
      return true;
    } catch (_) {
      if (tmpFile != null) {
        try {
          if (await tmpFile.exists()) {
            await tmpFile.delete();
          }
        } catch (_) {}
      }
      return false;
    }
  }

  Future<void> _quarantineCorruptFile(Directory dir, File file) async {
    try {
      if (!await file.exists()) {
        return;
      }
      final base = fileName.endsWith('.json')
          ? fileName.substring(0, fileName.length - 5)
          : fileName;
      final corruptName = '$base.corrupt-${_formatTimestamp(_clock())}.json';
      await file.rename(p.join(dir.path, corruptName));
    } catch (_) {
      // Best-effort quarantine of corrupt state files.
    }
  }

  Future<Directory> _resolveDirectory() {
    final provider = _directoryProvider;
    if (provider != null) {
      return provider();
    }
    return getApplicationSupportDirectory();
  }

  static Future<void> _defaultRename(File from, File to) async {
    await from.rename(to.path);
  }

  static String _formatTimestamp(DateTime dt) {
    final y = dt.year.toString().padLeft(4, '0');
    final m = dt.month.toString().padLeft(2, '0');
    final d = dt.day.toString().padLeft(2, '0');
    final hh = dt.hour.toString().padLeft(2, '0');
    final mm = dt.minute.toString().padLeft(2, '0');
    final ss = dt.second.toString().padLeft(2, '0');
    return '$y$m$d$hh$mm$ss';
  }
}
