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
  static final RegExp _contentRangePattern = RegExp(
    r'^bytes\s+(\d+)-(\d+)/(\d+|\*)$',
    caseSensitive: false,
  );

  final HttpClient Function() _httpClientFactory;
  final TempDirectoryProvider _tempDirectoryProvider;
  final Duration _progressInterval;

  /// Downloads [uri] into a file under [_tempDirectoryProvider] using
  /// [allocateName] to choose the final file name.
  ///
  /// When [resume] is provided and its partial file exists on disk, sends
  /// `Range` and `If-Range` headers and appends on a matching `206` response,
  /// or restarts from byte `0` on `200`.
  Future<DownloadResult> download(
    Uri uri, {
    required FileNameAllocator allocateName,
    void Function(DownloadProgress)? onProgress,
    CancelToken? cancelToken,
    DownloadResumeInfo? resume,
  }) async {
    _validateDownloadUri(uri);
    final partialInfo = await _resolvePartialFile(resume);
    await _throwIfPausedOrCancelled(
      cancelToken,
      partialPath: partialInfo?.file.path,
      receivedBytes: partialInfo?.bytes ?? 0,
      etag: resume?.etag,
      lastModified: resume?.lastModified,
      deleteOnCancelFile: partialInfo?.file,
    );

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

      if (partialInfo != null) {
        request.headers.set(
          HttpHeaders.rangeHeader,
          'bytes=${partialInfo.bytes}-',
        );
        final validator = _selectIfRangeValidator(resume);
        if (validator != null) {
          request.headers.set(HttpHeaders.ifRangeHeader, validator);
        }
      }

      await _throwIfPausedOrCancelled(
        cancelToken,
        partialPath: partialInfo?.file.path,
        receivedBytes: partialInfo?.bytes ?? 0,
        etag: resume?.etag,
        lastModified: resume?.lastModified,
        deleteOnCancelFile: partialInfo?.file,
      );
      final response = await request.close();

      if (response.statusCode < 200 || response.statusCode > 299) {
        final reason = response.reasonPhrase.trim();
        final suffix = reason.isEmpty ? '' : ' $reason';
        throw DownloadException('HTTP ${response.statusCode}$suffix');
      }

      final responseEtag = _extractHeaderValue(
        response.headers,
        HttpHeaders.etagHeader,
      );
      final responseLastModified = _extractHeaderValue(
        response.headers,
        HttpHeaders.lastModifiedHeader,
      );
      final mimeType = _extractMimeType(response.headers);

      late final File targetFile;
      late final String allocatedName;
      late final int initialOffset;
      late final int? totalBytes;
      late final FileMode writeMode;
      late final String? effectiveEtag;
      late final String? effectiveLastModified;

      if (response.statusCode == HttpStatus.partialContent) {
        final contentRange = _parseContentRange(
          response.headers.value(HttpHeaders.contentRangeHeader),
        );
        if (partialInfo == null || contentRange.start != partialInfo.bytes) {
          final expected = partialInfo?.bytes ?? 0;
          throw DownloadException(
            'Unexpected Content-Range start: expected $expected, got ${contentRange.start}',
          );
        }
        targetFile = partialInfo.file;
        allocatedName = p.basename(targetFile.path);
        initialOffset = partialInfo.bytes;
        totalBytes = contentRange.total ??
            (response.contentLength >= 0
                ? initialOffset + response.contentLength
                : null);
        writeMode = FileMode.append;
        effectiveEtag = responseEtag ?? resume?.etag;
        effectiveLastModified = responseLastModified ?? resume?.lastModified;

        await _throwIfPausedOrCancelled(
          cancelToken,
          partialPath: targetFile.path,
          receivedBytes: initialOffset,
          totalBytes: totalBytes,
          etag: effectiveEtag,
          lastModified: effectiveLastModified,
          deleteOnCancelFile: targetFile,
        );
      } else {
        final contentDisposition =
            response.headers.value('content-disposition');
        final suggestedName = fileNameFromHeaders(
          contentDisposition: contentDisposition,
          url: uri,
        );

        allocatedName = await allocateName(suggestedName);
        _validateAllocatedName(allocatedName);
        await _throwIfPausedOrCancelled(
          cancelToken,
          partialPath: partialInfo?.file.path,
          receivedBytes: partialInfo?.bytes ?? 0,
          etag: resume?.etag,
          lastModified: resume?.lastModified,
          deleteOnCancelFile: partialInfo?.file,
        );

        final tempDir = await _tempDirectoryProvider();
        if (!await tempDir.exists()) {
          await tempDir.create(recursive: true);
        }

        targetFile = File(p.join(tempDir.path, allocatedName));
        if (partialInfo != null &&
            p.canonicalize(partialInfo.file.path) !=
                p.canonicalize(targetFile.path)) {
          try {
            if (await partialInfo.file.exists()) {
              await partialInfo.file.delete();
            }
          } catch (_) {}
        }
        initialOffset = 0;
        totalBytes =
            response.contentLength >= 0 ? response.contentLength : null;
        writeMode = FileMode.write;
        effectiveEtag = responseEtag;
        effectiveLastModified = responseLastModified;
      }

      final receivedBytes = await _streamResponseToFile(
        response: response,
        targetFile: targetFile,
        writeMode: writeMode,
        initialOffset: initialOffset,
        totalBytes: totalBytes,
        etag: effectiveEtag,
        lastModified: effectiveLastModified,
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
    required FileMode writeMode,
    required int initialOffset,
    required int? totalBytes,
    required String? etag,
    required String? lastModified,
    required void Function(DownloadProgress)? onProgress,
    required CancelToken? cancelToken,
  }) async {
    IOSink? sink;
    var completed = false;
    var paused = false;
    try {
      sink = targetFile.openWrite(mode: writeMode);
      final stopwatch = Stopwatch()..start();
      var sessionBytes = 0;
      var totalReceivedBytes = initialOffset;
      var bytesSinceLastEmit = 0;
      var lastEmitElapsed = Duration.zero;

      Future<void> checkStop() async {
        if (cancelToken == null) {
          return;
        }
        if (cancelToken.isPaused) {
          paused = true;
          if (sink != null) {
            await sink!.flush();
            await sink!.close();
            sink = null;
          }
          throw DownloadPausedException(
            partialPath: targetFile.path,
            receivedBytes: totalReceivedBytes,
            totalBytes: totalBytes,
            etag: etag,
            lastModified: lastModified,
          );
        }
        cancelToken.throwIfCancelled();
      }

      await for (final chunk in response) {
        await checkStop();
        if (chunk.isNotEmpty) {
          sink!.add(chunk);
          sessionBytes += chunk.length;
          totalReceivedBytes += chunk.length;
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
              receivedBytes: totalReceivedBytes,
              totalBytes: totalBytes,
              bytesPerSecond: _computeBytesPerSecond(
                sessionBytes,
                stopwatch.elapsedMicroseconds,
              ),
            ),
          );
        }
        await checkStop();
      }

      await checkStop();
      await sink!.flush();
      await sink!.close();
      sink = null;
      await checkStop();

      if (onProgress != null) {
        onProgress(
          DownloadProgress(
            receivedBytes: totalReceivedBytes,
            totalBytes: totalBytes,
            bytesPerSecond: _computeBytesPerSecond(
              sessionBytes,
              stopwatch.elapsedMicroseconds,
            ),
          ),
        );
      }

      completed = true;
      return totalReceivedBytes;
    } on DownloadException {
      rethrow;
    } catch (error) {
      throw DownloadException('Failed writing download: $error');
    } finally {
      final remainingSink = sink;
      if (remainingSink != null) {
        try {
          await remainingSink.close();
        } catch (_) {}
      }
      if (!completed && !paused && !(cancelToken?.isPaused ?? false)) {
        try {
          if (await targetFile.exists()) {
            await targetFile.delete();
          }
        } catch (_) {}
      }
    }
  }

  Future<({File file, int bytes})?> _resolvePartialFile(
    DownloadResumeInfo? resume,
  ) async {
    if (resume == null || resume.partialPath.trim().isEmpty) {
      return null;
    }
    final file = File(resume.partialPath);
    if (!await file.exists()) {
      return null;
    }
    final length = await file.length();
    if (length <= 0) {
      return null;
    }
    return (file: file, bytes: length);
  }

  String? _selectIfRangeValidator(DownloadResumeInfo? resume) {
    if (resume == null) {
      return null;
    }
    final etag = resume.etag?.trim();
    if (etag != null && etag.isNotEmpty) {
      return etag;
    }
    final lastModified = resume.lastModified?.trim();
    if (lastModified != null && lastModified.isNotEmpty) {
      return lastModified;
    }
    return null;
  }

  ({int start, int end, int? total}) _parseContentRange(String? raw) {
    final trimmed = raw?.trim() ?? '';
    final match = _contentRangePattern.firstMatch(trimmed);
    if (match == null) {
      throw DownloadException('Malformed Content-Range header: $raw');
    }
    final start = int.tryParse(match.group(1)!);
    final end = int.tryParse(match.group(2)!);
    final totalGroup = match.group(3)!;
    final int? total = totalGroup == '*' ? null : int.tryParse(totalGroup);
    if (start == null ||
        end == null ||
        end < start ||
        (totalGroup != '*' && (total == null || total <= end))) {
      throw DownloadException('Invalid Content-Range header: $raw');
    }
    return (start: start, end: end, total: total);
  }

  Future<void> _throwIfPausedOrCancelled(
    CancelToken? cancelToken, {
    String? partialPath,
    int receivedBytes = 0,
    int? totalBytes,
    String? etag,
    String? lastModified,
    File? deleteOnCancelFile,
  }) async {
    if (cancelToken == null) {
      return;
    }
    if (cancelToken.isPaused) {
      throw DownloadPausedException(
        partialPath: partialPath ?? '',
        receivedBytes: receivedBytes,
        totalBytes: totalBytes,
        etag: etag,
        lastModified: lastModified,
      );
    }
    if (cancelToken.isCancelled) {
      if (deleteOnCancelFile != null) {
        try {
          if (await deleteOnCancelFile.exists()) {
            await deleteOnCancelFile.delete();
          }
        } catch (_) {}
      }
      cancelToken.throwIfCancelled();
    }
  }

  String? _extractHeaderValue(HttpHeaders headers, String name) {
    final raw = headers.value(name)?.trim();
    return (raw == null || raw.isEmpty) ? null : raw;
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
