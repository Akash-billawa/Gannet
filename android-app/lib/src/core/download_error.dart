import 'dart:async';
import 'dart:io';

import 'download_models.dart';

/// User-facing summary and raw error details for a download failure.
class DownloadErrorInfo {
  final String summary;
  final String? rawDetails;

  const DownloadErrorInfo(this.summary, {this.rawDetails});
}

final RegExp _httpStatusPattern = RegExp(r'^HTTP\s+(\d{3})(?:\s|$)');
final RegExp _failedHostLookupPattern = RegExp(
  r"Failed host lookup:\s*'?([^'\s,()]+)'?",
  caseSensitive: false,
);
final RegExp _urlInTextPattern = RegExp(
  r'https?://([^\s/,\x27")>\]]+)',
  caseSensitive: false,
);
final RegExp _addressInTextPattern = RegExp(
  r'\baddress\s*=\s*([^\s,)]+)',
  caseSensitive: false,
);
final RegExp _hostWithPortPattern = RegExp(
  r'(?:\[([0-9a-fA-F:]+)\]|((?:[a-zA-Z0-9-]+\.)+[a-zA-Z]{2,}|(?:\d{1,3}\.){3}\d{1,3})):(\d{1,5})\b',
);
final RegExp _quotedHostPattern = RegExp(
  r"['\x22]((?:[a-zA-Z0-9-]+\.)+[a-zA-Z]{2,}|(?:\d{1,3}\.){3}\d{1,3})['\x22]",
);
final RegExp _trailingPortPattern = RegExp(r':\d{1,5}$');

/// Maps [error] (and optional [uri]) into a plain-language [DownloadErrorInfo]
/// for presentation without modifying stored error values. Never throws.
DownloadErrorInfo describeDownloadError(Object error, {Uri? uri}) {
  try {
    if (error is DownloadCancelledException) {
      return const DownloadErrorInfo('Download cancelled.');
    }

    final rawDetails = error.toString();
    final message = error is DownloadException ? error.message : rawDetails;
    final lower = rawDetails.toLowerCase();

    if (message.startsWith('Interrupted.')) {
      return DownloadErrorInfo(message, rawDetails: rawDetails);
    }

    if (error is TimeoutException || lower.contains('timed out')) {
      return DownloadErrorInfo(
        'The server did not respond in time.',
        rawDetails: rawDetails,
      );
    }

    if (lower.contains('failed host lookup') ||
        lower.contains('nodename nor servname')) {
      final host = _extractHost(rawDetails, uri);
      final summary = host != null
          ? 'Could not find $host.'
          : 'Could not find the server.';
      return DownloadErrorInfo(summary, rawDetails: rawDetails);
    }

    final osErrorCode = error is SocketException ? error.osError?.errorCode : null;

    if (osErrorCode == 111 ||
        lower.contains('connection refused') ||
        lower.contains('actively refused')) {
      final host = _extractHost(rawDetails, uri);
      final summary =
          host != null ? 'Could not connect to $host.' : 'Could not connect.';
      return DownloadErrorInfo(summary, rawDetails: rawDetails);
    }

    if (osErrorCode == 101 ||
        lower.contains('network is unreachable') ||
        lower.contains('no route to host')) {
      return DownloadErrorInfo(
        'This device appears to be offline.',
        rawDetails: rawDetails,
      );
    }

    if (error is HandshakeException ||
        error is TlsException ||
        lower.contains('handshake') ||
        lower.contains('certificate')) {
      final host = _extractHost(rawDetails, uri);
      final summary = host != null
          ? 'Could not establish a secure connection to $host.'
          : 'Could not establish a secure connection.';
      return DownloadErrorInfo(summary, rawDetails: rawDetails);
    }

    if (error is DownloadException || error is String) {
      final httpMatch = _httpStatusPattern.firstMatch(message.trim());
      if (httpMatch != null) {
        final code = int.tryParse(httpMatch.group(1)!);
        if (code != null) {
          final String summary;
          if (code == 404 || code == 410) {
            summary = 'That file is not available on the server ($code).';
          } else if (code >= 400 && code <= 499) {
            summary = 'The server rejected the download ($code).';
          } else if (code >= 500 && code <= 599) {
            summary = 'The server had a problem ($code).';
          } else {
            summary = 'The server returned an error ($code).';
          }
          return DownloadErrorInfo(summary, rawDetails: rawDetails);
        }
      }
    }

    if (error is FileSystemException ||
        lower.contains('failed writing download') ||
        lower.contains('filesystemexception')) {
      final summary = (lower.contains('no space left') ||
              lower.contains('os error: no space'))
          ? 'There is not enough free space on this device.'
          : 'Could not save the file on this device.';
      return DownloadErrorInfo(summary, rawDetails: rawDetails);
    }

    if ((error is DownloadException || error is String) &&
        (message.contains('Unsupported URL scheme') ||
            message.contains('must include a host') ||
            message.contains('Unsafe allocated file name'))) {
      return DownloadErrorInfo(
        'That link cannot be downloaded.',
        rawDetails: rawDetails,
      );
    }

    return DownloadErrorInfo('Download failed.', rawDetails: rawDetails);
  } catch (_) {
    return const DownloadErrorInfo('Download failed.');
  }
}

String? _extractHost(String text, Uri? uri) {
  final uriHost = uri?.host.trim();
  if (uriHost != null && uriHost.isNotEmpty) {
    return _cleanHost(uriHost);
  }

  final failedLookupMatch = _failedHostLookupPattern.firstMatch(text);
  if (failedLookupMatch != null) {
    final cleaned = _cleanHost(failedLookupMatch.group(1)!);
    if (cleaned != null) {
      return cleaned;
    }
  }

  final urlMatch = _urlInTextPattern.firstMatch(text);
  if (urlMatch != null) {
    final authority = urlMatch.group(1)!;
    final atIndex = authority.lastIndexOf('@');
    final hostPort = atIndex == -1 ? authority : authority.substring(atIndex + 1);
    final cleaned = _cleanHost(hostPort);
    if (cleaned != null) {
      return cleaned;
    }
  }

  final addressMatch = _addressInTextPattern.firstMatch(text);
  if (addressMatch != null) {
    final cleaned = _cleanHost(addressMatch.group(1)!);
    if (cleaned != null) {
      return cleaned;
    }
  }

  final hostPortMatch = _hostWithPortPattern.firstMatch(text);
  if (hostPortMatch != null) {
    final raw = hostPortMatch.group(1) ?? hostPortMatch.group(2);
    if (raw != null) {
      final cleaned = _cleanHost(raw);
      if (cleaned != null) {
        return cleaned;
      }
    }
  }

  final quotedMatch = _quotedHostPattern.firstMatch(text);
  if (quotedMatch != null) {
    final cleaned = _cleanHost(quotedMatch.group(1)!);
    if (cleaned != null) {
      return cleaned;
    }
  }

  return null;
}

String? _cleanHost(String raw) {
  var value = raw.trim();
  if (value.isEmpty) {
    return null;
  }

  if (value.startsWith('[')) {
    final endBracket = value.indexOf(']');
    if (endBracket > 1) {
      value = value.substring(1, endBracket);
    }
  } else {
    value = value.replaceFirst(_trailingPortPattern, '');
  }

  value = value.replaceAll(RegExp(r'^[.\[\]]+|[.,;:\[\]]+$'), '').trim();
  if (value.isEmpty) {
    return null;
  }
  return value.toLowerCase();
}
