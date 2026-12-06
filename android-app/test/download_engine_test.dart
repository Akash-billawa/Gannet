import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';

void main() {
  late HttpServer server;
  late Directory tempDir;
  late DownloadEngine engine;

  Uri serverUri(String path) => Uri.parse('http://127.0.0.1:${server.port}$path');

  setUp(() async {
    server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    tempDir = await Directory.systemTemp.createTemp('readm_download_test_');
    engine = DownloadEngine(
      tempDirectoryProvider: () async => tempDir,
      progressInterval: const Duration(milliseconds: 20),
    );
  });

  tearDown(() async {
    await server.close(force: true);
    if (await tempDir.exists()) {
      await tempDir.delete(recursive: true);
    }
  });

  test('downloads bytes, writes file, and emits final progress with fraction 1.0', () async {
    final payload = Uint8List.fromList(List<int>.generate(4096, (i) => i % 251));
    String? seenAcceptEncoding;
    String? seenUserAgent;

    server.listen((request) async {
      seenAcceptEncoding = request.headers.value(HttpHeaders.acceptEncodingHeader);
      seenUserAgent = request.headers.value(HttpHeaders.userAgentHeader);
      request.response.statusCode = HttpStatus.ok;
      request.response.headers.contentType = ContentType('application', 'octet-stream');
      request.response.contentLength = payload.length;
      request.response.add(payload);
      await request.response.close();
    });

    final progressEvents = <DownloadProgress>[];
    final result = await engine.download(
      serverUri('/assets/data.bin'),
      allocateName: (suggested) async => suggested,
      onProgress: progressEvents.add,
    );

    expect(seenAcceptEncoding, 'identity');
    expect(seenUserAgent, contains('Gannet'));
    expect(result.fileName, 'data.bin');
    expect(result.bytes, payload.length);
    expect(await result.file.exists(), isTrue);
    expect(await result.file.readAsBytes(), payload);

    expect(progressEvents, isNotEmpty);
    final last = progressEvents.last;
    expect(last.receivedBytes, payload.length);
    expect(last.totalBytes, payload.length);
    expect(last.fraction, 1.0);
    expect(last.bytesPerSecond, greaterThanOrEqualTo(0.0));
  });

  test('derives filename from percent-encoded URL path', () async {
    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.write('hello');
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/files/my%20notes%20v1.txt?token=123'),
      allocateName: (suggested) async => suggested,
    );

    expect(result.fileName, 'my notes v1.txt');
    expect(await result.file.readAsString(), 'hello');
  });

  test('derives filename from Content-Disposition filename*', () async {
    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.headers.set(
        'content-disposition',
        "attachment; filename=\"fallback.txt\"; filename*=UTF-8''%E2%82%AC%20invoice.pdf",
      );
      request.response.write('pdf-bytes');
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/download'),
      allocateName: (suggested) async => suggested,
    );

    expect(result.fileName, '€ invoice.pdf');
    expect(await result.file.exists(), isTrue);
  });

  test('derives filename from Content-Disposition quoted filename', () async {
    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.headers.set(
        'content-disposition',
        'attachment; filename="quarterly report.csv"',
      );
      request.response.write('a,b\n1,2\n');
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/export'),
      allocateName: (suggested) async => suggested,
    );

    expect(result.fileName, 'quarterly report.csv');
    expect(await result.file.readAsString(), 'a,b\n1,2\n');
  });

  test('throws DownloadException on 404 and leaves no file on disk', () async {
    server.listen((request) async {
      request.response.statusCode = HttpStatus.notFound;
      request.response.reasonPhrase = 'Not Found';
      request.response.write('missing');
      await request.response.close();
    });

    await expectLater(
      engine.download(
        serverUri('/missing.zip'),
        allocateName: (suggested) async => suggested,
      ),
      throwsA(
        isA<DownloadException>().having(
          (e) => e.message,
          'message',
          contains('HTTP 404'),
        ),
      ),
    );

    expect(await tempDir.list().toList(), isEmpty);
  });

  test('rejects non-http scheme and empty host before any network call', () async {
    var hitServer = false;
    server.listen((request) async {
      hitServer = true;
      await request.response.close();
    });

    await expectLater(
      engine.download(
        Uri.parse('ftp://127.0.0.1:${server.port}/file.bin'),
        allocateName: (suggested) async => suggested,
      ),
      throwsA(isA<DownloadException>()),
    );

    await expectLater(
      engine.download(
        Uri.parse('http:///file.bin'),
        allocateName: (suggested) async => suggested,
      ),
      throwsA(isA<DownloadException>()),
    );

    expect(hitServer, isFalse);
  });

  test('follows 302 redirect and downloads target payload', () async {
    server.listen((request) async {
      if (request.uri.path == '/start') {
        request.response.statusCode = HttpStatus.movedTemporarily;
        request.response.headers.set(
          HttpHeaders.locationHeader,
          '/final-payload',
        );
        await request.response.close();
        return;
      }
      request.response.statusCode = HttpStatus.ok;
      request.response.write('redirected-ok');
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/start'),
      allocateName: (suggested) async => '$suggested.txt',
    );

    expect(result.fileName, 'start.txt');
    expect(await result.file.readAsString(), 'redirected-ok');
  });

  test('handles chunked response with unknown Content-Length', () async {
    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.contentLength = -1;
      request.response.headers.chunkedTransferEncoding = true;
      request.response.add(utf8.encode('chunk-one-'));
      await request.response.flush();
      request.response.add(utf8.encode('chunk-two'));
      await request.response.close();
    });

    final progressEvents = <DownloadProgress>[];
    final result = await engine.download(
      serverUri('/stream.txt'),
      allocateName: (suggested) async => suggested,
      onProgress: progressEvents.add,
    );

    expect(await result.file.readAsString(), 'chunk-one-chunk-two');
    expect(result.bytes, 'chunk-one-chunk-two'.length);
    expect(progressEvents, isNotEmpty);
    for (final event in progressEvents) {
      expect(event.totalBytes, isNull);
      expect(event.fraction, isNull);
    }
    expect(progressEvents.last.receivedBytes, result.bytes);
  });

  test('cancellation mid-transfer throws DownloadCancelledException and deletes partial file', () async {
    final cancelToken = CancelToken();
    final chunkSent = Completer<void>();

    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.contentLength = 1024 * 1024;
      request.response.add(List<int>.filled(64 * 1024, 65));
      await request.response.flush();
      if (!chunkSent.isCompleted) {
        chunkSent.complete();
      }
      await Future<void>.delayed(const Duration(milliseconds: 100));
      try {
        request.response.add(List<int>.filled(64 * 1024, 66));
        await request.response.close();
      } catch (_) {}
    });

    final downloadFuture = engine.download(
      serverUri('/large.bin'),
      allocateName: (suggested) async => suggested,
      cancelToken: cancelToken,
      onProgress: (progress) {
        if (progress.receivedBytes > 0) {
          cancelToken.cancel();
        }
      },
    );

    await chunkSent.future;
    cancelToken.cancel();

    await expectLater(
      downloadFuture,
      throwsA(isA<DownloadCancelledException>()),
    );

    expect(await tempDir.list().toList(), isEmpty);
  });

  test('rejects unsafe allocated file names without creating files', () async {
    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.write('payload');
      await request.response.close();
    });

    for (final unsafe in const ['../evil.bin', 'sub/evil.bin', r'a\b', '.', '..', '']) {
      await expectLater(
        engine.download(
          serverUri('/file.bin'),
          allocateName: (_) async => unsafe,
        ),
        throwsA(isA<DownloadException>()),
        reason: 'Should reject allocated name "$unsafe"',
      );
    }

    expect(await tempDir.list().toList(), isEmpty);
  });

  test('captures mime type before semicolon and handles absent Content-Type', () async {
    server.listen((request) async {
      if (request.uri.path == '/pdf') {
        request.response.statusCode = HttpStatus.ok;
        request.response.headers.set(
          HttpHeaders.contentTypeHeader,
          'application/pdf; charset=utf-8',
        );
        request.response.write('pdf');
      } else {
        request.response.statusCode = HttpStatus.ok;
        request.response.headers.removeAll(HttpHeaders.contentTypeHeader);
        request.response.write('raw');
      }
      await request.response.close();
    });

    final withMime = await engine.download(
      serverUri('/pdf'),
      allocateName: (_) async => 'doc.pdf',
    );
    expect(withMime.mimeType, 'application/pdf');

    final withoutMime = await engine.download(
      serverUri('/raw'),
      allocateName: (_) async => 'raw.bin',
    );
    expect(withoutMime.mimeType, isNull);
  });

  test('emits intermediate progress for payloads larger than 256 KiB', () async {
    const totalSize = 600 * 1024;
    final chunk = Uint8List(128 * 1024);

    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.contentLength = totalSize;
      for (var sent = 0; sent < totalSize; sent += chunk.length) {
        final remaining = totalSize - sent;
        final size = remaining < chunk.length ? remaining : chunk.length;
        request.response.add(chunk.sublist(0, size));
        await request.response.flush();
      }
      await request.response.close();
    });

    final slowIntervalEngine = DownloadEngine(
      tempDirectoryProvider: () async => tempDir,
      progressInterval: const Duration(hours: 1),
    );
    final events = <DownloadProgress>[];

    final result = await slowIntervalEngine.download(
      serverUri('/big.bin'),
      allocateName: (suggested) async => suggested,
      onProgress: events.add,
    );

    expect(result.bytes, totalSize);
    expect(events.length, greaterThanOrEqualTo(2));
    expect(events.last.receivedBytes, totalSize);
    expect(events.last.fraction, 1.0);
  });
}
