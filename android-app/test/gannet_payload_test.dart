import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/gannet_payload.dart';

Matcher _throwsInvalidPayloadJson() => throwsA(
      isA<GannetTransferException>().having(
        (e) => e.code,
        'code',
        'ERR_INVALID_PAYLOAD_JSON',
      ),
    );

void main() {
  group('parseGannetPayload', () {
    test('parses valid http/https items and skips unsupported or invalid ones',
        () {
      final jsonText = jsonEncode(<String, dynamic>{
        'kind': 'gannet.download-list',
        'version': 1,
        'globalOmissions': ['Skipped desktop local folder', 42, ''],
        'items': <Map<String, dynamic>>[
          <String, dynamic>{
            'kind': 'http',
            'url': 'http://example.com/archive.zip',
            'fileName': 'archive.zip',
          },
          <String, dynamic>{
            'kind': 'HTTPS',
            'url': 'https://example.com/installer.apk#frag',
            'fileName': 'installer.apk',
          },
          <String, dynamic>{
            'kind': 'magnet',
            'url': 'magnet:?xt=urn:btih:1234',
          },
          <String, dynamic>{
            'kind': 'http',
            'url': 'ftp://example.com/bad.bin',
          },
          <String, dynamic>{
            'kind': 'http',
            'fileName': 'missing-url.bin',
          },
        ],
      });

      final payload = parseGannetPayload(jsonText);

      expect(payload.items, hasLength(2));
      expect(payload.skipped, hasLength(3));
      expect(payload.omissions, ['Skipped desktop local folder']);

      expect(
        payload.items[0].url.toString(),
        'http://example.com/archive.zip',
      );
      expect(payload.items[0].fileName, 'archive.zip');

      expect(
        payload.items[1].url.toString(),
        'https://example.com/installer.apk',
      );
      expect(payload.items[1].fileName, 'installer.apk');
    });

    test('parses the multi fixture payload.json', () {
      final fixtureJson =
          File('test/fixtures/gannet_payload.json').readAsStringSync();
      final payload = parseGannetPayload(fixtureJson);

      expect(payload.items, hasLength(6));
      expect(payload.skipped, isEmpty);
      expect(payload.omissions, isEmpty);
      expect(payload.items.first.fileName, 'gannet-smoke-1.bin');
      expect(payload.items.last.fileName, 'gannet-smoke-6.bin');
    });

    test('throws ERR_INVALID_PAYLOAD_JSON on invalid root structures', () {
      expect(
        () => parseGannetPayload('not json'),
        _throwsInvalidPayloadJson(),
      );
      expect(
        () => parseGannetPayload('[]'),
        _throwsInvalidPayloadJson(),
      );
      expect(
        () => parseGannetPayload(
          jsonEncode(<String, dynamic>{
            'kind': 'gannet.wrong-kind',
            'version': 1,
            'items': <dynamic>[],
          }),
        ),
        _throwsInvalidPayloadJson(),
      );
      expect(
        () => parseGannetPayload(
          jsonEncode(<String, dynamic>{
            'kind': 'gannet.download-list',
            'version': 2,
            'items': <dynamic>[],
          }),
        ),
        _throwsInvalidPayloadJson(),
      );
      expect(
        () => parseGannetPayload(
          jsonEncode(<String, dynamic>{
            'kind': 'gannet.download-list',
            'version': 1,
            'items': 'not-an-array',
          }),
        ),
        _throwsInvalidPayloadJson(),
      );
    });
  });
}
