import 'package:flutter/material.dart';

import '../core/download_error.dart';
import '../data/download_manager.dart';
import 'download_list_filter.dart';
import 'theme/gannet_components.dart';
import 'theme/gannet_tokens.dart';

/// Truncates [name] in the middle with `…` (U+2026) while keeping short
/// file extensions intact when space permits.
String middleEllipsis(String name, {int maxLength = 30}) {
  if (name.length <= maxLength) {
    return name;
  }
  if (maxLength <= 0) {
    return '';
  }
  if (maxLength == 1) {
    return '…';
  }

  final lastDot = name.lastIndexOf('.');
  if (lastDot > 0 && lastDot < name.length - 1) {
    final ext = name.substring(lastDot);
    if (ext.length <= 7 && maxLength >= ext.length + 2) {
      final stem = name.substring(0, lastDot);
      final availableForStem = maxLength - ext.length - 1;
      final headLen = (availableForStem * 2 + 2) ~/ 3;
      final tailStemLen = availableForStem - headLen;
      final head = stem.substring(0, headLen);
      final tailStem = tailStemLen > 0
          ? stem.substring(stem.length - tailStemLen)
          : '';
      return '$head…$tailStem$ext';
    }
  }

  final available = maxLength - 1;
  final headLen = (available + 1) ~/ 2;
  final tailLen = available - headLen;
  final head = name.substring(0, headLen);
  final tail = tailLen > 0 ? name.substring(name.length - tailLen) : '';
  return '$head…$tail';
}

/// Formats estimated remaining transfer time from byte counts and transfer rate.
String? formatTimeRemaining({
  required int receivedBytes,
  required int? totalBytes,
  required double bytesPerSecond,
}) {
  if (totalBytes == null ||
      totalBytes <= receivedBytes ||
      !bytesPerSecond.isFinite ||
      bytesPerSecond <= 0) {
    return null;
  }

  final remainingBytes = totalBytes - receivedBytes;
  final seconds = (remainingBytes / bytesPerSecond).ceil();
  if (seconds < 60) {
    return '$seconds s left';
  }

  final totalMinutes = (seconds / 60).ceil();
  if (totalMinutes < 60) {
    return '$totalMinutes m left';
  }

  final hours = totalMinutes ~/ 60;
  final minutes = totalMinutes % 60;
  return '$hours h $minutes m left';
}

const List<String> _monthAbbreviations = <String>[
  'Jan',
  'Feb',
  'Mar',
  'Apr',
  'May',
  'Jun',
  'Jul',
  'Aug',
  'Sep',
  'Oct',
  'Nov',
  'Dec',
];

/// Formats a finished timestamp relative to [now] (`Today HH:mm`,
/// `Yesterday HH:mm`, or `d MMM HH:mm`).
String formatFinishedTime(DateTime finished, DateTime now) {
  final hh = finished.hour.toString().padLeft(2, '0');
  final mm = finished.minute.toString().padLeft(2, '0');
  final finishedDay = DateTime(finished.year, finished.month, finished.day);
  final today = DateTime(now.year, now.month, now.day);
  if (finishedDay == today) {
    return 'Today $hh:$mm';
  }
  final yesterday = DateTime(now.year, now.month, now.day - 1);
  if (finishedDay == yesterday) {
    return 'Yesterday $hh:$mm';
  }
  final month = _monthAbbreviations[finished.month - 1];
  return '${finished.day} $month $hh:$mm';
}

/// Formats a byte count using 1024-based units.
String formatBytes(num bytes) {
  if (bytes <= 0) {
    return '0 B';
  }
  const int kb = 1024;
  const int mb = 1024 * 1024;
  const int gb = 1024 * 1024 * 1024;

  if (bytes < kb) {
    return '${bytes.round()} B';
  }
  if (bytes < mb) {
    return '${(bytes / kb).toStringAsFixed(1)} KB';
  }
  if (bytes < gb) {
    return '${(bytes / mb).toStringAsFixed(1)} MB';
  }
  return '${(bytes / gb).toStringAsFixed(1)} GB';
}

/// Formats transfer speed using 1024-based units per second.
String formatSpeed(double bytesPerSecond) => '${formatBytes(bytesPerSecond)}/s';

/// Compact card row displaying a download item's file metadata, status, and actions.
class DownloadRow extends StatelessWidget {
  const DownloadRow({
    super.key,
    required this.item,
    this.savedFileExists,
    required this.onTap,
    this.onPause,
    this.onResume,
    required this.onCancel,
    required this.onRetry,
    required this.onOpen,
    required this.onShare,
    required this.onCopyLink,
    required this.onShowQr,
    required this.onRemove,
  });

  final DownloadItem item;
  final bool? savedFileExists;
  final VoidCallback onTap;
  final VoidCallback? onPause;
  final VoidCallback? onResume;
  final VoidCallback onCancel;
  final VoidCallback onRetry;
  final VoidCallback onOpen;
  final VoidCallback onShare;
  final VoidCallback onCopyLink;
  final VoidCallback onShowQr;
  final VoidCallback onRemove;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final parsedUrl = Uri.tryParse(item.url);
    final host = parsedUrl?.host ?? '';
    final categoryLabel =
        gFileCategoryLabel(classifyFileExtension(item.fileName));
    final meta = host.isEmpty ? categoryLabel : '$host · $categoryLabel';

    return Container(
      key: Key('download-item-${item.id}'),
      decoration: BoxDecoration(
        color: colors.panel,
        borderRadius: GannetRadii.cardBorder,
        border: Border.all(
          color: colors.hairline,
          width: GannetSpacing.hairlineWidth,
        ),
      ),
      child: Material(
        color: Colors.transparent,
        borderRadius: GannetRadii.cardBorder,
        child: InkWell(
          borderRadius: GannetRadii.cardBorder,
          onTap: onTap,
          child: Semantics(
            button: true,
            label: item.fileName,
            child: Padding(
              padding: const EdgeInsets.all(GannetSpacing.md),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                children: <Widget>[
                  GFileTypeTile(fileName: item.fileName, size: 40),
                  const SizedBox(width: GannetSpacing.md),
                  Expanded(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        Text(
                          middleEllipsis(item.fileName),
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: textTheme.titleSmall,
                        ),
                        const SizedBox(height: 2),
                        Text(
                          meta,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: textTheme.bodySmall?.copyWith(
                            color: colors.textSecondary,
                          ),
                        ),
                        const SizedBox(height: 6),
                        ConstrainedBox(
                          constraints: const BoxConstraints(minHeight: 68),
                          child: _buildStatusBody(
                            context,
                            colors,
                            textTheme,
                            parsedUrl,
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: GannetSpacing.sm),
                  _buildTrailingActions(context),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildStatusBody(
    BuildContext context,
    GannetColors colors,
    TextTheme textTheme,
    Uri? parsedUrl,
  ) {
    switch (item.status) {
      case DownloadStatus.queued:
        return Column(
          mainAxisAlignment: MainAxisAlignment.center,
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            _buildStatusPill('Queued', GStatusTone.muted),
          ],
        );

      case DownloadStatus.downloading:
        final fraction = item.fraction;
        final totalBytes = item.totalBytes;
        final line1 = fraction != null && totalBytes != null
            ? '${(fraction * 100).round()}% · ${formatBytes(item.receivedBytes)} of ${formatBytes(totalBytes)}'
            : formatBytes(item.receivedBytes);
        final speedText = formatSpeed(item.bytesPerSecond);
        final eta = formatTimeRemaining(
          receivedBytes: item.receivedBytes,
          totalBytes: totalBytes,
          bytesPerSecond: item.bytesPerSecond,
        );
        final line2 = eta != null ? '$speedText · $eta' : speedText;

        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            _buildStatusPill('Downloading', GStatusTone.running),
            const SizedBox(height: GannetSpacing.xs),
            GProgressLine(value: fraction),
            const SizedBox(height: GannetSpacing.xs),
            Text(
              line1,
              style: GannetTypography.mono(colors),
            ),
            Text(
              line2,
              style: GannetTypography.mono(colors),
            ),
          ],
        );

      case DownloadStatus.saving:
        return Column(
          mainAxisAlignment: MainAxisAlignment.center,
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            _buildStatusPill('Saving', GStatusTone.warning),
            const SizedBox(height: GannetSpacing.xs),
            const GProgressLine(),
          ],
        );

      case DownloadStatus.paused:
        final fraction = item.fraction;
        final totalBytes = item.totalBytes;
        final line1 = fraction != null && totalBytes != null
            ? '${(fraction * 100).round()}% · ${formatBytes(item.receivedBytes)} of ${formatBytes(totalBytes)}'
            : formatBytes(item.receivedBytes);

        return Column(
          mainAxisAlignment: MainAxisAlignment.center,
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            _buildStatusPill('Paused', GStatusTone.warning),
            const SizedBox(height: GannetSpacing.xs),
            if (fraction != null) ...<Widget>[
              GProgressLine(value: fraction, color: colors.textMuted),
              const SizedBox(height: GannetSpacing.xs),
            ],
            Text(
              line1,
              style: GannetTypography.mono(colors),
            ),
          ],
        );

      case DownloadStatus.completed:
        if (savedFileExists == false) {
          return Column(
            mainAxisAlignment: MainAxisAlignment.center,
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: <Widget>[
              _buildStatusPill('File removed', GStatusTone.muted),
              const SizedBox(height: GannetSpacing.xs),
              Text(
                'The saved file is missing.',
                softWrap: true,
                overflow: TextOverflow.clip,
                style: textTheme.bodySmall?.copyWith(color: colors.textMuted),
              ),
            ],
          );
        }
        final sizeText = formatBytes(item.totalBytes ?? item.receivedBytes);
        final finishedAt = item.finishedAt;
        final finishedText = finishedAt == null
            ? ''
            : ' · ${formatFinishedTime(finishedAt, DateTime.now())}';
        return Column(
          mainAxisAlignment: MainAxisAlignment.center,
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            _buildStatusPill('Completed', GStatusTone.complete),
            const SizedBox(height: GannetSpacing.xs),
            Text(
              '$sizeText$finishedText',
              softWrap: true,
              overflow: TextOverflow.clip,
              style: GannetTypography.mono(colors),
            ),
          ],
        );

      case DownloadStatus.failed:
        final summary =
            describeDownloadError(item.error ?? '', uri: parsedUrl).summary;
        return Column(
          mainAxisAlignment: MainAxisAlignment.center,
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            _buildStatusPill('Failed', GStatusTone.error),
            const SizedBox(height: GannetSpacing.xs),
            Text(
              summary,
              softWrap: true,
              overflow: TextOverflow.clip,
              style: textTheme.bodySmall?.copyWith(color: colors.error),
            ),
          ],
        );

      case DownloadStatus.cancelled:
        return Column(
          mainAxisAlignment: MainAxisAlignment.center,
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            _buildStatusPill('Cancelled', GStatusTone.muted),
          ],
        );
    }
  }

  Widget _buildStatusPill(String label, GStatusTone tone) {
    return FittedBox(
      fit: BoxFit.scaleDown,
      alignment: Alignment.centerLeft,
      child: GStatusPill(label: label, tone: tone),
    );
  }

  Widget _buildTrailingActions(BuildContext context) {
    final Widget? contextualButton;
    switch (item.status) {
      case DownloadStatus.queued:
        contextualButton = SizedBox(
          width: GannetSpacing.minTouchTarget,
          height: GannetSpacing.minTouchTarget,
          child: IconButton(
            key: Key('cancel-${item.id}'),
            tooltip: 'Cancel',
            icon: const Icon(Icons.close),
            onPressed: onCancel,
          ),
        );
      case DownloadStatus.downloading:
        contextualButton = SizedBox(
          width: GannetSpacing.minTouchTarget,
          height: GannetSpacing.minTouchTarget,
          child: IconButton(
            key: Key('pause-${item.id}'),
            tooltip: 'Pause',
            icon: const Icon(Icons.pause),
            onPressed: onPause,
          ),
        );
      case DownloadStatus.paused:
        contextualButton = SizedBox(
          width: GannetSpacing.minTouchTarget,
          height: GannetSpacing.minTouchTarget,
          child: IconButton(
            key: Key('resume-${item.id}'),
            tooltip: 'Resume',
            icon: const Icon(Icons.play_arrow),
            onPressed: onResume,
          ),
        );
      case DownloadStatus.completed:
        contextualButton = SizedBox(
          width: GannetSpacing.minTouchTarget,
          height: GannetSpacing.minTouchTarget,
          child: savedFileExists == false
              ? IconButton(
                  key: Key('retry-${item.id}'),
                  tooltip: 'Retry download',
                  icon: const Icon(Icons.refresh),
                  onPressed: onRetry,
                )
              : IconButton(
                  key: Key('open-${item.id}'),
                  tooltip: 'Open',
                  icon: const Icon(Icons.open_in_new),
                  onPressed: onOpen,
                ),
        );
      case DownloadStatus.failed:
      case DownloadStatus.cancelled:
        contextualButton = SizedBox(
          width: GannetSpacing.minTouchTarget,
          height: GannetSpacing.minTouchTarget,
          child: IconButton(
            key: Key('retry-${item.id}'),
            tooltip: 'Retry',
            icon: const Icon(Icons.refresh),
            onPressed: onRetry,
          ),
        );
      case DownloadStatus.saving:
        contextualButton = null;
    }

    return SizedBox(
      height: GannetSpacing.minTouchTarget * 2,
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          ?contextualButton,
          SizedBox(
            width: GannetSpacing.minTouchTarget,
            height: GannetSpacing.minTouchTarget,
            child: PopupMenuButton<String>(
              key: Key('row-menu-${item.id}'),
              tooltip: 'More options',
              icon: const Icon(Icons.more_vert),
              onSelected: _handleMenuAction,
              itemBuilder: (BuildContext context) => <PopupMenuEntry<String>>[
                PopupMenuItem<String>(
                  key: Key('row-details-${item.id}'),
                  value: 'details',
                  child: const Text('Details'),
                ),
                if (item.status == DownloadStatus.completed) ...<PopupMenuEntry<String>>[
                  if (savedFileExists == false)
                    PopupMenuItem<String>(
                      key: Key('row-retry-${item.id}'),
                      value: 'retry',
                      child: const Text('Retry'),
                    )
                  else ...<PopupMenuEntry<String>>[
                    PopupMenuItem<String>(
                      key: Key('row-open-${item.id}'),
                      value: 'open',
                      child: const Text('Open'),
                    ),
                    PopupMenuItem<String>(
                      key: Key('row-share-${item.id}'),
                      value: 'share',
                      child: const Text('Share'),
                    ),
                  ],
                ],
                PopupMenuItem<String>(
                  key: Key('row-copy-link-${item.id}'),
                  value: 'copyLink',
                  child: const Text('Copy link'),
                ),
                PopupMenuItem<String>(
                  key: Key('row-show-qr-${item.id}'),
                  value: 'showQr',
                  child: const Text('Show QR'),
                ),
                if (item.status == DownloadStatus.failed ||
                    item.status == DownloadStatus.cancelled)
                  PopupMenuItem<String>(
                    key: Key('row-retry-${item.id}'),
                    value: 'retry',
                    child: const Text('Retry'),
                  ),
                if (item.status == DownloadStatus.downloading ||
                    item.status == DownloadStatus.paused)
                  PopupMenuItem<String>(
                    key: Key('row-cancel-${item.id}'),
                    value: 'cancel',
                    child: const Text('Cancel download'),
                  ),
                PopupMenuItem<String>(
                  key: Key('row-remove-${item.id}'),
                  value: 'remove',
                  child: const Text('Remove'),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  void _handleMenuAction(String value) {
    switch (value) {
      case 'details':
        onTap();
      case 'open':
        onOpen();
      case 'share':
        onShare();
      case 'copyLink':
        onCopyLink();
      case 'showQr':
        onShowQr();
      case 'retry':
        onRetry();
      case 'cancel':
        onCancel();
      case 'remove':
        onRemove();
    }
  }
}
