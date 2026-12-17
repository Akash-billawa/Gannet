import 'dart:io';

/// Token used to cooperatively cancel or pause an in-flight download.
class CancelToken {
  bool _isCancelled = false;
  bool _isPaused = false;

  /// Whether [cancel] or [pause] has been called on this token.
  bool get isCancelled => _isCancelled;

  /// Whether [pause] has been called on this token.
  bool get isPaused => _isPaused;

  /// Marks this token as cancelled.
  void cancel() {
    _isPaused = false;
    _isCancelled = true;
  }

  /// Marks this token as paused and cancelled so active transfers stop
  /// without deleting partial data.
  void pause() {
    _isPaused = true;
    _isCancelled = true;
  }

  /// Throws [DownloadCancelledException] if [isCancelled] is true.
  void throwIfCancelled() {
    if (_isCancelled) {
      throw const DownloadCancelledException();
    }
  }
}

/// Partial file metadata passed to resume a paused download via HTTP Range.
class DownloadResumeInfo {
  const DownloadResumeInfo({
    required this.partialPath,
    required this.receivedBytes,
    this.etag,
    this.lastModified,
  });

  final String partialPath;
  final int receivedBytes;
  final String? etag;
  final String? lastModified;
}

/// Snapshot of transfer progress for an active or completed download.
class DownloadProgress {
  /// Creates a progress snapshot with [fraction] derived from [receivedBytes]
  /// and [totalBytes].
  DownloadProgress({
    required this.receivedBytes,
    this.totalBytes,
    required this.bytesPerSecond,
  }) : fraction = _computeFraction(receivedBytes, totalBytes);

  final int receivedBytes;
  final int? totalBytes;
  final double? fraction;
  final double bytesPerSecond;

  static double? _computeFraction(int receivedBytes, int? totalBytes) {
    if (totalBytes == null || totalBytes <= 0) {
      return null;
    }
    return (receivedBytes / totalBytes).clamp(0.0, 1.0).toDouble();
  }
}

/// Result returned when a download completes and is written to disk.
class DownloadResult {
  const DownloadResult({
    required this.file,
    required this.fileName,
    this.mimeType,
    required this.bytes,
  });

  final File file;
  final String fileName;
  final String? mimeType;
  final int bytes;
}

/// Exception thrown when a download fails validation, network, or file I/O.
class DownloadException implements Exception {
  const DownloadException(this.message);

  final String message;

  @override
  String toString() => 'DownloadException: $message';
}

/// Exception thrown when a download is cancelled via [CancelToken].
class DownloadCancelledException extends DownloadException {
  const DownloadCancelledException([super.message = 'Download cancelled']);

  @override
  String toString() => 'DownloadCancelledException: $message';
}

/// Exception thrown when a download is paused via [CancelToken.pause].
class DownloadPausedException extends DownloadException {
  const DownloadPausedException({
    required this.partialPath,
    required this.receivedBytes,
    this.totalBytes,
    this.etag,
    this.lastModified,
    String message = 'Download paused',
  }) : super(message);

  final String partialPath;
  final int receivedBytes;
  final int? totalBytes;
  final String? etag;
  final String? lastModified;

  @override
  String toString() => 'DownloadPausedException: $message';
}
