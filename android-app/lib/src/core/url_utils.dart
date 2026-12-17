import 'dart:math' as math;

const int _maxUriLength = 2048;
const int _maxFileNameLength = 100;
const int _maxPreservedExtensionLength = 20;

final RegExp _unicodeWhitespace = RegExp(r'\s', unicode: true);
final RegExp _invalidFileNameChars = RegExp(
  r'[\u0000-\u001F\u007F<>:"/\\|?*]',
);
final RegExp _collapsedWhitespace = RegExp(r'\s+', unicode: true);
final RegExp _leadingTrailingSpaceOrDot = RegExp(r'^[ .]+|[ .]+$');
final RegExp _trailingSpaceOrDot = RegExp(r'[ .]+$');
final RegExp _rfc5987Utf8Pattern = RegExp(
  r"^utf-8'[^']*'(.*)$",
  caseSensitive: false,
);
final RegExp _windowsReservedDeviceNames = RegExp(
  r'^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$',
  caseSensitive: false,
);

/// Normalizes raw link input by trimming surrounding whitespace and decoding
/// percent-encoded `http%3A` / `https%3A` links once.
String normalizeLinkInput(String raw) {
  final trimmed = raw.trim();
  final lower = trimmed.toLowerCase();
  final isSingleEncodedHttp =
      lower.startsWith('http%3a') || lower.startsWith('https%3a');
  final isDoubleEncodedHttp =
      lower.startsWith('http%253a') || lower.startsWith('https%253a');
  if (!isSingleEncodedHttp && !isDoubleEncodedHttp) {
    return trimmed;
  }

  try {
    final decoded = Uri.decodeComponent(trimmed);
    final decodedLower = decoded.toLowerCase();
    if (isSingleEncodedHttp &&
        (decodedLower.startsWith('http://') ||
            decodedLower.startsWith('https://'))) {
      return decoded;
    }
    if (isDoubleEncodedHttp &&
        (decodedLower.startsWith('http%3a') ||
            decodedLower.startsWith('https%3a'))) {
      return decoded;
    }
  } catch (_) {
    // Keep trimmed input unchanged if percent-encoding is malformed.
  }

  return trimmed;
}

/// Parses and validates an HTTP/HTTPS download URI, returning it without any
/// fragment or `null` when invalid.
Uri? parseDownloadUri(String raw) {
  final trimmed = raw.trim();
  if (trimmed.isEmpty || trimmed.length > _maxUriLength) {
    return null;
  }
  if (_hasControlOrWhitespace(trimmed)) {
    return null;
  }

  final uri = Uri.tryParse(trimmed);
  if (uri == null) {
    return null;
  }

  final scheme = uri.scheme.toLowerCase();
  if (scheme != 'http' && scheme != 'https') {
    return null;
  }

  if (!uri.hasAuthority || uri.host.isEmpty) {
    return null;
  }

  if (uri.userInfo.isNotEmpty || _rawAuthorityHasAt(trimmed)) {
    return null;
  }

  return uri.removeFragment();
}

/// Derives a sanitized download file name from Content-Disposition headers or
/// the fallback [url] path.
String fileNameFromHeaders({String? contentDisposition, required Uri url}) {
  String? candidate;
  if (contentDisposition != null && contentDisposition.trim().isNotEmpty) {
    candidate = _fileNameFromContentDisposition(contentDisposition);
  }
  candidate ??= _lastNonEmptyUrlSegment(url);
  candidate ??= 'download';
  return sanitizeFileName(candidate);
}

/// Sanitizes [raw] into a safe single-segment file name capped at 100 chars.
String sanitizeFileName(String raw) {
  var value = _basename(raw);
  try {
    value = Uri.decodeComponent(value);
  } catch (_) {
    // Keep raw segment if percent-encoding is malformed.
  }

  value = _basename(value);
  value = value.replaceAll(_invalidFileNameChars, '');
  value = value.replaceAll(_collapsedWhitespace, ' ');
  value = value.replaceAll(_leadingTrailingSpaceOrDot, '');

  if (value.isEmpty || value == '.' || value == '..') {
    return 'download';
  }

  final firstDot = value.indexOf('.');
  final base = firstDot == -1 ? value : value.substring(0, firstDot);
  if (_windowsReservedDeviceNames.hasMatch(base)) {
    value = '_$value';
  }

  if (value.length > _maxFileNameLength) {
    value = _truncatePreservingExtension(value, _maxFileNameLength);
    value = value.replaceAll(_leadingTrailingSpaceOrDot, '');
    if (value.isEmpty || value == '.' || value == '..') {
      return 'download';
    }
  }

  return value;
}

/// Returns [name] if unused in [taken] (case-insensitive), or appends ` (1)`,
/// ` (2)`, ... before the extension until unique.
String uniqueFileName(String name, Iterable<String> taken) {
  final takenLower = taken.map((entry) => entry.toLowerCase()).toSet();
  if (!takenLower.contains(name.toLowerCase())) {
    return name;
  }

  final lastDot = name.lastIndexOf('.');
  final hasExtension = lastDot > 0 && lastDot < name.length - 1;
  final stem = hasExtension ? name.substring(0, lastDot) : name;
  final ext = hasExtension ? name.substring(lastDot) : '';

  for (var index = 1; ; index++) {
    final candidate = '$stem ($index)$ext';
    if (!takenLower.contains(candidate.toLowerCase())) {
      return candidate;
    }
  }
}

bool _rawAuthorityHasAt(String uriText) {
  final schemeEnd = uriText.indexOf('://');
  if (schemeEnd == -1) {
    return false;
  }
  final afterScheme = uriText.substring(schemeEnd + 3);
  final authEnd = afterScheme.indexOf(RegExp(r'[/?#]'));
  final rawAuthority =
      authEnd == -1 ? afterScheme : afterScheme.substring(0, authEnd);
  return rawAuthority.contains('@');
}

bool _hasControlOrWhitespace(String value) {
  for (final codeUnit in value.codeUnits) {
    if (codeUnit <= 0x20 ||
        codeUnit == 0x7F ||
        (codeUnit >= 0x80 && codeUnit <= 0x9F)) {
      return true;
    }
  }
  return _unicodeWhitespace.hasMatch(value);
}

String _basename(String value) {
  final lastSeparator = math.max(
    value.lastIndexOf('/'),
    value.lastIndexOf('\\'),
  );
  if (lastSeparator == -1) {
    return value;
  }
  return value.substring(lastSeparator + 1);
}

String? _fileNameFromContentDisposition(String header) {
  String? extFileName;
  String? plainFileName;

  for (final part in _splitSemicolonRespectingQuotes(header)) {
    final eqIndex = part.indexOf('=');
    if (eqIndex == -1) {
      continue;
    }

    final key = part.substring(0, eqIndex).trim().toLowerCase();
    var value = part.substring(eqIndex + 1).trim();

    if (key == 'filename*') {
      value = _stripQuotes(value, unescapeDoubleQuotes: false).trim();
      final match = _rfc5987Utf8Pattern.firstMatch(value);
      if (match != null) {
        final encoded = match.group(1)!.trim();
        try {
          final decoded = Uri.decodeComponent(encoded).trim();
          if (decoded.isNotEmpty) {
            extFileName ??= decoded;
          }
        } catch (_) {
          // Ignore malformed RFC 5987 encoding and fall back.
        }
      }
    } else if (key == 'filename') {
      value = _stripQuotes(value, unescapeDoubleQuotes: true).trim();
      if (value.isNotEmpty) {
        plainFileName ??= value;
      }
    }
  }

  return extFileName ?? plainFileName;
}

List<String> _splitSemicolonRespectingQuotes(String input) {
  final parts = <String>[];
  final buffer = StringBuffer();
  var inQuotes = false;
  var escaping = false;

  for (var i = 0; i < input.length; i++) {
    final char = input[i];
    if (escaping) {
      buffer.write(char);
      escaping = false;
      continue;
    }
    if (char == '\\' && inQuotes) {
      buffer.write(char);
      escaping = true;
      continue;
    }
    if (char == '"') {
      inQuotes = !inQuotes;
      buffer.write(char);
      continue;
    }
    if (char == ';' && !inQuotes) {
      parts.add(buffer.toString());
      buffer.clear();
      continue;
    }
    buffer.write(char);
  }

  parts.add(buffer.toString());
  return parts;
}

String _stripQuotes(String value, {required bool unescapeDoubleQuotes}) {
  if (value.length >= 2 && value.startsWith('"') && value.endsWith('"')) {
    final inner = value.substring(1, value.length - 1);
    return unescapeDoubleQuotes ? inner.replaceAll(r'\"', '"') : inner;
  }
  if (value.length >= 2 && value.startsWith("'") && value.endsWith("'")) {
    return value.substring(1, value.length - 1);
  }
  return value;
}

String? _lastNonEmptyUrlSegment(Uri url) {
  final segments = url.path.split('/');
  for (var i = segments.length - 1; i >= 0; i--) {
    final rawSegment = segments[i];
    if (rawSegment.isEmpty) {
      continue;
    }
    try {
      final decoded = Uri.decodeComponent(rawSegment);
      if (decoded.trim().isNotEmpty) {
        return decoded;
      }
    } catch (_) {
      if (rawSegment.trim().isNotEmpty) {
        return rawSegment;
      }
    }
  }
  return null;
}

String _truncatePreservingExtension(String name, int maxLength) {
  if (name.length <= maxLength) {
    return name;
  }
  final lastDot = name.lastIndexOf('.');
  if (lastDot > 0) {
    final ext = name.substring(lastDot);
    if (ext.length <= _maxPreservedExtensionLength && ext.length < maxLength) {
      final maxStem = maxLength - ext.length;
      var stem = _safeSubstring(name.substring(0, lastDot), maxStem);
      stem = stem.replaceAll(_trailingSpaceOrDot, '');
      if (stem.isNotEmpty) {
        return '$stem$ext';
      }
    }
  }
  return _safeSubstring(name, maxLength);
}

String _safeSubstring(String value, int maxLength) {
  if (value.length <= maxLength) {
    return value;
  }
  var end = maxLength;
  if (end > 0) {
    final lastUnit = value.codeUnitAt(end - 1);
    if (lastUnit >= 0xD800 && lastUnit <= 0xDBFF) {
      end -= 1;
    }
  }
  return value.substring(0, end);
}
