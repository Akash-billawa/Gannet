import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/qr_payload.dart';

void main() {
  group('classifyQrPayload', () {
    test('accepts and normalizes valid http and https URLs', () {
      final result = classifyQrPayload('  https://example.com/app.apk#release  ');

      expect(result.isDownloadLink, isTrue);
      expect(result.error, isNull);
      expect(result.url.toString(), 'https://example.com/app.apk');
    });

    test('rejects empty and whitespace-only payloads', () {
      final empty = classifyQrPayload('');
      final spaces = classifyQrPayload('   \n\t  ');

      expect(empty.isDownloadLink, isFalse);
      expect(empty.url, isNull);
      expect(empty.error, 'empty QR code');

      expect(spaces.isDownloadLink, isFalse);
      expect(spaces.url, isNull);
      expect(spaces.error, 'empty QR code');
    });

    test('rejects plain text without throwing', () {
      final result = classifyQrPayload('Just some plain text QR payload');

      expect(result.isDownloadLink, isFalse);
      expect(result.url, isNull);
      expect(result.error, isNotNull);
      expect(result.error, isNotEmpty);
    });

    test('rejects non-http schemes', () {
      for (final raw in const [
        'ftp://example.com/file.zip',
        'mailto:hello@example.com',
        'tel:+1234567890',
        'WIFI:T:WPA;S:Network;P:Secret;;',
      ]) {
        final result = classifyQrPayload(raw);
        expect(result.isDownloadLink, isFalse, reason: 'Should reject $raw');
        expect(result.url, isNull);
        expect(result.error, isNotNull);
      }
    });

    test('rejects embedded prose containing a URL', () {
      final result = classifyQrPayload(
        'Scan to download: https://example.com/installer.apk',
      );

      expect(result.isDownloadLink, isFalse);
      expect(result.url, isNull);
      expect(result.error, isNotNull);
    });
  });
}
