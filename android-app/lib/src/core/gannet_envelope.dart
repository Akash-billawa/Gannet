import 'dart:convert';

const String gannetTransferType = 'gannet.download-transfer';
const int gannetTransferVersion = 1;
const int gannetMaxPayloadBytes = 65536;
const int gannetMaxPartCount = 200;
const int gannetMaxEnvelopeChars = 4096;
const String gannetCompressionNone = 'none';
const String gannetCompressionGzip = 'gzip';
const String gannetCipherNone = 'none';
const String gannetCipherAesGcm = 'aes-gcm-pbkdf2-v1';

const int _minPbkdf2Iterations = 10000;
const int _maxPbkdf2Iterations = 600000;

const Set<String> _expectedEnvelopeKeys = <String>{
  't',
  'v',
  'id',
  'i',
  'n',
  'sha',
  'len',
  'cmp',
  'cry',
  'iter',
  'p',
};

final RegExp _transferIdPattern = RegExp(r'^[0-9a-f]{32}$');
final RegExp _sha256Pattern = RegExp(r'^[0-9a-f]{64}$');
final RegExp _unpaddedBase64UrlPattern = RegExp(r'^[A-Za-z0-9_-]+$');

/// Exception thrown when a Gannet QR transfer envelope fails validation.
class GannetEnvelopeException implements Exception {
  const GannetEnvelopeException(this.code, this.message);

  final String code;
  final String message;

  @override
  String toString() => 'GannetEnvelopeException($code): $message';
}

/// Parsed and validated Gannet multi-part QR transfer envelope.
class GannetEnvelope {
  const GannetEnvelope({
    required this.transferId,
    required this.partIndex,
    required this.partCount,
    required this.payloadSha256,
    required this.plaintextLength,
    required this.compression,
    required this.cipher,
    required this.pbkdf2Iterations,
    required this.payloadPart,
  });

  final String transferId;
  final int partIndex;
  final int partCount;
  final String payloadSha256;
  final int plaintextLength;
  final String compression;
  final String cipher;
  final int pbkdf2Iterations;
  final String payloadPart;

  bool get isEncrypted => cipher == gannetCipherAesGcm;

  /// Cheap, non-throwing pre-check for whether [raw] looks like an envelope.
  static bool looksLikeEnvelope(String raw) {
    final trimmed = raw.trim();
    return trimmed.startsWith('{') && trimmed.contains(gannetTransferType);
  }

  /// Parses and validates a raw Gannet QR transfer envelope JSON string.
  static GannetEnvelope parse(String raw) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_JSON',
        'Envelope is empty.',
      );
    }
    if (trimmed.length > gannetMaxEnvelopeChars) {
      throw const GannetEnvelopeException(
        'ERR_ENVELOPE_TOO_LARGE',
        'Envelope exceeds $gannetMaxEnvelopeChars characters.',
      );
    }

    final dynamic decoded;
    try {
      decoded = jsonDecode(trimmed);
    } on FormatException catch (e) {
      throw GannetEnvelopeException(
        'ERR_INVALID_JSON',
        'Invalid envelope JSON: ${e.message}',
      );
    }

    if (decoded is! Map<String, dynamic>) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_ENVELOPE',
        'Envelope JSON root must be an object.',
      );
    }

    if (decoded.length != _expectedEnvelopeKeys.length) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_KEYS',
        'Envelope must contain exactly the 11 protocol keys.',
      );
    }
    for (final key in _expectedEnvelopeKeys) {
      if (!decoded.containsKey(key)) {
        throw GannetEnvelopeException(
          'ERR_INVALID_KEYS',
          'Missing required envelope key: $key.',
        );
      }
    }
    for (final key in decoded.keys) {
      if (!_expectedEnvelopeKeys.contains(key)) {
        throw GannetEnvelopeException(
          'ERR_INVALID_KEYS',
          'Unexpected envelope key: $key.',
        );
      }
    }

    final t = decoded['t'];
    if (t is! String || t != gannetTransferType) {
      throw const GannetEnvelopeException(
        'ERR_UNSUPPORTED_TYPE',
        'Unsupported envelope type.',
      );
    }

    final v = decoded['v'];
    if (v is! int || v != gannetTransferVersion) {
      throw const GannetEnvelopeException(
        'ERR_UNSUPPORTED_VERSION',
        'Unsupported envelope version.',
      );
    }

    final id = decoded['id'];
    if (id is! String || !_transferIdPattern.hasMatch(id)) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_TRANSFER_ID',
        'Transfer id must be 32 lowercase hex characters.',
      );
    }

    final sha = decoded['sha'];
    if (sha is! String || !_sha256Pattern.hasMatch(sha)) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_SHA256',
        'Payload SHA-256 must be 64 lowercase hex characters.',
      );
    }

    final n = decoded['n'];
    if (n is! int || n < 1 || n > gannetMaxPartCount) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_PART_COUNT',
        'Part count n must be between 1 and $gannetMaxPartCount.',
      );
    }

    final i = decoded['i'];
    if (i is! int || i < 0 || i >= n) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_PART_INDEX',
        'Part index i must satisfy 0 <= i < n.',
      );
    }

    final len = decoded['len'];
    if (len is! int || len < 0 || len > gannetMaxPayloadBytes) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_PLAINTEXT_LENGTH',
        'Plaintext length len must be between 0 and $gannetMaxPayloadBytes.',
      );
    }

    final cmp = decoded['cmp'];
    if (cmp is! String ||
        (cmp != gannetCompressionNone && cmp != gannetCompressionGzip)) {
      throw const GannetEnvelopeException(
        'ERR_UNSUPPORTED_COMPRESSION',
        'Unsupported compression algorithm.',
      );
    }

    final cry = decoded['cry'];
    if (cry is! String ||
        (cry != gannetCipherNone && cry != gannetCipherAesGcm)) {
      throw const GannetEnvelopeException(
        'ERR_UNSUPPORTED_CIPHER',
        'Unsupported cipher suite.',
      );
    }

    final iter = decoded['iter'];
    if (iter is! int ||
        iter < _minPbkdf2Iterations ||
        iter > _maxPbkdf2Iterations) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_ITERATIONS',
        'PBKDF2 iterations must be between $_minPbkdf2Iterations and $_maxPbkdf2Iterations.',
      );
    }

    final p = decoded['p'];
    if (p is! String ||
        p.isEmpty ||
        !_unpaddedBase64UrlPattern.hasMatch(p) ||
        p.length % 4 == 1) {
      throw const GannetEnvelopeException(
        'ERR_INVALID_PAYLOAD_PART',
        'Payload part p must be non-empty strict unpadded base64url.',
      );
    }

    return GannetEnvelope(
      transferId: id,
      partIndex: i,
      partCount: n,
      payloadSha256: sha,
      plaintextLength: len,
      compression: cmp,
      cipher: cry,
      pbkdf2Iterations: iter,
      payloadPart: p,
    );
  }
}
