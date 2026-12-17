import 'dart:async';
import 'dart:convert';
import 'dart:io';

import '../core/app_version.dart';

const String gannetGitHubRepo = 'Akash-billawa/gannet-downloads';
const String gannetGitHubReleasesPage =
    'https://github.com/Akash-billawa/gannet-downloads/releases';

/// Raw HTTP response returned by a [GitHubFetcher].
class GitHubResponse {
  const GitHubResponse({
    required this.statusCode,
    required this.body,
  });

  final int statusCode;
  final String body;
}

/// Network seam for fetching GitHub API endpoints.
abstract class GitHubFetcher {
  Future<GitHubResponse> get(Uri uri);
}

/// Unauthenticated `dart:io` [GitHubFetcher] with bounded timeout and body size.
class HttpGitHubFetcher implements GitHubFetcher {
  HttpGitHubFetcher({
    HttpClient Function()? clientFactory,
    this.timeout = const Duration(seconds: 8),
  }) : _clientFactory = clientFactory;

  static const int _maxBodyChars = 2 * 1024 * 1024;

  final HttpClient Function()? _clientFactory;
  final Duration timeout;

  @override
  Future<GitHubResponse> get(Uri uri) async {
    final client = (_clientFactory ?? HttpClient.new)();
    client.connectionTimeout = timeout;
    try {
      return await _performGet(client, uri).timeout(timeout);
    } finally {
      client.close(force: true);
    }
  }

  Future<GitHubResponse> _performGet(HttpClient client, Uri uri) async {
    final request = await client.getUrl(uri);
    request.headers.set(HttpHeaders.userAgentHeader, 'Gannet-Android');
    request.headers.set(HttpHeaders.acceptHeader, 'application/vnd.github+json');
    request.headers.set('X-GitHub-Api-Version', '2022-11-28');

    final response = await request.close();
    final buffer = StringBuffer();
    await for (final chunk in response.transform(utf8.decoder)) {
      if (buffer.length + chunk.length > _maxBodyChars) {
        throw const FormatException('Response body exceeded maximum length.');
      }
      buffer.write(chunk);
    }
    return GitHubResponse(
      statusCode: response.statusCode,
      body: buffer.toString(),
    );
  }
}

/// Metadata describing an Android-capable GitHub release.
class AppRelease {
  const AppRelease({
    required this.version,
    required this.tagName,
    required this.title,
    required this.notes,
    required this.pageUrl,
    this.apkUrl,
    this.apkName,
  });

  final AppVersion version;
  final String tagName;
  final String title;
  final String notes;
  final String pageUrl;
  final String? apkUrl;
  final String? apkName;
}

/// Outcome category for an update check.
enum UpdateCheckStatus { updateAvailable, upToDate, failed }

/// Result of checking for an application update.
class UpdateCheckResult {
  const UpdateCheckResult._({
    required this.status,
    this.release,
    this.message,
  });

  const UpdateCheckResult.available(AppRelease release)
      : this._(
          status: UpdateCheckStatus.updateAvailable,
          release: release,
        );

  const UpdateCheckResult.upToDate([String? message])
      : this._(
          status: UpdateCheckStatus.upToDate,
          message: message,
        );

  const UpdateCheckResult.failed(String message)
      : this._(
          status: UpdateCheckStatus.failed,
          message: message,
        );

  final UpdateCheckStatus status;
  final AppRelease? release;
  final String? message;
}

/// Seam for checking whether a newer Android release exists.
abstract class UpdateChecker {
  Future<UpdateCheckResult> check();
}

/// Checks GitHub Releases for newer Android APK builds without tokens.
class UpdateService implements UpdateChecker {
  UpdateService({
    GitHubFetcher? fetcher,
    String repository = gannetGitHubRepo,
    AppVersion currentVersion = currentAppVersion,
    Uri? releasesUri,
  })  : _fetcher = fetcher ?? HttpGitHubFetcher(),
        _currentVersion = currentVersion,
        _releasesUri = releasesUri ??
            Uri.parse(
              'https://api.github.com/repos/$repository/releases?per_page=30',
            );

  final GitHubFetcher _fetcher;
  final AppVersion _currentVersion;
  final Uri _releasesUri;

  @override
  Future<UpdateCheckResult> check() async {
    try {
      final response = await _fetcher.get(_releasesUri);
      if (response.statusCode == 404) {
        return const UpdateCheckResult.upToDate('No releases found.');
      }
      if (response.statusCode == 403) {
        return const UpdateCheckResult.failed(
          'GitHub is limiting update checks. Try again later.',
        );
      }
      if (response.statusCode != 200) {
        return UpdateCheckResult.failed(
          'GitHub returned HTTP ${response.statusCode}.',
        );
      }

      final decoded = jsonDecode(response.body);
      if (decoded is! List) {
        return const UpdateCheckResult.failed(
          'GitHub sent an unexpected response.',
        );
      }

      final candidates = <_ReleaseCandidate>[];
      for (final entry in decoded) {
        if (entry is! Map) {
          return const UpdateCheckResult.failed(
            'GitHub sent an unexpected response.',
          );
        }
        if (entry['draft'] == true || entry['prerelease'] == true) {
          continue;
        }
        final apkAssets = _extractApkAssets(entry['assets']);
        if (apkAssets.isEmpty) {
          continue;
        }
        candidates.add(_ReleaseCandidate(entry: entry, apkAssets: apkAssets));
      }

      if (candidates.isEmpty) {
        return const UpdateCheckResult.upToDate(
          'No Android release has been published yet.',
        );
      }

      for (final candidate in candidates) {
        final rawTag = candidate.entry['tag_name'];
        if (rawTag is! String) {
          continue;
        }
        // Skip prerelease/RC tags (for example v1.1.0-rc1); only stable tags are offered.
        final stableTag = rawTag.startsWith('android-') ? rawTag.substring('android-'.length) : rawTag;
        if (stableTag.contains('-')) {
          continue;
        }
        final version = AppVersion.tryParse(rawTag);
        if (version == null) {
          continue;
        }

        if (version.compareTo(_currentVersion) <= 0) {
          return const UpdateCheckResult.upToDate();
        }

        final chosenApk = _chooseApkAsset(candidate.apkAssets);
        final apkName = chosenApk['name'] as String;
        final apkUrl = _sanitizeGitHubUrl(chosenApk['browser_download_url']);
        final pageUrl =
            _sanitizeGitHubUrl(candidate.entry['html_url']) ??
            gannetGitHubReleasesPage;
        final rawTitle = candidate.entry['name'];
        final title =
            (rawTitle is String && rawTitle.trim().isNotEmpty)
                ? rawTitle
                : rawTag;
        final rawNotes = candidate.entry['body'];
        final notes = rawNotes is String ? rawNotes : '';

        return UpdateCheckResult.available(
          AppRelease(
            version: version,
            tagName: rawTag,
            title: title,
            notes: notes,
            pageUrl: pageUrl,
            apkUrl: apkUrl,
            apkName: apkName,
          ),
        );
      }

      return const UpdateCheckResult.failed("Couldn't read the latest version.");
    } on TimeoutException {
      return const UpdateCheckResult.failed('The update check timed out.');
    } on SocketException {
      return const UpdateCheckResult.failed("Couldn't reach GitHub.");
    } on FormatException {
      return const UpdateCheckResult.failed(
        'GitHub sent an unexpected response.',
      );
    } catch (_) {
      return const UpdateCheckResult.failed("Couldn't check for updates.");
    }
  }

  static List<Map<dynamic, dynamic>> _extractApkAssets(dynamic rawAssets) {
    if (rawAssets is! List) {
      return const <Map<dynamic, dynamic>>[];
    }
    final result = <Map<dynamic, dynamic>>[];
    for (final asset in rawAssets) {
      if (asset is! Map) {
        continue;
      }
      final name = asset['name'];
      if (name is String && name.toLowerCase().endsWith('.apk')) {
        result.add(asset);
      }
    }
    return result;
  }

  static Map<dynamic, dynamic> _chooseApkAsset(
    List<Map<dynamic, dynamic>> apkAssets,
  ) {
    for (final asset in apkAssets) {
      final name = (asset['name'] as String).toLowerCase();
      if (name.contains('gannet')) {
        return asset;
      }
    }
    return apkAssets.first;
  }

  static String? _sanitizeGitHubUrl(dynamic rawUrl) {
    if (rawUrl is! String || rawUrl.isEmpty) {
      return null;
    }
    final uri = Uri.tryParse(rawUrl);
    if (uri == null || uri.scheme.toLowerCase() != 'https') {
      return null;
    }
    final host = uri.host.toLowerCase();
    if (host == 'github.com' || host.endsWith('.githubusercontent.com')) {
      return rawUrl;
    }
    return null;
  }
}

class _ReleaseCandidate {
  const _ReleaseCandidate({
    required this.entry,
    required this.apkAssets,
  });

  final Map<dynamic, dynamic> entry;
  final List<Map<dynamic, dynamic>> apkAssets;
}
