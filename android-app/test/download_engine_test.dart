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

  test('pause mid-transfer throws DownloadPausedException and keeps partial file', () async {
    final fullPayload = Uint8List.fromList(List<int>.generate(1024, (i) => i % 251));
    final firstHalf = fullPayload.sublist(0, 400);
    final cancelToken = CancelToken();
    final pausedTriggered = Completer<void>();
    final immediateEngine = DownloadEngine(
      tempDirectoryProvider: () async => tempDir,
      progressInterval: Duration.zero,
    );

    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.bufferOutput = false;
      request.response.contentLength = fullPayload.length;
      request.response.headers.set(HttpHeaders.etagHeader, '"v1-etag"');
      request.response.headers.set(
        HttpHeaders.lastModifiedHeader,
        'Wed, 21 Oct 2015 07:28:00 GMT',
      );
      request.response.add(firstHalf);
      await request.response.flush();
      await pausedTriggered.future.timeout(
        const Duration(seconds: 2),
        onTimeout: () {},
      );
      try {
        request.response.add(fullPayload.sublist(400));
        await request.response.close();
      } catch (_) {}
    });

    late DownloadPausedException caught;
    final downloadFuture = immediateEngine.download(
      serverUri('/pausable.bin'),
      allocateName: (suggested) async => suggested,
      cancelToken: cancelToken,
      onProgress: (progress) {
        if (progress.receivedBytes >= 400 && !pausedTriggered.isCompleted) {
          cancelToken.pause();
          pausedTriggered.complete();
        }
      },
    ).then<void>((_) {}, onError: (Object err) {
      caught = err as DownloadPausedException;
    });

    await downloadFuture;

    expect(caught.receivedBytes, 400);
    expect(caught.totalBytes, 1024);
    expect(caught.etag, '"v1-etag"');
    expect(caught.lastModified, 'Wed, 21 Oct 2015 07:28:00 GMT');
    final partialFile = File(caught.partialPath);
    expect(await partialFile.exists(), isTrue);
    expect(await partialFile.readAsBytes(), firstHalf);
  });

  test('206 resume sends Range and If-Range, appends partial, and reports full bytes and total', () async {
    final fullPayload = Uint8List.fromList(List<int>.generate(1000, (i) => i % 251));
    final partialFile = File('${tempDir.path}/resume.bin');
    await partialFile.writeAsBytes(fullPayload.sublist(0, 400));

    String? seenRange;
    String? seenIfRange;

    server.listen((request) async {
      seenRange = request.headers.value(HttpHeaders.rangeHeader);
      seenIfRange = request.headers.value(HttpHeaders.ifRangeHeader);
      request.response.statusCode = HttpStatus.partialContent;
      request.response.headers.set(
        HttpHeaders.contentRangeHeader,
        'bytes 400-999/1000',
      );
      request.response.contentLength = 600;
      request.response.add(fullPayload.sublist(400));
      await request.response.close();
    });

    final progressEvents = <DownloadProgress>[];
    final result = await engine.download(
      serverUri('/resume.bin'),
      allocateName: (suggested) async => suggested,
      onProgress: progressEvents.add,
      resume: DownloadResumeInfo(
        partialPath: partialFile.path,
        receivedBytes: 400,
        etag: '"etag-1"',
        lastModified: 'Wed, 21 Oct 2015 07:28:00 GMT',
      ),
    );

    expect(seenRange, 'bytes=400-');
    expect(seenIfRange, '"etag-1"');
    expect(result.fileName, 'resume.bin');
    expect(result.bytes, 1000);
    expect(await result.file.readAsBytes(), fullPayload);
    expect(progressEvents, isNotEmpty);
    expect(progressEvents.last.receivedBytes, 1000);
    expect(progressEvents.last.totalBytes, 1000);
    expect(progressEvents.last.fraction, 1.0);
  });

  test('resume sends Last-Modified in If-Range when ETag is absent', () async {
    final fullPayload = Uint8List.fromList(List<int>.generate(200, (i) => i));
    final partialFile = File('${tempDir.path}/lastmod.bin');
    await partialFile.writeAsBytes(fullPayload.sublist(0, 50));

    String? seenIfRange;
    server.listen((request) async {
      seenIfRange = request.headers.value(HttpHeaders.ifRangeHeader);
      request.response.statusCode = HttpStatus.partialContent;
      request.response.headers.set(
        HttpHeaders.contentRangeHeader,
        'bytes 50-199/200',
      );
      request.response.contentLength = 150;
      request.response.add(fullPayload.sublist(50));
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/lastmod.bin'),
      allocateName: (suggested) async => suggested,
      resume: DownloadResumeInfo(
        partialPath: partialFile.path,
        receivedBytes: 50,
        lastModified: 'Wed, 21 Oct 2015 07:28:00 GMT',
      ),
    );

    expect(seenIfRange, 'Wed, 21 Oct 2015 07:28:00 GMT');
    expect(result.bytes, 200);
    expect(await result.file.readAsBytes(), fullPayload);
  });

  test('server ignoring Range with 200 restarts from 0 and truncates partial file', () async {
    final fullPayload = Uint8List.fromList(utf8.encode('fresh-complete-body'));
    final partialFile = File('${tempDir.path}/ignore_range.bin');
    await partialFile.writeAsString('stale-prefix-that-is-longer-than-expected');

    server.listen((request) async {
      request.response.statusCode = HttpStatus.ok;
      request.response.contentLength = fullPayload.length;
      request.response.add(fullPayload);
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/ignore_range.bin'),
      allocateName: (suggested) async => suggested,
      resume: DownloadResumeInfo(
        partialPath: partialFile.path,
        receivedBytes: 41,
      ),
    );

    expect(result.bytes, fullPayload.length);
    expect(await result.file.readAsBytes(), fullPayload);
  });

  test('If-Range validator mismatch triggers 200 restart from 0', () async {
    final newPayload = Uint8List.fromList(utf8.encode('new-version-bytes'));
    final partialFile = File('${tempDir.path}/versioned.bin');
    await partialFile.writeAsString('old-prefix');

    server.listen((request) async {
      final ifRange = request.headers.value(HttpHeaders.ifRangeHeader);
      if (ifRange == '"v2"') {
        request.response.statusCode = HttpStatus.partialContent;
        request.response.headers.set(
          HttpHeaders.contentRangeHeader,
          'bytes 10-16/17',
        );
        request.response.add(newPayload.sublist(10));
      } else {
        request.response.statusCode = HttpStatus.ok;
        request.response.contentLength = newPayload.length;
        request.response.headers.set(HttpHeaders.etagHeader, '"v2"');
        request.response.add(newPayload);
      }
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/versioned.bin'),
      allocateName: (suggested) async => suggested,
      resume: DownloadResumeInfo(
        partialPath: partialFile.path,
        receivedBytes: 10,
        etag: '"v1"',
      ),
    );

    expect(result.bytes, newPayload.length);
    expect(await result.file.readAsBytes(), newPayload);
  });

  test('resume when partial file is missing performs fresh download without Range header', () async {
    final payload = utf8.encode('brand-new-download');
    String? seenRange;
    String? seenIfRange;

    server.listen((request) async {
      seenRange = request.headers.value(HttpHeaders.rangeHeader);
      seenIfRange = request.headers.value(HttpHeaders.ifRangeHeader);
      request.response.statusCode = HttpStatus.ok;
      request.response.contentLength = payload.length;
      request.response.add(payload);
      await request.response.close();
    });

    final result = await engine.download(
      serverUri('/fresh.bin'),
      allocateName: (suggested) async => suggested,
      resume: DownloadResumeInfo(
        partialPath: '${tempDir.path}/nonexistent.bin',
        receivedBytes: 123,
        etag: '"old"',
      ),
    );

    expect(seenRange, isNull);
    expect(seenIfRange, isNull);
    expect(result.bytes, payload.length);
    expect(await result.file.readAsBytes(), payload);
  });

  test('416 Range Not Satisfiable and malformed Content-Range throw DownloadException', () async {
    final partialFile = File('${tempDir.path}/bad_range.bin');
    await partialFile.writeAsBytes(<int>[1, 2, 3, 4]);

    var mode = '416';
    server.listen((request) async {
      if (mode == '416') {
        request.response.statusCode = HttpStatus.requestedRangeNotSatisfiable;
        request.response.reasonPhrase = 'Range Not Satisfiable';
      } else if (mode == 'malformed') {
        request.response.statusCode = HttpStatus.partialContent;
        request.response.headers.set(HttpHeaders.contentRangeHeader, 'bytes invalid');
        request.response.write('x');
      } else {
        request.response.statusCode = HttpStatus.partialContent;
        request.response.headers.set(HttpHeaders.contentRangeHeader, 'bytes 0-9/10');
        request.response.write('x');
      }
      await request.response.close();
    });

    await expectLater(
      engine.download(
        serverUri('/bad_range.bin'),
        allocateName: (suggested) async => suggested,
        resume: DownloadResumeInfo(
          partialPath: partialFile.path,
          receivedBytes: 4,
        ),
      ),
      throwsA(
        isA<DownloadException>().having(
          (e) => e.message,
          'message',
          contains('HTTP 416'),
        ),
      ),
    );

    mode = 'malformed';
    await expectLater(
      engine.download(
        serverUri('/bad_range.bin'),
        allocateName: (suggested) async => suggested,
        resume: DownloadResumeInfo(
          partialPath: partialFile.path,
          receivedBytes: 4,
        ),
      ),
      throwsA(isA<DownloadException>()),
    );

    mode = 'mismatch';
    await expectLater(
      engine.download(
        serverUri('/bad_range.bin'),
        allocateName: (suggested) async => suggested,
        resume: DownloadResumeInfo(
          partialPath: partialFile.path,
          receivedBytes: 4,
        ),
      ),
      throwsA(isA<DownloadException>()),
    );
  });
}
