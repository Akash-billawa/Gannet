import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/gannet_envelope.dart';

void main() {
  late String singleRaw;
  late Map<String, dynamic> validMap;

  setUpAll(() {
    singleRaw = File('test/fixtures/gannet_single.txt').readAsStringSync().trim();
    validMap = Map<String, dynamic>.from(
      jsonDecode(singleRaw) as Map<String, dynamic>,
    );
  });

  String encodeWith(void Function(Map<String, dynamic> copy) mutate) {
    final copy = Map<String, dynamic>.from(validMap);
    mutate(copy);
    return jsonEncode(copy);
  }

  void expectRejects(String raw, String reason) {
    expect(
      () => GannetEnvelope.parse(raw),
      throwsA(isA<GannetEnvelopeException>()),
      reason: reason,
    );
  }

  group('GannetEnvelope', () {
    test('parses the C# single fixture accurately', () {
      final envelope = GannetEnvelope.parse(singleRaw);

      expect(envelope.transferId, '8e8f586c0ab4416c16d2c85d1f13e5a7');
      expect(envelope.partIndex, 0);
      expect(envelope.partCount, 1);
      expect(
        envelope.payloadSha256,
        '8e0015d67f1cefa1b004f7fe9977d287bf2b6397c654106229e08955047863d8',
      );
      expect(envelope.plaintextLength, 223);
      expect(envelope.compression, gannetCompressionGzip);
      expect(envelope.cipher, gannetCipherNone);
      expect(envelope.pbkdf2Iterations, 100000);
      expect(envelope.payloadPart, isNotEmpty);
      expect(envelope.isEncrypted, isFalse);
    });

    test('looksLikeEnvelope identifies envelopes cheaply without throwing', () {
      expect(GannetEnvelope.looksLikeEnvelope(singleRaw), isTrue);
      expect(GannetEnvelope.looksLikeEnvelope('  $singleRaw\n'), isTrue);
      expect(
        GannetEnvelope.looksLikeEnvelope('https://example.com/archive.zip'),
        isFalse,
      );
      expect(GannetEnvelope.looksLikeEnvelope('random text payload'), isFalse);
      expect(GannetEnvelope.looksLikeEnvelope(''), isFalse);
    });

    test('rejects malformed envelopes', () {
      expectRejects(
        encodeWith((m) => m.remove('p')),
        'missing required key p',
      );
      expectRejects(
        encodeWith((m) => m['extra'] = 1),
        'extra unexpected key',
      );
      expectRejects(
        encodeWith((m) => m['t'] = 'gannet.other'),
        'wrong t value',
      );
      expectRejects(
        encodeWith((m) => m['v'] = 2),
        'unsupported v=2',
      );
      expectRejects(
        encodeWith((m) => m['id'] = '8E8F586C0AB4416C16D2C85D1F13E5A7'),
        'uppercase id',
      );
      expectRejects(
        encodeWith((m) => m['id'] = '8e8f586c0ab4416c16d2c85d1f13e5a'),
        'short id (31 chars)',
      );
      expectRejects(
        encodeWith((m) => m['id'] = '8e8f586c0ab4416c16d2c85d1f13e5a70'),
        'long id (33 chars)',
      );
      expectRejects(
        encodeWith((m) => m['i'] = -1),
        'negative part index i=-1',
      );
      expectRejects(
        encodeWith((m) => m['i'] = 1),
        'part index i>=n',
      );
      expectRejects(
        encodeWith((m) {
          m['i'] = 0;
          m['n'] = 0;
        }),
        'part count n=0',
      );
      expectRejects(
        encodeWith((m) => m['n'] = 201),
        'part count n=201',
      );
      expectRejects(
        encodeWith(
          (m) => m['sha'] =
              '8E0015D67F1CEFA1B004F7FE9977D287BF2B6397C654106229E08955047863D8',
        ),
        'uppercase sha',
      );
      expectRejects(
        encodeWith((m) => m['sha'] = '8e0015d6'),
        'wrong sha length',
      );
      expectRejects(
        encodeWith((m) => m['len'] = -1),
        'negative len=-1',
      );
      expectRejects(
        encodeWith((m) => m['len'] = 65537),
        'len=65537 exceeds max',
      );
      expectRejects(
        encodeWith((m) => m['cmp'] = 'br'),
        'unsupported compression br',
      );
      expectRejects(
        encodeWith((m) => m['cry'] = 'xor'),
        'unsupported cipher xor',
      );
      expectRejects(
        encodeWith((m) => m['iter'] = 9999),
        'iter=9999 below minimum',
      );
      expectRejects(
        encodeWith((m) => m['iter'] = 600001),
        'iter=600001 above maximum',
      );
      expectRejects(
        encodeWith((m) => m['p'] = 'abcd+efg'),
        'p containing +',
      );
      expectRejects(
        encodeWith((m) => m['p'] = 'abcdefg='),
        'p containing =',
      );
      expectRejects(
        encodeWith((m) => m['p'] = 'abcd efg'),
        'p containing space',
      );
      expectRejects(
        encodeWith((m) => m['p'] = 'abcde'),
        'p with invalid unpadded length mod 4 == 1',
      );
      expectRejects(
        encodeWith((m) => m['p'] = 'A' * 4100),
        'envelope exceeding 4096 chars',
      );
      expectRejects('[]', 'non-object JSON');
      expectRejects('{not-json', 'invalid JSON');
    });
  });
}
