import 'dart:io';

/// Token used to cooperatively cancel an in-flight download.
class CancelToken {
  bool _isCancelled = false;

  /// Whether [cancel] has been called on this token.
  bool get isCancelled => _isCancelled;

  /// Marks this token as cancelled.
  void cancel() {
    _isCancelled = true;
  }

  /// Throws [DownloadCancelledException] if [isCancelled] is true.
  void throwIfCancelled() {
    if (_isCancelled) {
      throw const DownloadCancelledException();
    }
  }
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
