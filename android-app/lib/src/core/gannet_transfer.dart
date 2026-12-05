import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:crypto/crypto.dart';
import 'package:pointycastle/export.dart';

import 'gannet_envelope.dart';
import 'gannet_payload.dart';

export 'gannet_payload.dart'
    show GannetDownloadItem, GannetTransferException, GannetTransferPayload;

const int _aesGcmSaltBytes = 16;
const int _aesGcmNonceBytes = 12;
const int _aesGcmTagBytes = 16;
const int _aesGcmMinBlobBytes =
    _aesGcmSaltBytes + _aesGcmNonceBytes + _aesGcmTagBytes;
const int _aesGcmTagBits = 128;
const int _aesKeyBytes = 32;
const int _hmacSha256BlockBytes = 64;

/// Outcome of adding a [GannetEnvelope] to a [GannetTransferSession].
enum GannetPartStatus { added, duplicate, conflict }

/// Result returned when adding a part to a transfer session or collector.
class GannetAddResult {
  const GannetAddResult({
    required this.status,
    required this.session,
  });

  final GannetPartStatus status;
  final GannetTransferSession session;
}

/// Collects and validates parts belonging to a single Gannet QR transfer.
class GannetTransferSession {
  GannetTransferSession(GannetEnvelope first)
      : metadata = first,
        _parts = <int, String>{first.partIndex: first.payloadPart};

  final GannetEnvelope metadata;
  final Map<int, String> _parts;

  String get transferId => metadata.transferId;
  int get partCount => metadata.partCount;
  int get collectedCount => _parts.length;

  /// Ascending 0-based indices of parts that have not yet been collected.
  List<int> get missingPartIndices {
    final missing = <int>[];
    for (var i = 0; i < metadata.partCount; i++) {
      if (!_parts.containsKey(i)) {
        missing.add(i);
      }
    }
    return List<int>.unmodifiable(missing);
  }

  bool get isComplete => _parts.length == metadata.partCount;
  bool get isEncrypted => metadata.isEncrypted;

  /// Adds [envelope] to this session without altering state on duplicate or
  /// conflict.
  GannetAddResult add(GannetEnvelope envelope) {
    if (_hasMetadataConflict(envelope)) {
      return GannetAddResult(
        status: GannetPartStatus.conflict,
        session: this,
      );
    }

    final existingPart = _parts[envelope.partIndex];
    if (existingPart != null) {
      final status = existingPart == envelope.payloadPart
          ? GannetPartStatus.duplicate
          : GannetPartStatus.conflict;
      return GannetAddResult(status: status, session: this);
    }

    _parts[envelope.partIndex] = envelope.payloadPart;
    return GannetAddResult(status: GannetPartStatus.added, session: this);
  }

  /// Reassembles, decrypts, decompresses, verifies, and parses the transfer
  /// payload.
  GannetTransferPayload reconstruct({String? passphrase}) {
    if (!isComplete) {
      throw const GannetTransferException(
        'ERR_MISSING_PARTS',
        'Cannot reconstruct transfer before all parts are collected.',
      );
    }

    final wireBuilder = BytesBuilder(copy: false);
    for (var i = 0; i < metadata.partCount; i++) {
      final part = _parts[i]!;
      final Uint8List decodedPart;
      try {
        decodedPart = base64Url.decode(base64Url.normalize(part));
      } on FormatException catch (e) {
        throw GannetTransferException(
          'ERR_INVALID_PAYLOAD',
          'Invalid base64url encoding in part $i: ${e.message}',
        );
      }
      wireBuilder.add(decodedPart);
    }

    var payloadBytes = wireBuilder.takeBytes();

    if (metadata.cipher == gannetCipherAesGcm) {
      if (passphrase == null || passphrase.isEmpty) {
        throw const GannetTransferException(
          'ERR_PASSPHRASE_REQUIRED',
          'A passphrase is required to decrypt this transfer.',
        );
      }
      payloadBytes = _decryptAesGcm(payloadBytes, passphrase);
    }

    if (metadata.compression == gannetCompressionGzip) {
      payloadBytes = _decompressGzipBounded(payloadBytes);
    }

    if (payloadBytes.length != metadata.plaintextLength) {
      throw GannetTransferException(
        'ERR_LENGTH_MISMATCH',
        'Expected ${metadata.plaintextLength} plaintext bytes, got ${payloadBytes.length}.',
      );
    }

    final actualSha = sha256.convert(payloadBytes).toString();
    if (actualSha != metadata.payloadSha256) {
      throw const GannetTransferException(
        'ERR_CHECKSUM_MISMATCH',
        'Payload SHA-256 checksum does not match envelope metadata.',
      );
    }

    final String payloadJson;
    try {
      payloadJson = utf8.decode(payloadBytes, allowMalformed: false);
    } on FormatException catch (e) {
      throw GannetTransferException(
        'ERR_INVALID_UTF8',
        'Payload bytes are not valid UTF-8: ${e.message}',
      );
    }

    return parseGannetPayload(payloadJson);
  }

  bool _hasMetadataConflict(GannetEnvelope envelope) {
    return envelope.transferId != metadata.transferId ||
        envelope.partCount != metadata.partCount ||
        envelope.payloadSha256 != metadata.payloadSha256 ||
        envelope.plaintextLength != metadata.plaintextLength ||
        envelope.compression != metadata.compression ||
        envelope.cipher != metadata.cipher ||
        envelope.pbkdf2Iterations != metadata.pbkdf2Iterations;
  }

  Uint8List _decryptAesGcm(Uint8List encryptedBlob, String passphrase) {
    if (encryptedBlob.length < _aesGcmMinBlobBytes) {
      throw const GannetTransferException(
        'ERR_DECRYPTION_FAILED',
        'Encrypted payload is shorter than the minimum AES-GCM frame size.',
      );
    }

    final salt = Uint8List.sublistView(encryptedBlob, 0, _aesGcmSaltBytes);
    final nonce = Uint8List.sublistView(
      encryptedBlob,
      _aesGcmSaltBytes,
      _aesGcmSaltBytes + _aesGcmNonceBytes,
    );
    final ciphertextAndTag = Uint8List.sublistView(
      encryptedBlob,
      _aesGcmSaltBytes + _aesGcmNonceBytes,
    );

    try {
      final derivator = PBKDF2KeyDerivator(
        HMac(SHA256Digest(), _hmacSha256BlockBytes),
      )..init(
          Pbkdf2Parameters(salt, metadata.pbkdf2Iterations, _aesKeyBytes),
        );
      final key = derivator.process(Uint8List.fromList(utf8.encode(passphrase)));
      final cipher = GCMBlockCipher(AESEngine())
        ..init(
          false,
          AEADParameters(
            KeyParameter(key),
            _aesGcmTagBits,
            nonce,
            Uint8List(0),
          ),
        );
      return cipher.process(ciphertextAndTag);
    } on InvalidCipherTextException {
      throw const GannetTransferException(
        'ERR_DECRYPTION_FAILED',
        'Decryption failed. Verify the passphrase and try again.',
      );
    } catch (e) {
      throw GannetTransferException(
        'ERR_DECRYPTION_FAILED',
        'Decryption failed: $e',
      );
    }
  }

  Uint8List _decompressGzipBounded(Uint8List compressed) {
    final sink = _BoundedByteSink(gannetMaxPayloadBytes);
    try {
      final input = gzip.decoder.startChunkedConversion(sink);
      input.add(compressed);
      input.close();
      return sink.takeBytes();
    } on _DecompressionLimitException {
      throw const GannetTransferException(
        'ERR_DECOMPRESSION_LIMIT',
        'Decompressed payload exceeds $gannetMaxPayloadBytes bytes.',
      );
    } catch (e) {
      throw GannetTransferException(
        'ERR_DECOMPRESSION_FAILED',
        'Gzip decompression failed: $e',
      );
    }
  }
}

/// Manages concurrent multi-part [GannetTransferSession] instances keyed by id.
class GannetTransferCollector {
  final Map<String, GannetTransferSession> _sessions =
      <String, GannetTransferSession>{};

  GannetAddResult add(GannetEnvelope envelope) {
    final existing = _sessions[envelope.transferId];
    if (existing == null) {
      final session = GannetTransferSession(envelope);
      _sessions[envelope.transferId] = session;
      return GannetAddResult(
        status: GannetPartStatus.added,
        session: session,
      );
    }
    return existing.add(envelope);
  }

  GannetTransferSession? sessionFor(String transferId) =>
      _sessions[transferId];

  void remove(String transferId) {
    _sessions.remove(transferId);
  }

  Iterable<GannetTransferSession> get sessions => _sessions.values;
}

class _DecompressionLimitException implements Exception {}

class _BoundedByteSink extends ByteConversionSink {
  _BoundedByteSink(this.limit);

  final int limit;
  final BytesBuilder _builder = BytesBuilder(copy: false);
  int _total = 0;

  @override
  void add(List<int> chunk) {
    _total += chunk.length;
    if (_total > limit) {
      throw _DecompressionLimitException();
    }
    _builder.add(chunk);
  }

  @override
  void close() {}

  Uint8List takeBytes() => _builder.takeBytes();
}
