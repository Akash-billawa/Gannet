import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/shared_link.dart';

void main() {
  group('extractSharedLink', () {
    test('extracts plain http and https URLs', () {
      expect(
        extractSharedLink('https://example.com/file.zip'),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink('http://example.com:8080/releases/app.apk?dl=1'),
        'http://example.com:8080/releases/app.apk?dl=1',
      );
    });

    test('extracts URL inside a sentence', () {
      expect(
        extractSharedLink(
          'Download the build from https://example.com/a/b?x=1&y=2 when ready',
        ),
        'https://example.com/a/b?x=1&y=2',
      );
    });

    test('trims trailing punctuation and surrounding angle brackets', () {
      expect(
        extractSharedLink('See https://example.com/file.zip.'),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink('Here it is: https://example.com/file.zip, thanks!'),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink('Link; https://example.com/file.zip;'),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink('(https://example.com/file.zip).'),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink("Check 'https://example.com/file.zip'"),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink('<https://example.com/file.zip>'),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink('Link: <https://example.com/file.zip>.'),
        'https://example.com/file.zip',
      );
      expect(
        extractSharedLink('https://en.wikipedia.org/wiki/Foo_(bar).'),
        'https://en.wikipedia.org/wiki/Foo_(bar)',
      );
    });

    test('returns null when no valid http(s) URL exists', () {
      expect(extractSharedLink(''), isNull);
      expect(extractSharedLink('   \n\t  '), isNull);
      expect(extractSharedLink('Just some text without links'), isNull);
      expect(extractSharedLink('ftp://example.com/file.zip'), isNull);
      expect(extractSharedLink('mailto:user@example.com'), isNull);
      expect(extractSharedLink('https://'), isNull);
      expect(extractSharedLink('https://user@example.com/secret.zip'), isNull);
    });

    test('returns the first valid URL when multiple URLs are present', () {
      expect(
        extractSharedLink(
          'Primary https://first.example.com/a.zip or mirror http://second.example.com/b.zip',
        ),
        'https://first.example.com/a.zip',
      );
      expect(
        extractSharedLink(
          'Broken https:// then valid https://second.example.com/b.zip',
        ),
        'https://second.example.com/b.zip',
      );
    });

    test('handles surrounding whitespace and newlines', () {
      expect(
        extractSharedLink('  \n\thttps://example.com/file.zip\n\nMore info  '),
        'https://example.com/file.zip',
      );
    });

    test('accepts uppercase and mixed-case schemes', () {
      expect(
        extractSharedLink('HTTPS://EXAMPLE.COM/FILE.ZIP'),
        'HTTPS://EXAMPLE.COM/FILE.ZIP',
      );
      expect(
        extractSharedLink('Download Http://Example.com/archive.tar.gz now'),
        'Http://Example.com/archive.tar.gz',
      );
    });
  });
}
