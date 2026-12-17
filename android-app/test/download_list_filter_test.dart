import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/ui/download_list_filter.dart';
import 'package:readm/src/ui/theme/gannet_components.dart';

DownloadItem _item({
  required String id,
  required String fileName,
  required String url,
  required DownloadStatus status,
}) {
  return DownloadItem(
    id: id,
    url: url,
    fileName: fileName,
    status: status,
  );
}

void main() {
  final items = <DownloadItem>[
    _item(
      id: '1',
      fileName: 'report.pdf',
      url: 'https://docs.example.org/files/report.pdf',
      status: DownloadStatus.downloading,
    ),
    _item(
      id: '2',
      fileName: 'track.flac',
      url: 'https://audio.example.org/track.flac',
      status: DownloadStatus.saving,
    ),
    _item(
      id: '3',
      fileName: 'movie.mkv',
      url: 'https://media.example.org/movie.mkv',
      status: DownloadStatus.completed,
    ),
    _item(
      id: '4',
      fileName: 'installer.zip',
      url: 'https://dl.example.org/installer.zip',
      status: DownloadStatus.cancelled,
    ),
    _item(
      id: '5',
      fileName: 'ubuntu.iso',
      url: 'https://mirror.example.org/ubuntu.iso',
      status: DownloadStatus.failed,
    ),
    _item(
      id: '6',
      fileName: 'payload.bin',
      url: 'https://cdn.example.org/Alpha/payload.bin',
      status: DownloadStatus.completed,
    ),
    _item(
      id: '7',
      fileName: 'paused.iso',
      url: 'https://dl.example.org/paused.iso',
      status: DownloadStatus.paused,
    ),
  ];

  group('gFileCategoryLabel', () {
    test('returns expected labels for every category', () {
      expect(gFileCategoryLabel(GFileCategory.general), 'General');
      expect(gFileCategoryLabel(GFileCategory.documents), 'Documents');
      expect(gFileCategoryLabel(GFileCategory.music), 'Music');
      expect(gFileCategoryLabel(GFileCategory.video), 'Video');
      expect(gFileCategoryLabel(GFileCategory.programs), 'Programs');
      expect(gFileCategoryLabel(GFileCategory.compressed), 'Compressed');
    });
  });

  group('filterDownloads', () {
    test('status groups map downloading, finished, failed, and all accurately', () {
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: null,
          query: '',
        ).map((e) => e.id),
        <String>['1', '2', '3', '4', '5', '6', '7'],
      );

      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.downloading,
          category: null,
          query: '',
        ).map((e) => e.id),
        <String>['1', '2', '7'],
      );

      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.finished,
          category: null,
          query: '',
        ).map((e) => e.id),
        <String>['3', '4', '6'],
      );

      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.failed,
          category: null,
          query: '',
        ).map((e) => e.id),
        <String>['5'],
      );
    });

    test('category mapping filters by extension taxonomy', () {
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: GFileCategory.documents,
          query: '',
        ).map((e) => e.id),
        <String>['1'],
      );
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: GFileCategory.music,
          query: '',
        ).map((e) => e.id),
        <String>['2'],
      );
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: GFileCategory.video,
          query: '',
        ).map((e) => e.id),
        <String>['3'],
      );
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: GFileCategory.programs,
          query: '',
        ).map((e) => e.id),
        <String>['4'],
      );
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: GFileCategory.compressed,
          query: '',
        ).map((e) => e.id),
        <String>['5', '7'],
      );
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: GFileCategory.general,
          query: '',
        ).map((e) => e.id),
        <String>['6'],
      );
    });

    test('query matches fileName or url case-insensitively and whitespace matches all', () {
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: null,
          query: '   \t\n ',
        ).length,
        items.length,
      );

      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: null,
          query: 'FLAC',
        ).map((e) => e.id),
        <String>['2'],
      );

      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.all,
          category: null,
          query: '  alpha  ',
        ).map((e) => e.id),
        <String>['6'],
      );
    });

    test('combines status, category, and query filters', () {
      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.finished,
          category: GFileCategory.general,
          query: 'cdn.example',
        ).map((e) => e.id),
        <String>['6'],
      );

      expect(
        filterDownloads(
          items,
          status: HomeStatusFilter.failed,
          category: GFileCategory.general,
          query: 'cdn.example',
        ),
        isEmpty,
      );
    });
  });

  group('countDownloads', () {
    test('counts empty list as all zeroes', () {
      final counts = countDownloads(const <DownloadItem>[]);
      expect(counts.total, 0);
      expect(counts.running, 0);
      expect(counts.finished, 0);
      expect(counts.failed, 0);
    });

    test('counts saving and paused in running, cancelled in finished, and failed separately', () {
      final counts = countDownloads(items);
      expect(counts.total, 7);
      expect(counts.running, 3);
      expect(counts.finished, 3);
      expect(counts.failed, 1);
    });

    test('counts queued under running and includes queued in downloading filter', () {
      final withQueued = <DownloadItem>[
        ...items,
        _item(
          id: '8',
          fileName: 'queued.zip',
          url: 'https://dl.example.org/queued.zip',
          status: DownloadStatus.queued,
        ),
      ];
      final counts = countDownloads(withQueued);
      expect(counts.total, 8);
      expect(counts.running, 4);
      expect(counts.finished, 3);
      expect(counts.failed, 1);

      expect(
        filterDownloads(
          withQueued,
          status: HomeStatusFilter.downloading,
          category: null,
          query: '',
        ).map((e) => e.id),
        <String>['1', '2', '7', '8'],
      );
    });
  });
}
