import '../core/file_category.dart';
import '../data/download_manager.dart';
import 'theme/gannet_components.dart';

export '../core/file_category.dart' show gFileCategoryLabel;

/// Status filter tabs displayed on the Home screen.
enum HomeStatusFilter { all, downloading, finished, failed }

/// Aggregate download counts by status bucket for Home filters and status strip.
class DownloadCounts {
  const DownloadCounts({
    required this.total,
    required this.running,
    required this.finished,
    required this.failed,
  });

  final int total;
  final int running;
  final int finished;
  final int failed;
}

/// Counts [items] into [running] (queued + downloading + saving + paused),
/// [finished] (completed + cancelled), and [failed].
DownloadCounts countDownloads(List<DownloadItem> items) {
  var running = 0;
  var finished = 0;
  var failed = 0;
  for (final item in items) {
    switch (item.status) {
      case DownloadStatus.queued:
      case DownloadStatus.downloading:
      case DownloadStatus.saving:
      // Paused and queued downloads are still in progress and counted under running.
      case DownloadStatus.paused:
        running++;
      case DownloadStatus.completed:
      case DownloadStatus.cancelled:
        finished++;
      case DownloadStatus.failed:
        failed++;
    }
  }
  return DownloadCounts(
    total: items.length,
    running: running,
    finished: finished,
    failed: failed,
  );
}

/// Filters [items] by [status], optional [category], and substring [query].
List<DownloadItem> filterDownloads(
  List<DownloadItem> items, {
  required HomeStatusFilter status,
  required GFileCategory? category,
  required String query,
}) {
  final normalizedQuery = query.trim().toLowerCase();

  return items.where((DownloadItem item) {
    if (!_matchesStatus(item.status, status)) {
      return false;
    }
    if (category != null && classifyFileExtension(item.fileName) != category) {
      return false;
    }
    if (normalizedQuery.isNotEmpty) {
      final nameMatches =
          item.fileName.toLowerCase().contains(normalizedQuery);
      final urlMatches = item.url.toLowerCase().contains(normalizedQuery);
      if (!nameMatches && !urlMatches) {
        return false;
      }
    }
    return true;
  }).toList(growable: false);
}

bool _matchesStatus(DownloadStatus itemStatus, HomeStatusFilter filter) {
  switch (filter) {
    case HomeStatusFilter.all:
      return true;
    case HomeStatusFilter.downloading:
      // Paused and queued downloads remain under the Downloading filter until finished or cancelled.
      return itemStatus == DownloadStatus.queued ||
          itemStatus == DownloadStatus.downloading ||
          itemStatus == DownloadStatus.saving ||
          itemStatus == DownloadStatus.paused;
    case HomeStatusFilter.finished:
      return itemStatus == DownloadStatus.completed ||
          itemStatus == DownloadStatus.cancelled;
    case HomeStatusFilter.failed:
      return itemStatus == DownloadStatus.failed;
  }
}
