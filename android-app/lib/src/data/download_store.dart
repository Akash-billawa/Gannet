import 'dart:io';

import 'package:flutter/services.dart';
import 'package:path_provider/path_provider.dart';

import '../core/url_utils.dart';

/// Result of committing a downloaded file into device storage.
class SavedFile {
  const SavedFile({required this.path, this.uri});

  final String path;
  final String? uri;
}

/// Abstraction for temporary directory access and saving downloads to device storage.
abstract class DownloadStore {
  Future<Directory> temporaryDirectory();

  Future<SavedFile> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  });

  Future<void> openFile({required String uri, String? mimeType});

  Future<void> shareFile({required String uri, String? mimeType});

  Future<void> shareText(String text);

  Future<bool> fileExists(String uri);
}

/// Exception thrown when download storage operations fail.
class DownloadStorageException implements Exception {
  const DownloadStorageException(this.message);

  final String message;

  @override
  String toString() => 'DownloadStorageException: $message';
}

/// [DownloadStore] implementation backed by `path_provider` and the
/// `com.gannet.downloader/storage` platform channel.
class PlatformDownloadStore implements DownloadStore {
  const PlatformDownloadStore({
    MethodChannel channel = const MethodChannel('com.gannet.downloader/storage'),
    Future<Directory> Function()? temporaryDirectoryProvider,
  })  : _channel = channel,
        _temporaryDirectoryProvider = temporaryDirectoryProvider;

  static const String _defaultMimeType = 'application/octet-stream';

  final MethodChannel _channel;
  final Future<Directory> Function()? _temporaryDirectoryProvider;

  @override
  Future<Directory> temporaryDirectory() {
    final provider = _temporaryDirectoryProvider;
    if (provider != null) {
      return provider();
    }
    return getTemporaryDirectory();
  }

  @override
  Future<SavedFile> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  }) async {
    if (!await file.exists()) {
      throw DownloadStorageException(
        'Source file does not exist: ${file.path}',
      );
    }

    final safeName = sanitizeFileName(fileName);
    final resolvedMimeType =
        (mimeType == null || mimeType.trim().isEmpty)
            ? _defaultMimeType
            : mimeType;

    final result = await _invokeStorageMethod(
      'saveToDownloads',
      <String, dynamic>{
        'tempPath': file.path,
        'fileName': safeName,
        'mimeType': resolvedMimeType,
      },
      fallbackAction: 'save file to Downloads',
    );
    return _parseSavedFile(result);
  }

  @override
  Future<void> openFile({required String uri, String? mimeType}) async {
    if (uri.trim().isEmpty) {
      throw const DownloadStorageException('File URI must not be empty.');
    }
    await _invokeStorageMethod(
      'openFile',
      <String, dynamic>{
        'uri': uri,
        'mimeType': mimeType,
      },
      fallbackAction: 'open file',
    );
  }

  @override
  Future<void> shareFile({required String uri, String? mimeType}) async {
    if (uri.trim().isEmpty) {
      throw const DownloadStorageException('File URI must not be empty.');
    }
    await _invokeStorageMethod(
      'shareFile',
      <String, dynamic>{
        'uri': uri,
        'mimeType': mimeType,
      },
      fallbackAction: 'share file',
    );
  }

  @override
  Future<void> shareText(String text) async {
    if (text.trim().isEmpty) {
      throw const DownloadStorageException('Share text must not be empty.');
    }
    await _invokeStorageMethod(
      'shareText',
      <String, dynamic>{
        'text': text,
      },
      fallbackAction: 'share text',
    );
  }

  @override
  Future<bool> fileExists(String uri) async {
    try {
      return await _channel.invokeMethod<bool>(
            'fileExists',
            <String, dynamic>{'uri': uri},
          ) ??
          false;
    } catch (_) {
      return false;
    }
  }

  Future<dynamic> _invokeStorageMethod(
    String method,
    Map<String, dynamic> arguments, {
    required String fallbackAction,
  }) async {
    try {
      return await _channel.invokeMethod<dynamic>(method, arguments);
    } on MissingPluginException catch (error) {
      throw DownloadStorageException(
        'Download storage plugin is unavailable: ${error.message ?? error}',
      );
    } on PlatformException catch (error) {
      final detail = error.message;
      if (detail != null && detail.trim().isNotEmpty) {
        throw DownloadStorageException(detail);
      }
      throw DownloadStorageException(
        'Failed to $fallbackAction (${error.code}).',
      );
    }
  }

  SavedFile _parseSavedFile(dynamic result) {
    if (result is String && result.trim().isNotEmpty) {
      return SavedFile(path: result);
    }
    if (result is Map) {
      final rawPath = result['path'];
      if (rawPath is String && rawPath.trim().isNotEmpty) {
        final rawUri = result['uri'];
        if (rawUri == null) {
          return SavedFile(path: rawPath);
        }
        if (rawUri is String) {
          final normalizedUri = rawUri.trim().isEmpty ? null : rawUri;
          return SavedFile(path: rawPath, uri: normalizedUri);
        }
      }
    }
    throw const DownloadStorageException(
      'Platform storage returned an empty download path.',
    );
  }
}
