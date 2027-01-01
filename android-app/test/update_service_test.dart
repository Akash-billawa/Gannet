import 'dart:async';
import 'dart:collection';
import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/app_version.dart';
import 'package:readm/src/data/update_service.dart';

class _FakeFetcher implements GitHubFetcher {
  final List<Uri> requestedUris = <Uri>[];
  final Queue<Future<GitHubResponse> Function()> _responses =
      Queue<Future<GitHubResponse> Function()>();

  void enqueueResponse(GitHubResponse response) {
    _responses.add(() async => response);
  }

  void enqueueError(Object error) {
    _responses.add(() async => throw error);
  }

  @override
  Future<GitHubResponse> get(Uri uri) {
    requestedUris.add(uri);
    if (_responses.isEmpty) {
      throw StateError('No fake response queued for $uri');
    }
    return _responses.removeFirst()();
  }
}

Map<String, dynamic> _releaseJson({
  required String tagName,
  String? name,
  String? body,
  String? htmlUrl,
  bool draft = false,
  bool prerelease = false,
  List<Map<String, dynamic>> assets = const <Map<String, dynamic>>[],
}) {
  return <String, dynamic>{
    'tag_name': tagName,
    'name': name,
    'body': body,
    'html_url': htmlUrl ?? 'https://github.com/Akash-billawa/gannet-downloads/releases/tag/$tagName',
    'draft': draft,
    'prerelease': prerelease,
    'assets': assets,
  };
}

void main() {
  test('desktop-only releases return upToDate and request expected GitHub URI', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.0.8',
              name: 'Gannet Desktop 1.0.8',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'SetupGannet.exe',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.8/SetupGannet.exe',
                },
              ],
            ),
          ]),
        ),
      );

    final service = UpdateService(fetcher: fetcher);
    final result = await service.check();

    expect(
      fetcher.requestedUris.single.toString(),
      'https://api.github.com/repos/Akash-billawa/gannet-downloads/releases?per_page=30',
    );
    expect(result.status, UpdateCheckStatus.upToDate);
    expect(result.release, isNull);
    expect(result.message, 'No Android release has been published yet.');
  });

  test('skips desktop release and picks newest android release with apk', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.0.8',
              name: 'Desktop 1.0.8',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'SetupGannet.exe',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.8/SetupGannet.exe',
                },
              ],
            ),
            _releaseJson(
              tagName: 'android-v1.0.1',
              name: 'Gannet Android 1.0.1',
              body: 'Bug fixes',
              htmlUrl:
                  'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v1.0.1',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.0.1.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v1.0.1/Gannet-1.0.1.apk',
                },
              ],
            ),
          ]),
        ),
      );

    final service = UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final result = await service.check();

    expect(result.status, UpdateCheckStatus.updateAvailable);
    expect(result.release, isNotNull);
    expect(result.release!.version, const AppVersion(1, 0, 1));
    expect(result.release!.tagName, 'android-v1.0.1');
    expect(result.release!.title, 'Gannet Android 1.0.1');
    expect(result.release!.notes, 'Bug fixes');
    expect(
      result.release!.apkUrl,
      'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v1.0.1/Gannet-1.0.1.apk',
    );
    expect(result.release!.apkName, 'Gannet-1.0.1.apk');
  });

  test('equal or older Android release returns upToDate', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'android-v1.0.0',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.0.0.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v1.0.0/Gannet-1.0.0.apk',
                },
              ],
            ),
          ]),
        ),
      )
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'android-v0.9.9',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-0.9.9.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v0.9.9/Gannet-0.9.9.apk',
                },
              ],
            ),
          ]),
        ),
      );

    final service = UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 0),
    );
    expect((await service.check()).status, UpdateCheckStatus.upToDate);
    expect((await service.check()).status, UpdateCheckStatus.upToDate);
  });

  test('skips drafts, prereleases, and releases without apk; matches .APK and prefers gannet-named apk', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'android-v2.0.0',
              draft: true,
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-2.0.0.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v2.0.0/Gannet-2.0.0.apk',
                },
              ],
            ),
            _releaseJson(
              tagName: 'android-v1.9.0-rc1',
              prerelease: true,
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.9.0.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v1.9.0-rc1/Gannet-1.9.0.apk',
                },
              ],
            ),
            _releaseJson(
              tagName: 'android-v1.8.0',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'notes.txt',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/android-v1.8.0/notes.txt',
                },
              ],
            ),
            _releaseJson(
              tagName: 'android-v1.2.0',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'helper-debug.APK',
                  'browser_download_url':
                      'https://objects.githubusercontent.com/helper-debug.APK',
                },
                <String, dynamic>{
                  'name': 'Gannet-Universal.APK',
                  'browser_download_url':
                      'https://objects.githubusercontent.com/Gannet-Universal.APK',
                },
              ],
            ),
          ]),
        ),
      );

    final service = UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 0),
    );
    final result = await service.check();

    expect(result.status, UpdateCheckStatus.updateAvailable);
    expect(result.release!.version, const AppVersion(1, 2, 0));
    expect(result.release!.apkName, 'Gannet-Universal.APK');
    expect(
      result.release!.apkUrl,
      'https://objects.githubusercontent.com/Gannet-Universal.APK',
    );
  });

  test('rejects non-https or untrusted hosts for apkUrl and falls back to releases page for pageUrl', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'android-v1.1.0',
              htmlUrl: 'https://evil.example.com/release',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.1.0.apk',
                  'browser_download_url': 'http://github.com/insecure.apk',
                },
              ],
            ),
          ]),
        ),
      )
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'android-v1.1.0',
              htmlUrl:
                  'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v1.1.0',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.1.0.apk',
                  'browser_download_url': 'https://evil-github.com/payload.apk',
                },
              ],
            ),
          ]),
        ),
      );

    final service = UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 10),
    );

    final insecureResult = await service.check();
    expect(insecureResult.status, UpdateCheckStatus.updateAvailable);
    expect(insecureResult.release!.apkUrl, isNull);
    expect(insecureResult.release!.pageUrl, gannetGitHubReleasesPage);

    final evilHostResult = await service.check();
    expect(evilHostResult.status, UpdateCheckStatus.updateAvailable);
    expect(evilHostResult.release!.apkUrl, isNull);
    expect(
      evilHostResult.release!.pageUrl,
      'https://github.com/Akash-billawa/gannet-downloads/releases/tag/android-v1.1.0',
    );
  });

  test('handles HTTP errors, invalid JSON, malformed tags, and timeouts', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(const GitHubResponse(statusCode: 404, body: '{}'))
      ..enqueueResponse(const GitHubResponse(statusCode: 403, body: '{}'))
      ..enqueueResponse(const GitHubResponse(statusCode: 500, body: 'oops'))
      ..enqueueResponse(const GitHubResponse(statusCode: 200, body: '{bad json'))
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'nightly-build',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet.apk',
                  'browser_download_url': 'https://github.com/Gannet.apk',
                },
              ],
            ),
          ]),
        ),
      )
      ..enqueueError(TimeoutException('timed out'));

    final service = UpdateService(fetcher: fetcher);

    final r404 = await service.check();
    expect(r404.status, UpdateCheckStatus.upToDate);
    expect(r404.message, 'No releases found.');

    final r403 = await service.check();
    expect(r403.status, UpdateCheckStatus.failed);
    expect(r403.message, 'GitHub is limiting update checks. Try again later.');

    final r500 = await service.check();
    expect(r500.status, UpdateCheckStatus.failed);
    expect(r500.message, 'GitHub returned HTTP 500.');

    final rBadJson = await service.check();
    expect(rBadJson.status, UpdateCheckStatus.failed);
    expect(rBadJson.message, 'GitHub sent an unexpected response.');

    final rMalformedTag = await service.check();
    expect(rMalformedTag.status, UpdateCheckStatus.failed);
    expect(rMalformedTag.message, "Couldn't read the latest version.");

    final rTimeout = await service.check();
    expect(rTimeout.status, UpdateCheckStatus.failed);
    expect(rTimeout.message, 'The update check timed out.');
  });

  test('HttpGitHubFetcher performs real HTTP round-trip with expected headers', () async {
    final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    addTearDown(() => server.close(force: true));

    String? receivedUserAgent;
    String? receivedAccept;
    String? receivedApiVersion;

    unawaited(
      server.first.then((HttpRequest request) async {
        receivedUserAgent = request.headers.value(HttpHeaders.userAgentHeader);
        receivedAccept = request.headers.value(HttpHeaders.acceptHeader);
        receivedApiVersion = request.headers.value('X-GitHub-Api-Version');
        request.response.statusCode = 200;
        request.response.write('[]');
        await request.response.close();
      }),
    );

    final fetcher = HttpGitHubFetcher();
    final response = await fetcher.get(
      Uri.parse('http://127.0.0.1:${server.port}/releases'),
    );

    expect(response.statusCode, 200);
    expect(response.body, '[]');
    expect(receivedUserAgent, 'Gannet-Android');
    expect(receivedAccept, 'application/vnd.github+json');
    expect(receivedApiVersion, '2022-11-28');
  });

  test('picks APK from combined desktop and android release assets', () async {
    const expectedApkUrl =
        'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/Gannet-1.0.10.apk';
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.0.10',
              name: 'Gannet v1.0.10',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'SetupGannet.exe',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/SetupGannet.exe',
                },
                <String, dynamic>{
                  'name': 'stable.json',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/stable.json',
                },
                <String, dynamic>{
                  'name': 'Gannet-Connector-Chrome-v1.0.10.zip',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/Gannet-Connector-Chrome-v1.0.10.zip',
                },
                <String, dynamic>{
                  'name': 'Gannet-Connector-Firefox-v1.0.10.zip',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/Gannet-Connector-Firefox-v1.0.10.zip',
                },
                <String, dynamic>{
                  'name': 'SHA256SUMS-v1.0.10.txt',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/SHA256SUMS-v1.0.10.txt',
                },
                <String, dynamic>{
                  'name': 'Gannet-1.0.10.apk',
                  'browser_download_url': expectedApkUrl,
                },
              ],
            ),
          ]),
        ),
      );

    final service = UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 2),
    );
    final result = await service.check();

    expect(result.status, UpdateCheckStatus.updateAvailable);
    expect(result.release, isNotNull);
    expect(result.release!.version, const AppVersion(1, 0, 10));
    expect(result.release!.tagName, 'v1.0.10');
    expect(result.release!.apkName, 'Gannet-1.0.10.apk');
    expect(result.release!.apkUrl, expectedApkUrl);
  });

  test('compares 1.0.10 newer than 1.0.9 numerically (patch rollover)', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.0.10',
              name: 'Gannet v1.0.10',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'SetupGannet.exe',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/SetupGannet.exe',
                },
                <String, dynamic>{
                  'name': 'Gannet-1.0.10.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.10/Gannet-1.0.10.apk',
                },
              ],
            ),
          ]),
        ),
      )
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.0.9',
              name: 'Gannet v1.0.9',
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.0.9.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.0.9/Gannet-1.0.9.apk',
                },
              ],
            ),
          ]),
        ),
      );

    final newerCheck = await UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 9),
    ).check();
    expect(newerCheck.status, UpdateCheckStatus.updateAvailable);
    expect(newerCheck.release, isNotNull);
    expect(newerCheck.release!.version, const AppVersion(1, 0, 10));
    expect(newerCheck.release!.tagName, 'v1.0.10');
    expect(newerCheck.release!.apkName, 'Gannet-1.0.10.apk');

    final olderCheck = await UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 10),
    ).check();
    expect(olderCheck.status, UpdateCheckStatus.upToDate);
  });

  test('skips prerelease-flagged v1.1.0-rc1 and offers stable combined v1.1.0 over 1.0.10', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.1.0-rc1',
              name: 'Gannet v1.1.0-rc1',
              prerelease: true,
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.1.0-rc1.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.1.0-rc1/Gannet-1.1.0-rc1.apk',
                },
              ],
            ),
            _releaseJson(
              tagName: 'v1.1.0',
              name: 'Gannet v1.1.0',
              prerelease: false,
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'SetupGannet.exe',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.1.0/SetupGannet.exe',
                },
                <String, dynamic>{
                  'name': 'stable.json',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.1.0/stable.json',
                },
                <String, dynamic>{
                  'name': 'Gannet-1.1.0.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.1.0/Gannet-1.1.0.apk',
                },
              ],
            ),
          ]),
        ),
      );

    final result = await UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 10),
    ).check();

    expect(result.status, UpdateCheckStatus.updateAvailable);
    expect(result.release, isNotNull);
    expect(result.release!.version, const AppVersion(1, 1, 0));
    expect(result.release!.tagName, 'v1.1.0');
    expect(result.release!.apkName, 'Gannet-1.1.0.apk');
  });

  test('skips dash-suffixed tags even when GitHub does not flag them as prerelease', () async {
    final fetcher = _FakeFetcher()
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.1.0-rc1',
              name: 'Gannet v1.1.0-rc1',
              prerelease: false,
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.1.0-rc1.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.1.0-rc1/Gannet-1.1.0-rc1.apk',
                },
              ],
            ),
            _releaseJson(
              tagName: 'v1.1.0',
              name: 'Gannet v1.1.0',
              prerelease: false,
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.1.0.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.1.0/Gannet-1.1.0.apk',
                },
              ],
            ),
          ]),
        ),
      )
      ..enqueueResponse(
        GitHubResponse(
          statusCode: 200,
          body: jsonEncode(<Map<String, dynamic>>[
            _releaseJson(
              tagName: 'v1.1.0-rc1',
              name: 'Gannet v1.1.0-rc1',
              prerelease: false,
              assets: <Map<String, dynamic>>[
                <String, dynamic>{
                  'name': 'Gannet-1.1.0-rc1.apk',
                  'browser_download_url':
                      'https://github.com/Akash-billawa/gannet-downloads/releases/download/v1.1.0-rc1/Gannet-1.1.0-rc1.apk',
                },
              ],
            ),
          ]),
        ),
      );

    final service = UpdateService(
      fetcher: fetcher,
      currentVersion: const AppVersion(1, 0, 10),
    );

    final withStableFallback = await service.check();
    expect(withStableFallback.status, UpdateCheckStatus.updateAvailable);
    expect(withStableFallback.release, isNotNull);
    expect(withStableFallback.release!.version, const AppVersion(1, 1, 0));
    expect(withStableFallback.release!.tagName, 'v1.1.0');
    expect(withStableFallback.release!.apkName, 'Gannet-1.1.0.apk');

    final rcOnly = await service.check();
    expect(rcOnly.status, isNot(UpdateCheckStatus.updateAvailable));
    expect(rcOnly.release?.tagName, isNot('v1.1.0-rc1'));
  });
}
