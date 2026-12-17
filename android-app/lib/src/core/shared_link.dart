import 'url_utils.dart';

final RegExp _httpUrlPattern = RegExp(
  r'https?://[^\s<>"]+',
  caseSensitive: false,
);

/// Extracts the first valid HTTP/HTTPS URL from shared [text], trimming
/// trailing punctuation and surrounding angle brackets, or returns `null`.
String? extractSharedLink(String text) {
  if (text.trim().isEmpty) {
    return null;
  }

  for (final match in _httpUrlPattern.allMatches(text)) {
    final candidate = _trimTrailingPunctuation(match.group(0)!);
    if (candidate.isEmpty) {
      continue;
    }
    if (parseDownloadUri(candidate) != null) {
      return candidate;
    }
  }

  return null;
}

String _trimTrailingPunctuation(String raw) {
  var result = raw;
  while (result.isNotEmpty) {
    final last = result[result.length - 1];
    if (last == '.' ||
        last == ',' ||
        last == ';' ||
        last == ':' ||
        last == '!' ||
        last == '?' ||
        last == "'" ||
        last == '"') {
      result = result.substring(0, result.length - 1);
      continue;
    }
    if (last == ')' && _countChar(result, ')') > _countChar(result, '(')) {
      result = result.substring(0, result.length - 1);
      continue;
    }
    if (last == ']' && _countChar(result, ']') > _countChar(result, '[')) {
      result = result.substring(0, result.length - 1);
      continue;
    }
    break;
  }
  return result;
}

int _countChar(String text, String target) {
  final code = target.codeUnitAt(0);
  var count = 0;
  for (var i = 0; i < text.length; i++) {
    if (text.codeUnitAt(i) == code) {
      count++;
    }
  }
  return count;
}
