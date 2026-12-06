import 'dart:io';

import 'package:path/path.dart' as p;

import 'download_models.dart';
import 'url_utils.dart';

typedef FileNameAllocator = Future<String> Function(String suggestedName);
typedef TempDirectoryProvider = Future<Directory> Function();

/// Platform-independent HTTP/HTTPS file download engine.
class DownloadEngine {
  DownloadEngine({
    HttpClient Function()? httpClientFactory,
    required TempDirectoryProvider tempDirectoryProvider,
    Duration progressInterval = const Duration(milliseconds: 100),
  })  : _httpClientFactory = httpClientFactory ?? HttpClient.new,
        _tempDirectoryProvider = tempDirectoryProvider,
        _progressInterval = progressInterval;

  static const int _chunkProgressThresholdBytes = 256 * 1024;
  static const String _userAgent = 'Gannet/1.0';

  final HttpClient Function() _httpClientFactory;
  final TempDirectoryProvider _tempDirectoryProvider;
  final Duration _progressInterval;

  /// Downloads [uri] into a file under [_tempDirectoryProvider] using
  /// [allocateName] to choose the final file name.
  Future<DownloadResult> download(
    Uri uri, {
    required FileNameAllocator allocateName,
    void Function(DownloadProgress)? onProgress,
    CancelToken? cancelToken,
  }) async {
    _validateDownloadUri(uri);
    cancelToken?.throwIfCancelled();

    final client = _httpClientFactory();
    client.connectionTimeout = const Duration(seconds: 20);
    client.idleTimeout = const Duration(seconds: 30);
    client.autoUncompress = false;

    try {
      final request = await client.getUrl(uri);
      request.followRedirects = true;
      request.maxRedirects = 5;
      request.headers.set(HttpHeaders.acceptEncodingHeader, 'identity');
      request.headers.set(HttpHeaders.userAgentHeader, _userAgent);

      cancelToken?.throwIfCancelled();
      final response = await request.close();

      if (response.statusCode < 200 || response.statusCode > 299) {
        final reason = response.reasonPhrase.trim();
        final suffix = reason.isEmpty ? '' : ' $reason';
        throw DownloadException('HTTP ${response.statusCode}$suffix');
      }

      final contentDisposition = response.headers.value('content-disposition');
      final suggestedName = fileNameFromHeaders(
        contentDisposition: contentDisposition,
        url: uri,
      );

      final allocatedName = await allocateName(suggestedName);
      _validateAllocatedName(allocatedName);
      cancelToken?.throwIfCancelled();

      final tempDir = await _tempDirectoryProvider();
      if (!await tempDir.exists()) {
        await tempDir.create(recursive: true);
      }

      final targetFile = File(p.join(tempDir.path, allocatedName));
      final totalBytes =
          response.contentLength >= 0 ? response.contentLength : null;
      final mimeType = _extractMimeType(response.headers);

      final receivedBytes = await _streamResponseToFile(
        response: response,
        targetFile: targetFile,
        totalBytes: totalBytes,
        onProgress: onProgress,
        cancelToken: cancelToken,
      );

      return DownloadResult(
        file: targetFile,
        fileName: allocatedName,
        mimeType: mimeType,
        bytes: receivedBytes,
      );
    } on DownloadException {
      rethrow;
    } catch (error) {
      throw DownloadException('Download failed: $error');
    } finally {
      client.close(force: true);
    }
  }

  Future<int> _streamResponseToFile({
    required HttpClientResponse response,
    required File targetFile,
    required int? totalBytes,
    required void Function(DownloadProgress)? onProgress,
    required CancelToken? cancelToken,
  }) async {
    IOSink? sink;
    var completed = false;
    try {
      sink = targetFile.openWrite();
      final stopwatch = Stopwatch()..start();
      var receivedBytes = 0;
      var bytesSinceLastEmit = 0;
      var lastEmitElapsed = Duration.zero;

      await for (final chunk in response) {
        cancelToken?.throwIfCancelled();
        if (chunk.isNotEmpty) {
          sink.add(chunk);
          receivedBytes += chunk.length;
          bytesSinceLastEmit += chunk.length;
        }

        final elapsed = stopwatch.elapsed;
        if (onProgress != null &&
            (elapsed - lastEmitElapsed >= _progressInterval ||
                bytesSinceLastEmit >= _chunkProgressThresholdBytes)) {
          lastEmitElapsed = elapsed;
          bytesSinceLastEmit = 0;
          onProgress(
            DownloadProgress(
              receivedBytes: receivedBytes,
              totalBytes: totalBytes,
              bytesPerSecond: _computeBytesPerSecond(
                receivedBytes,
                stopwatch.elapsedMicroseconds,
              ),
            ),
          );
        }
        cancelToken?.throwIfCancelled();
      }

      cancelToken?.throwIfCancelled();
      await sink.flush();
      await sink.close();
      sink = null;
      cancelToken?.throwIfCancelled();

      if (onProgress != null) {
        onProgress(
          DownloadProgress(
            receivedBytes: receivedBytes,
            totalBytes: totalBytes,
            bytesPerSecond: _computeBytesPerSecond(
              receivedBytes,
              stopwatch.elapsedMicroseconds,
            ),
          ),
        );
      }

      completed = true;
      return receivedBytes;
    } on DownloadException {
      rethrow;
    } catch (error) {
      throw DownloadException('Failed writing download: $error');
    } finally {
      if (sink != null) {
        try {
          await sink.close();
        } catch (_) {}
      }
      if (!completed) {
        try {
          if (await targetFile.exists()) {
            await targetFile.delete();
          }
        } catch (_) {}
      }
    }
  }

  void _validateDownloadUri(Uri uri) {
    final scheme = uri.scheme.toLowerCase();
    if (scheme != 'http' && scheme != 'https') {
      throw DownloadException('Unsupported URL scheme: ${uri.scheme}');
    }
    if (!uri.hasAuthority || uri.host.isEmpty) {
      throw const DownloadException('Download URL must include a host');
    }
  }

  void _validateAllocatedName(String name) {
    if (name.isEmpty ||
        name == '.' ||
        name == '..' ||
        name.contains('/') ||
        name.contains('\\')) {
      throw DownloadException('Unsafe allocated file name: $name');
    }
  }

  String? _extractMimeType(HttpHeaders headers) {
    final raw = headers.value(HttpHeaders.contentTypeHeader);
    if (raw == null) {
      return null;
    }
    final semicolonIndex = raw.indexOf(';');
    final mime =
        (semicolonIndex == -1 ? raw : raw.substring(0, semicolonIndex)).trim();
    return mime.isEmpty ? null : mime;
  }

  double _computeBytesPerSecond(int receivedBytes, int elapsedMicroseconds) {
    if (receivedBytes <= 0 || elapsedMicroseconds <= 0) {
      return 0.0;
    }
    return receivedBytes * Duration.microsecondsPerSecond / elapsedMicroseconds;
  }
}
