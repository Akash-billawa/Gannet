import 'dart:io';

import 'package:flutter/services.dart';
import 'package:path_provider/path_provider.dart';

import '../core/url_utils.dart';

/// Abstraction for temporary directory access and saving downloads to device storage.
abstract class DownloadStore {
  Future<Directory> temporaryDirectory();

  Future<String> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  });
}

/// Exception thrown when download storage operations fail.
class DownloadStorageException implements Exception {
  const DownloadStorageException(this.message);

  final String message;

  @override
  String toString() => 'DownloadStorageException: $message';
}

/// [DownloadStore] implementation backed by `path_provider` and the
/// `com.rea.readm/storage` platform channel.
class PlatformDownloadStore implements DownloadStore {
  const PlatformDownloadStore({
    MethodChannel channel = const MethodChannel('com.rea.readm/storage'),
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
  Future<String> saveToDownloads({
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

    try {
      final result = await _channel.invokeMethod<dynamic>(
        'saveToDownloads',
        <String, dynamic>{
          'tempPath': file.path,
          'fileName': safeName,
          'mimeType': resolvedMimeType,
        },
      );
      if (result is! String || result.trim().isEmpty) {
        throw const DownloadStorageException(
          'Platform storage returned an empty download path.',
        );
      }
      return result;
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
        'Failed to save file to Downloads (${error.code}).',
      );
    }
  }
}
