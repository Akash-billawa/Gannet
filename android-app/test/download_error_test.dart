import 'dart:async';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/download_error.dart';
import 'package:readm/src/core/download_models.dart';

void main() {
  group('describeDownloadError', () {
    test('maps DownloadCancelledException with null rawDetails', () {
      final info = describeDownloadError(const DownloadCancelledException());

      expect(info.summary, 'Download cancelled.');
      expect(info.rawDetails, isNull);
    });

    test('maps TimeoutException and timed out text', () {
      final error = TimeoutException('Request timed out after 20s');
      final info = describeDownloadError(error);

      expect(info.summary, 'The server did not respond in time.');
      expect(info.rawDetails, error.toString());

      final wrapped = describeDownloadError(
        const DownloadException('Download failed: SocketException: Connection timed out'),
      );
      expect(wrapped.summary, 'The server did not respond in time.');
    });

    test('maps SocketException with OSError 111 using uri host and without port', () {
      const error = SocketException(
        'Connection failed',
        osError: OSError('Connection refused', 111),
      );
      final withUri = describeDownloadError(
        error,
        uri: Uri.parse('https://Example.COM:8080/archive.zip'),
      );

      expect(withUri.summary, 'Could not connect to example.com.');
      expect(withUri.summary, isNot(contains(':8080')));
      expect(withUri.rawDetails, error.toString());

      final withoutUri = describeDownloadError(error);
      expect(withoutUri.summary, 'Could not connect.');
    });

    test('extracts host without port from connection refused message text', () {
      final info = describeDownloadError(
        const DownloadException(
          'Download failed: SocketException: Connection refused on CDN.Example.org:8080',
        ),
      );

      expect(info.summary, 'Could not connect to cdn.example.org.');
      expect(info.summary, isNot(contains(':8080')));
    });

    test('prefers supplied uri host over host in error message', () {
      final info = describeDownloadError(
        const DownloadException(
          'Download failed: SocketException: Connection refused on other.example.net:8080',
        ),
        uri: Uri.parse('https://Preferred.Example.COM:8080/file.bin'),
      );

      expect(info.summary, 'Could not connect to preferred.example.com.');
      expect(info.summary, isNot(contains(':8080')));
    });

    test('maps network unreachable and no route to host to offline summary', () {
      const unreachable = SocketException(
        'Network unreachable',
        osError: OSError('Network is unreachable', 101),
      );
      expect(
        describeDownloadError(unreachable).summary,
        'This device appears to be offline.',
      );

      final noRoute = describeDownloadError(
        const DownloadException('Download failed: SocketException: No route to host'),
      );
      expect(noRoute.summary, 'This device appears to be offline.');
    });

    test('maps HandshakeException and TLS certificate errors', () {
      const handshake = HandshakeException('Handshake error in client');
      final withUri = describeDownloadError(
        handshake,
        uri: Uri.parse('https://Secure.Example.COM:8080/payload.bin'),
      );
      expect(
        withUri.summary,
        'Could not establish a secure connection to secure.example.com.',
      );
      expect(withUri.summary, isNot(contains(':8080')));
      expect(withUri.rawDetails, handshake.toString());

      final withoutHost = describeDownloadError(handshake);
      expect(
        withoutHost.summary,
        'Could not establish a secure connection.',
      );

      final cert = describeDownloadError(
        const DownloadException(
          'Download failed: HandshakeException: CERTIFICATE_VERIFY_FAILED',
        ),
        uri: Uri.parse('https://badcert.example.com/file.zip'),
      );
      expect(
        cert.summary,
        'Could not establish a secure connection to badcert.example.com.',
      );
    });

    test('maps Failed host lookup and extracts lowercased host without port', () {
      final withHost = describeDownloadError(
        const DownloadException(
          "Download failed: SocketException: Failed host lookup: 'Files.Example.COM:8080' (OS Error: No address associated with hostname)",
        ),
      );

      expect(withHost.summary, 'Could not find files.example.com.');
      expect(withHost.summary, isNot(contains(':8080')));
      expect(withHost.rawDetails, contains('Failed host lookup'));

      final withoutHost = describeDownloadError(
        const DownloadException('Download failed: nodename nor servname provided'),
      );
      expect(withoutHost.summary, 'Could not find the server.');
    });

    test('maps HTTP 404, 410, 4xx, 5xx, and other status codes', () {
      final notFound = describeDownloadError(
        const DownloadException('HTTP 404 Not Found'),
      );
      expect(
        notFound.summary,
        'That file is not available on the server (404).',
      );
      expect(notFound.rawDetails, 'DownloadException: HTTP 404 Not Found');

      expect(
        describeDownloadError(const DownloadException('HTTP 410 Gone')).summary,
        'That file is not available on the server (410).',
      );
      expect(
        describeDownloadError(const DownloadException('HTTP 403 Forbidden'))
            .summary,
        'The server rejected the download (403).',
      );
      expect(
        describeDownloadError(
          const DownloadException('HTTP 503 Service Unavailable'),
        ).summary,
        'The server had a problem (503).',
      );
      expect(
        describeDownloadError(const DownloadException('HTTP 302 Found')).summary,
        'The server returned an error (302).',
      );
    });

    test('maps file writing and out-of-space errors', () {
      final noSpace = describeDownloadError(
        const DownloadException(
          'Failed writing download: FileSystemException: Write failed, OS Error: No space left on device, errno = 28',
        ),
      );
      expect(
        noSpace.summary,
        'There is not enough free space on this device.',
      );
      expect(noSpace.rawDetails, contains('No space left'));

      final genericIo = describeDownloadError(
        const FileSystemException('Cannot open file', '/tmp/a.bin'),
      );
      expect(genericIo.summary, 'Could not save the file on this device.');
    });

    test('maps validation and unsafe filename DownloadExceptions', () {
      expect(
        describeDownloadError(
          const DownloadException('Unsupported URL scheme: ftp'),
        ).summary,
        'That link cannot be downloaded.',
      );
      expect(
        describeDownloadError(
          const DownloadException('Download URL must include a host'),
        ).summary,
        'That link cannot be downloaded.',
      );
      expect(
        describeDownloadError(
          const DownloadException('Unsafe allocated file name: ..'),
        ).summary,
        'That link cannot be downloaded.',
      );
    });

    test('maps generic Exception to Download failed. with rawDetails', () {
      final error = Exception('Unexpected internal state');
      final info = describeDownloadError(error);

      expect(info.summary, 'Download failed.');
      expect(info.rawDetails, error.toString());
    });

    test('passes through Interrupted. String and DownloadException messages verbatim', () {
      const interruptedMessage =
          'Interrupted. The app was closed before this finished.';

      final stringInfo = describeDownloadError(interruptedMessage);
      expect(stringInfo.summary, interruptedMessage);
      expect(stringInfo.rawDetails, interruptedMessage);

      final exceptionInfo = describeDownloadError(
        const DownloadException(interruptedMessage),
      );
      expect(exceptionInfo.summary, interruptedMessage);
      expect(
        exceptionInfo.rawDetails,
        'DownloadException: $interruptedMessage',
      );
    });
  });
}
