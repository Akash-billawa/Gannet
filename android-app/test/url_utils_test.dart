import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/url_utils.dart';

void main() {
  group('normalizeLinkInput', () {
    test('decodes single-encoded https link', () {
      expect(
        normalizeLinkInput('https%3A%2F%2Fexample.com%2Ffiles%2Fapp.zip'),
        'https://example.com/files/app.zip',
      );
    });

    test('decodes uppercase HTTP%3A link', () {
      expect(
        normalizeLinkInput('HTTP%3A%2F%2Fexample.com%2Ffile.bin'),
        'HTTP://example.com/file.bin',
      );
    });

    test('decodes double-encoded link exactly once', () {
      final result = normalizeLinkInput(
        'https%253A%252F%252Fexample.com%252Ffile.zip',
      );

      expect(result, 'https%3A%2F%2Fexample.com%2Ffile.zip');
      expect(result.startsWith('https%3A'), isTrue);
      expect(parseDownloadUri(result), isNull);
    });

    test('leaves malformed percent-encoding unchanged', () {
      expect(normalizeLinkInput('%E0%A4%A'), '%E0%A4%A');
      expect(
        normalizeLinkInput('https%3A%2F%2Fexample.com%2F%E0%A4%A'),
        'https%3A%2F%2Fexample.com%2F%E0%A4%A',
      );
    });

    test('leaves encoded ftp link unchanged', () {
      const encodedFtp = 'ftp%3A%2F%2Fexample.com%2Ffile.zip';
      expect(normalizeLinkInput(encodedFtp), encodedFtp);
    });

    test('leaves plain link unchanged and trims surrounding whitespace', () {
      const plain = 'https://example.com/file.zip?q=a%20b';
      expect(normalizeLinkInput(plain), plain);
      expect(
        normalizeLinkInput('  \t https://example.com/file.zip \n '),
        'https://example.com/file.zip',
      );
    });
  });

  group('parseDownloadUri', () {
    test('accepts valid http and https URIs case-insensitively', () {
      final httpUri = parseDownloadUri('HTTP://example.com/file.bin');
      final httpsUri = parseDownloadUri('Https://example.com:8443/a/b?x=1');

      expect(httpUri, isNotNull);
      expect(httpUri!.scheme, 'http');
      expect(httpUri.host, 'example.com');

      expect(httpsUri, isNotNull);
      expect(httpsUri!.scheme, 'https');
      expect(httpsUri.port, 8443);
      expect(httpsUri.query, 'x=1');
    });

    test('trims outer whitespace and removes fragment', () {
      final uri = parseDownloadUri(
        '  \t https://example.com/archive.zip?dl=1#top \n ',
      );

      expect(uri, isNotNull);
      expect(uri.toString(), 'https://example.com/archive.zip?dl=1');
      expect(uri!.hasFragment, isFalse);
    });

    test('rejects unsupported schemes', () {
      const invalid = [
        'ftp://example.com/file.zip',
        'javascript:alert(1)',
        'data:text/plain;base64,SGVsbG8=',
        'file:///etc/passwd',
        'mailto:user@example.com',
        'magnet:?xt=urn:btih:123456',
      ];

      for (final raw in invalid) {
        expect(parseDownloadUri(raw), isNull, reason: 'Should reject $raw');
      }
    });

    test('rejects missing host and userInfo', () {
      expect(parseDownloadUri('https:///path/to/file'), isNull);
      expect(parseDownloadUri('http://'), isNull);
      expect(parseDownloadUri('https://user:pass@example.com/file'), isNull);
      expect(parseDownloadUri('https://user@example.com/file'), isNull);
      expect(parseDownloadUri('https://@example.com/file'), isNull);
    });

    test('rejects empty, overlong, and control/whitespace-containing values', () {
      expect(parseDownloadUri(''), isNull);
      expect(parseDownloadUri('   \n\t  '), isNull);
      expect(parseDownloadUri('https://example.com/my file.zip'), isNull);
      expect(parseDownloadUri('https://example.com/my\tfile.zip'), isNull);
      expect(parseDownloadUri('https://example.com/my\x00file.zip'), isNull);
      expect(parseDownloadUri('https://example.com/my\x7ffile.zip'), isNull);

      final atLimit = 'https://example.com/${'a' * (2048 - 20)}';
      expect(atLimit.length, 2048);
      expect(parseDownloadUri(atLimit), isNotNull);

      final tooLong = '${atLimit}b';
      expect(tooLong.length, 2049);
      expect(parseDownloadUri(tooLong), isNull);
    });
  });

  group('fileNameFromHeaders', () {
    test('decodes URL path segment, ignores query, and handles trailing slash', () {
      expect(
        fileNameFromHeaders(
          url: Uri.parse('https://example.com/files/hello%20world.pdf?dl=1#v2'),
        ),
        'hello world.pdf',
      );
      expect(
        fileNameFromHeaders(url: Uri.parse('https://example.com/')),
        'download',
      );
      expect(
        fileNameFromHeaders(url: Uri.parse('https://example.com/releases/')),
        'releases',
      );
    });

    test('parses quoted and unquoted Content-Disposition filename', () {
      final url = Uri.parse('https://example.com/fallback.bin');

      expect(
        fileNameFromHeaders(
          contentDisposition: 'attachment; filename="annual report.pdf"',
          url: url,
        ),
        'annual report.pdf',
      );
      expect(
        fileNameFromHeaders(
          contentDisposition: 'attachment; filename=plain_name.tar.gz',
          url: url,
        ),
        'plain_name.tar.gz',
      );
    });

    test('prefers RFC 5987 filename* over filename and handles malformed fallback', () {
      final url = Uri.parse('https://example.com/fallback.bin');

      expect(
        fileNameFromHeaders(
          contentDisposition:
              'attachment; filename="ascii.pdf"; filename*=UTF-8\'\'%E2%82%AC%20rates.pdf',
          url: url,
        ),
        '€ rates.pdf',
      );

      expect(
        fileNameFromHeaders(
          contentDisposition:
              'attachment; filename="fallback.pdf"; filename*=UTF-8\'\'%ZZbad',
          url: url,
        ),
        'fallback.pdf',
      );

      expect(
        fileNameFromHeaders(
          contentDisposition: 'attachment; filename*=UTF-8\'\'%ZZbad',
          url: url,
        ),
        'fallback.bin',
      );
    });
  });

  group('sanitizeFileName', () {
    test('removes path traversal segments including encoded separators', () {
      expect(sanitizeFileName('../../etc/passwd'), 'passwd');
      expect(sanitizeFileName(r'C:\Users\test\secret.txt'), 'secret.txt');
      expect(sanitizeFileName('..%2F..%2Fpayload.apk'), 'payload.apk');
    });

    test('prefixes underscore for Windows reserved device names', () {
      expect(sanitizeFileName('CON'), '_CON');
      expect(sanitizeFileName('con.txt'), '_con.txt');
      expect(sanitizeFileName('prn.log'), '_prn.log');
      expect(sanitizeFileName('AUX'), '_AUX');
      expect(sanitizeFileName('NUL.bin'), '_NUL.bin');
      expect(sanitizeFileName('com1.dat'), '_com1.dat');
      expect(sanitizeFileName('LPT9.txt'), '_LPT9.txt');
      expect(sanitizeFileName('console.txt'), 'console.txt');
      expect(sanitizeFileName('COM0.txt'), 'COM0.txt');
    });

    test('strips control and invalid chars, collapses whitespace, preserves Unicode', () {
      expect(
        sanitizeFileName('  ..résumé\x00\x1f\x7f<>:"|?*   日本語.pdf.  '),
        'résumé 日本語.pdf',
      );
      expect(sanitizeFileName('...'), 'download');
      expect(sanitizeFileName('.'), 'download');
      expect(sanitizeFileName('..'), 'download');
      expect(sanitizeFileName(''), 'download');
    });

    test('caps length at 100 chars while preserving reasonable extension', () {
      final longName = '${'a' * 120}.tar.gz';
      final sanitized = sanitizeFileName(longName);

      expect(sanitized.length, 100);
      expect(sanitized.endsWith('.gz'), isTrue);

      final hugeExt = 'file.${'x' * 120}';
      final sanitizedHugeExt = sanitizeFileName(hugeExt);
      expect(sanitizedHugeExt.length, 100);
    });
  });

  group('uniqueFileName', () {
    test('performs case-insensitive deduplication with sensible extensions', () {
      expect(uniqueFileName('Report.pdf', ['other.pdf']), 'Report.pdf');
      expect(
        uniqueFileName('Report.pdf', ['report.pdf', 'Report (1).pdf']),
        'Report (2).pdf',
      );
      expect(
        uniqueFileName('README', ['readme', 'README (1)']),
        'README (2)',
      );
      expect(
        uniqueFileName('.bashrc', ['.BASHRC']),
        '.bashrc (1)',
      );
      expect(
        uniqueFileName('.env.local', ['.env.local']),
        '.env (1).local',
      );
    });
  });
}
