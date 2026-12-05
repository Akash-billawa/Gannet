import 'dart:convert';

import 'url_utils.dart';

const String _gannetPayloadKind = 'gannet.download-list';
const int _gannetPayloadVersion = 1;
const int _gannetMaxPayloadItems = 200;

/// Exception thrown during Gannet transfer reassembly or payload parsing.
class GannetTransferException implements Exception {
  const GannetTransferException(this.code, this.message);

  final String code;
  final String message;

  @override
  String toString() => 'GannetTransferException($code): $message';
}

/// A single validated download entry extracted from a Gannet transfer payload.
class GannetDownloadItem {
  const GannetDownloadItem({
    required this.url,
    this.fileName,
  });

  final Uri url;
  final String? fileName;
}

/// Parsed download list and diagnostic notices from a Gannet transfer payload.
class GannetTransferPayload {
  const GannetTransferPayload({
    required this.items,
    required this.skipped,
    required this.omissions,
  });

  final List<GannetDownloadItem> items;
  final List<String> skipped;
  final List<String> omissions;
}

/// Parses and validates a decrypted, decompressed Gannet payload JSON document.
GannetTransferPayload parseGannetPayload(String payloadJson) {
  final dynamic decoded;
  try {
    decoded = jsonDecode(payloadJson);
  } on FormatException catch (e) {
    throw GannetTransferException(
      'ERR_INVALID_PAYLOAD_JSON',
      'Invalid payload JSON: ${e.message}',
    );
  }

  if (decoded is! Map<String, dynamic>) {
    throw const GannetTransferException(
      'ERR_INVALID_PAYLOAD_JSON',
      'Payload JSON root must be an object.',
    );
  }

  final kind = decoded['kind'];
  if (kind is! String || kind != _gannetPayloadKind) {
    throw const GannetTransferException(
      'ERR_INVALID_PAYLOAD_JSON',
      'Payload kind must be "$_gannetPayloadKind".',
    );
  }

  final version = decoded['version'];
  if (version is! int || version != _gannetPayloadVersion) {
    throw const GannetTransferException(
      'ERR_INVALID_PAYLOAD_JSON',
      'Payload version must be $_gannetPayloadVersion.',
    );
  }

  final rawItems = decoded['items'];
  if (rawItems is! List) {
    throw const GannetTransferException(
      'ERR_INVALID_PAYLOAD_JSON',
      'Payload items must be an array.',
    );
  }
  if (rawItems.length > _gannetMaxPayloadItems) {
    throw const GannetTransferException(
      'ERR_INVALID_PAYLOAD_JSON',
      'Payload items exceed $_gannetMaxPayloadItems entries.',
    );
  }

  final items = <GannetDownloadItem>[];
  final skipped = <String>[];

  for (var index = 0; index < rawItems.length; index++) {
    final entry = rawItems[index];
    if (entry is! Map<String, dynamic>) {
      skipped.add('Item ${index + 1}: invalid item entry.');
      continue;
    }

    final rawKind = entry['kind'];
    final String itemKind;
    if (rawKind == null) {
      itemKind = 'http';
    } else if (rawKind is String) {
      itemKind = rawKind.trim().toLowerCase();
    } else {
      skipped.add('Item ${index + 1}: invalid item kind.');
      continue;
    }

    if (itemKind != 'http' && itemKind != 'https') {
      skipped.add('Item ${index + 1}: unsupported kind "$rawKind".');
      continue;
    }

    final rawUrl = entry['url'];
    if (rawUrl is! String || rawUrl.trim().isEmpty) {
      skipped.add('Item ${index + 1}: missing URL.');
      continue;
    }

    final uri = parseDownloadUri(rawUrl);
    if (uri == null) {
      skipped.add('Item ${index + 1}: invalid URL.');
      continue;
    }

    final rawFileName = entry['fileName'];
    final String? fileName;
    if (rawFileName is String && rawFileName.trim().isNotEmpty) {
      fileName = sanitizeFileName(rawFileName);
    } else {
      fileName = null;
    }

    items.add(GannetDownloadItem(url: uri, fileName: fileName));
  }

  final omissions = <String>[];
  final rawOmissions = decoded['globalOmissions'];
  if (rawOmissions is List) {
    for (final entry in rawOmissions) {
      if (entry is String && entry.trim().isNotEmpty) {
        omissions.add(entry);
      }
    }
  }

  return GannetTransferPayload(
    items: List<GannetDownloadItem>.unmodifiable(items),
    skipped: List<String>.unmodifiable(skipped),
    omissions: List<String>.unmodifiable(omissions),
  );
}
