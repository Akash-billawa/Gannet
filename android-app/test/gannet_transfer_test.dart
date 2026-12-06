import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/gannet_envelope.dart';
import 'package:readm/src/core/gannet_transfer.dart';

Matcher _throwsTransferError(String code) => throwsA(
      isA<GannetTransferException>().having((e) => e.code, 'code', code),
    );

void main() {
  late String singleRaw;
  late List<String> multiLines;
  late String encryptedRaw;

  setUpAll(() {
    singleRaw = File('test/fixtures/gannet_single.txt').readAsStringSync().trim();
    multiLines = File('test/fixtures/gannet_multi.txt')
        .readAsLinesSync()
        .map((line) => line.trim())
        .where((line) => line.isNotEmpty)
        .toList();
    encryptedRaw =
        File('test/fixtures/gannet_encrypted.txt').readAsStringSync().trim();
  });

  group('GannetTransferSession & GannetTransferCollector', () {
    test('reconstructs the single fixture with correct item url and fileName',
        () {
      final envelope = GannetEnvelope.parse(singleRaw);
      final session = GannetTransferSession(envelope);

      expect(session.isComplete, isTrue);
      expect(session.isEncrypted, isFalse);
      expect(session.collectedCount, 1);
      expect(session.missingPartIndices, isEmpty);

      final payload = session.reconstruct();
      expect(payload.items, hasLength(1));
      expect(
        payload.items.first.url.toString(),
        'http://127.0.0.1:8765/readm-smoke-2026-12-01.bin',
      );
      expect(payload.items.first.fileName, 'gannet-smoke-1.bin');
      expect(payload.skipped, isEmpty);
      expect(payload.omissions, isEmpty);
    });

    test('reconstructs multi fixture out of order and handles duplicates', () {
      expect(multiLines, hasLength(2));
      final part0 = GannetEnvelope.parse(multiLines[0]);
      final part1 = GannetEnvelope.parse(multiLines[1]);

      final collector = GannetTransferCollector();

      final firstAdd = collector.add(part1);
      expect(firstAdd.status, GannetPartStatus.added);
      expect(firstAdd.session.collectedCount, 1);
      expect(firstAdd.session.missingPartIndices, [0]);
      expect(firstAdd.session.isComplete, isFalse);

      final dupAdd = collector.add(part1);
      expect(dupAdd.status, GannetPartStatus.duplicate);
      expect(dupAdd.session.collectedCount, 1);
      expect(dupAdd.session.missingPartIndices, [0]);

      final secondAdd = collector.add(part0);
      expect(secondAdd.status, GannetPartStatus.added);
      expect(secondAdd.session.collectedCount, 2);
      expect(secondAdd.session.partCount, 2);
      expect(secondAdd.session.missingPartIndices, isEmpty);
      expect(secondAdd.session.isComplete, isTrue);

      final payload = secondAdd.session.reconstruct();
      expect(payload.items, hasLength(6));
      for (var i = 0; i < 6; i++) {
        expect(
          payload.items[i].url.toString(),
          'http://127.0.0.1:8765/readm-smoke-2026-12-01.bin',
        );
        expect(payload.items[i].fileName, 'gannet-smoke-${i + 1}.bin');
      }
    });

    test('incomplete session reports missing indices and throws ERR_MISSING_PARTS',
        () {
      final part1 = GannetEnvelope.parse(multiLines[1]);
      final session = GannetTransferSession(part1);

      expect(session.isComplete, isFalse);
      expect(session.missingPartIndices, [0]);
      expect(
        () => session.reconstruct(),
        _throwsTransferError('ERR_MISSING_PARTS'),
      );
    });

    test('reports conflict on differing payloadPart or metadata sha mismatch',
        () {
      final part0 = GannetEnvelope.parse(multiLines[0]);
      final session = GannetTransferSession(part0);

      final conflictingPart = GannetEnvelope(
        transferId: part0.transferId,
        partIndex: part0.partIndex,
        partCount: part0.partCount,
        payloadSha256: part0.payloadSha256,
        plaintextLength: part0.plaintextLength,
        compression: part0.compression,
        cipher: part0.cipher,
        pbkdf2Iterations: part0.pbkdf2Iterations,
        payloadPart: 'AAAA',
      );
      final partConflict = session.add(conflictingPart);
      expect(partConflict.status, GannetPartStatus.conflict);
      expect(session.collectedCount, 1);

      final part1 = GannetEnvelope.parse(multiLines[1]);
      final shaMismatchPart = GannetEnvelope(
        transferId: part1.transferId,
        partIndex: part1.partIndex,
        partCount: part1.partCount,
        payloadSha256: '0' * 64,
        plaintextLength: part1.plaintextLength,
        compression: part1.compression,
        cipher: part1.cipher,
        pbkdf2Iterations: part1.pbkdf2Iterations,
        payloadPart: part1.payloadPart,
      );
      final shaConflict = session.add(shaMismatchPart);
      expect(shaConflict.status, GannetPartStatus.conflict);
      expect(session.collectedCount, 1);
      expect(session.missingPartIndices, [1]);
    });

    test('tampered sha yields ERR_CHECKSUM_MISMATCH', () {
      final envelope = GannetEnvelope.parse(singleRaw);
      final tampered = GannetEnvelope(
        transferId: envelope.transferId,
        partIndex: envelope.partIndex,
        partCount: envelope.partCount,
        payloadSha256: 'f' * 64,
        plaintextLength: envelope.plaintextLength,
        compression: envelope.compression,
        cipher: envelope.cipher,
        pbkdf2Iterations: envelope.pbkdf2Iterations,
        payloadPart: envelope.payloadPart,
      );

      final session = GannetTransferSession(tampered);
      expect(
        () => session.reconstruct(),
        _throwsTransferError('ERR_CHECKSUM_MISMATCH'),
      );
    });

    test('encrypted fixture reconstructs with passphrase and rejects missing/wrong',
        () {
      final envelope = GannetEnvelope.parse(encryptedRaw);
      final session = GannetTransferSession(envelope);

      expect(session.isEncrypted, isTrue);

      expect(
        () => session.reconstruct(),
        _throwsTransferError('ERR_PASSPHRASE_REQUIRED'),
      );
      expect(
        () => session.reconstruct(passphrase: 'wrong-passphrase'),
        _throwsTransferError('ERR_DECRYPTION_FAILED'),
      );

      final payload = session.reconstruct(passphrase: 'gannet-test-pass');
      expect(payload.items, hasLength(1));
      expect(
        payload.items.first.url.toString(),
        'http://127.0.0.1:8765/readm-smoke-2026-12-01.bin',
      );
      expect(payload.items.first.fileName, 'gannet-smoke-1.bin');
    });

    test('collector keeps two transfer ids separate', () {
      final multiPart0 = GannetEnvelope.parse(multiLines[0]);
      final encryptedEnv = GannetEnvelope.parse(encryptedRaw);

      final collector = GannetTransferCollector();
      collector.add(multiPart0);
      collector.add(encryptedEnv);

      expect(collector.sessions, hasLength(2));
      final multiSession = collector.sessionFor(multiPart0.transferId);
      final encryptedSession = collector.sessionFor(encryptedEnv.transferId);

      expect(multiSession, isNotNull);
      expect(encryptedSession, isNotNull);
      expect(multiSession!.isComplete, isFalse);
      expect(encryptedSession!.isComplete, isTrue);

      collector.remove(multiPart0.transferId);
      expect(collector.sessionFor(multiPart0.transferId), isNull);
      expect(collector.sessions, hasLength(1));
    });

    test('enforces bounded gzip decompression limit', () {
      final oversizedPlaintext = List<int>.filled(gannetMaxPayloadBytes + 1, 65);
      final compressed = gzip.encode(oversizedPlaintext);
      final encoded = base64Url.encode(compressed).replaceAll('=', '');

      final envelope = GannetEnvelope(
        transferId: '1' * 32,
        partIndex: 0,
        partCount: 1,
        payloadSha256: '0' * 64,
        plaintextLength: gannetMaxPayloadBytes,
        compression: gannetCompressionGzip,
        cipher: gannetCipherNone,
        pbkdf2Iterations: 100000,
        payloadPart: encoded,
      );

      final session = GannetTransferSession(envelope);
      expect(
        () => session.reconstruct(),
        _throwsTransferError('ERR_DECOMPRESSION_LIMIT'),
      );
    });
  });
}
