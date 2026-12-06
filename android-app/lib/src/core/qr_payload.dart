import 'url_utils.dart';

/// Classification result for a raw QR code string.
class QrPayload {
  const QrPayload({
    this.url,
    this.error,
  });

  final Uri? url;
  final String? error;

  /// True when the QR code holds a valid normalized download link.
  bool get isDownloadLink => url != null && error == null;
}

/// Classifies [raw] QR code contents into a download link or validation error.
QrPayload classifyQrPayload(String raw) {
  try {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) {
      return const QrPayload(error: 'empty QR code');
    }

    final uri = parseDownloadUri(trimmed);
    if (uri != null) {
      return QrPayload(url: uri);
    }

    return const QrPayload(
      error: 'QR code does not contain an http(s) link',
    );
  } catch (_) {
    return const QrPayload(
      error: 'QR code does not contain an http(s) link',
    );
  }
}
