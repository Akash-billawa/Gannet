import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/download_error.dart';
import '../data/download_manager.dart';
import '../data/download_store.dart';
import 'download_row.dart';
import 'qr_tools_screen.dart';
import 'theme/gannet_components.dart';
import 'theme/gannet_tokens.dart';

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

/// Prompts the user to confirm removing a download entry from the list.
Future<bool> confirmRemoveDownload(BuildContext context) async {
  final result = await GDialog.show<bool>(
    context: context,
    builder: (BuildContext dialogContext) {
      return GDialogFrame(
        title: 'Remove download?',
        content: const Text(
          'Remove this download from the list? The file stays saved on your device.',
        ),
        actions: <Widget>[
          GGhostButton(
            key: const Key('remove-cancel'),
            label: 'Cancel',
            onPressed: () => Navigator.of(dialogContext).pop(false),
          ),
          GGhostButton(
            key: const Key('remove-confirm'),
            label: 'Remove',
            destructive: true,
            onPressed: () => Navigator.of(dialogContext).pop(true),
          ),
        ],
      );
    },
  );
  return result ?? false;
}

/// Opens the details bottom sheet for download [id].
Future<void> showDownloadDetails(
  BuildContext context,
  DownloadManager manager,
  String id,
) {
  return GBottomSheet.show<void>(
    context: context,
    builder: (_) => DownloadDetailsSheet(manager: manager, id: id),
  );
}

/// Bottom sheet showing full metadata, error details, and state-valid actions
/// for a single download.
class DownloadDetailsSheet extends StatefulWidget {
  const DownloadDetailsSheet({
    super.key,
    required this.manager,
    required this.id,
  });

  final DownloadManager manager;
  final String id;

  @override
  State<DownloadDetailsSheet> createState() => _DownloadDetailsSheetState();
}

class _DownloadDetailsSheetState extends State<DownloadDetailsSheet> {
  bool _expanded = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) {
        return;
      }
      final item = _findItem();
      if (item != null && item.status == DownloadStatus.completed) {
        unawaited(widget.manager.ensureSavedFileChecked(widget.id));
      }
    });
  }

  DownloadItem? _findItem() {
    for (final candidate in widget.manager.items) {
      if (candidate.id == widget.id) {
        return candidate;
      }
    }
    return null;
  }

  Future<void> _open(String id) async {
    try {
      await widget.manager.openSavedFile(id);
    } catch (error) {
      if (!mounted) {
        return;
      }
      final message = error is DownloadStorageException
          ? error.message
          : 'Could not open the file.';
      GSnackbar.show(context, message, isError: true);
    }
  }

  Future<void> _share(String id) async {
    try {
      await widget.manager.shareSavedFile(id);
    } catch (error) {
      if (!mounted) {
        return;
      }
      final message = error is DownloadStorageException
          ? error.message
          : 'Could not share the file.';
      GSnackbar.show(context, message, isError: true);
    }
  }

  Future<void> _copyLink(String url) async {
    await Clipboard.setData(ClipboardData(text: url));
    if (!mounted) {
      return;
    }
    GSnackbar.show(context, 'Link copied');
  }

  Future<void> _copySavedPath(String savedPath) async {
    await Clipboard.setData(ClipboardData(text: savedPath));
    if (!mounted) {
      return;
    }
    GSnackbar.show(context, 'Saved location copied');
  }

  void _showQr(String url) {
    final navigator = Navigator.of(context);
    navigator.pop();
    navigator.push<void>(
      MaterialPageRoute<void>(
        builder: (_) => QrToolsScreen(
          initialIndex: 1,
          initialUrl: url,
        ),
      ),
    );
  }

  Future<void> _remove(String id) async {
    final confirmed = await confirmRemoveDownload(context);
    if (!confirmed || !mounted) {
      return;
    }
    final messenger = ScaffoldMessenger.of(context);
    final navigator = Navigator.of(context);
    final record = widget.manager.remove(id);
    navigator.pop();
    if (record != null) {
      messenger
        ..hideCurrentSnackBar()
        ..showSnackBar(
          SnackBar(
            content: const Text('Download removed'),
            duration: const Duration(seconds: 5),
            action: SnackBarAction(
              label: 'Undo',
              onPressed: () => widget.manager.restoreEntries(
                <({int index, DownloadItem item})>[record],
              ),
            ),
          ),
        );
    }
  }

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return GBottomSheetFrame(
      child: ListenableBuilder(
        listenable: widget.manager,
        builder: (BuildContext context, _) {
          final item = _findItem();
          if (item == null) {
            return const SizedBox.shrink();
          }

          final isMissing = item.status == DownloadStatus.completed &&
              widget.manager.savedFileExists(item.id) == false;

          final errorInfo = (item.status == DownloadStatus.failed &&
                  item.error != null)
              ? describeDownloadError(item.error!, uri: Uri.tryParse(item.url))
              : null;

          final gridFields = _buildGridFields(item, colors, textTheme);
          final primaryAction = _buildPrimaryAction(item, isMissing: isMissing);
          final tiles = _buildActionTiles(item, isMissing: isMissing);

          return SingleChildScrollView(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: MainAxisSize.min,
              children: <Widget>[
                Row(
                  crossAxisAlignment: CrossAxisAlignment.center,
                  children: <Widget>[
                    Expanded(
                      child: Text(
                        middleEllipsis(item.fileName, maxLength: 40),
                        style: textTheme.titleMedium,
                      ),
                    ),
                    const SizedBox(width: GannetSpacing.sm),
                    _statusPillFor(item.status, isMissing: isMissing),
                  ],
                ),
                if (errorInfo != null) ...<Widget>[
                  const SizedBox(height: GannetSpacing.md),
                  Text(
                    errorInfo.summary,
                    style: textTheme.bodyMedium?.copyWith(color: colors.error),
                  ),
                  Align(
                    alignment: Alignment.centerLeft,
                    child: TextButton(
                      key: const Key('details-error-toggle'),
                      style: TextButton.styleFrom(
                        padding: EdgeInsets.zero,
                        minimumSize: const Size(
                          GannetSpacing.minTouchTarget,
                          GannetSpacing.minTouchTarget,
                        ),
                        tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                        alignment: Alignment.centerLeft,
                        foregroundColor: colors.textSecondary,
                        textStyle: textTheme.labelLarge,
                      ),
                      onPressed: () {
                        setState(() {
                          _expanded = !_expanded;
                        });
                      },
                      child: Text(_expanded ? 'Hide details' : 'Show details'),
                    ),
                  ),
                  if (_expanded)
                    SelectableText(
                      errorInfo.rawDetails ?? '',
                      key: const Key('details-error-raw'),
                      style: GannetTypography.mono(colors, tabular: false),
                    ),
                ],
                if (gridFields.isNotEmpty) ...<Widget>[
                  SizedBox(
                    height: errorInfo != null
                        ? GannetSpacing.sm
                        : GannetSpacing.md,
                  ),
                  ..._buildGridRows(gridFields),
                ],
                if (item.status == DownloadStatus.completed &&
                    item.savedPath != null &&
                    !isMissing) ...<Widget>[
                  const SizedBox(height: GannetSpacing.md),
                  _buildCopyableField(
                    containerKey: const Key('details-saved-to'),
                    colors: colors,
                    textTheme: textTheme,
                    label: 'Saved to',
                    value: middleEllipsis(item.savedPath!, maxLength: 40),
                    onTap: () => _copySavedPath(item.savedPath!),
                  ),
                ],
                const SizedBox(height: GannetSpacing.md),
                _buildCopyableField(
                  containerKey: const Key('details-link'),
                  colors: colors,
                  textTheme: textTheme,
                  label: 'Link',
                  value: middleEllipsis(item.url, maxLength: 40),
                  onTap: () => _copyLink(item.url),
                ),
                const SizedBox(height: GannetSpacing.lg),
                if (primaryAction != null) ...<Widget>[
                  primaryAction,
                  const SizedBox(height: GannetSpacing.sm),
                ],
                if (item.status == DownloadStatus.paused ||
                    item.status == DownloadStatus.queued) ...<Widget>[
                  GSecondaryButton(
                    key: const Key('details-cancel'),
                    expanded: true,
                    label: 'Cancel download',
                    icon: const Icon(Icons.close),
                    onPressed: () => widget.manager.cancel(item.id),
                  ),
                  const SizedBox(height: GannetSpacing.sm),
                ],
                Row(
                  children: _spaceTiles(tiles),
                ),
                const SizedBox(height: GannetSpacing.sm),
                GGhostButton(
                  key: const Key('details-remove'),
                  expanded: true,
                  label: 'Remove',
                  destructive: true,
                  onPressed: () => _remove(item.id),
                ),
                if (item.status == DownloadStatus.completed &&
                    !isMissing) ...<Widget>[
                  const SizedBox(height: 2),
                  Text(
                    'Keeps the file on your device.',
                    textAlign: TextAlign.center,
                    style: textTheme.bodySmall?.copyWith(
                      color: colors.textMuted,
                    ),
                  ),
                ],
              ],
            ),
          );
        },
      ),
    );
  }

  Widget _statusPillFor(DownloadStatus status, {required bool isMissing}) {
    switch (status) {
      case DownloadStatus.queued:
        return const GStatusPill(
          label: 'Queued',
          tone: GStatusTone.muted,
        );
      case DownloadStatus.downloading:
        return const GStatusPill(
          label: 'Downloading',
          tone: GStatusTone.running,
        );
      case DownloadStatus.saving:
        return const GStatusPill(
          label: 'Saving',
          tone: GStatusTone.warning,
        );
      case DownloadStatus.paused:
        return const GStatusPill(
          label: 'Paused',
          tone: GStatusTone.warning,
        );
      case DownloadStatus.completed:
        if (isMissing) {
          return const GStatusPill(
            label: 'File removed',
            tone: GStatusTone.muted,
          );
        }
        return const GStatusPill(
          label: 'Completed',
          tone: GStatusTone.complete,
        );
      case DownloadStatus.failed:
        return const GStatusPill(
          label: 'Failed',
          tone: GStatusTone.error,
        );
      case DownloadStatus.cancelled:
        return const GStatusPill(
          label: 'Cancelled',
          tone: GStatusTone.muted,
        );
    }
  }

  String _sizeLabel(DownloadItem item) {
    switch (item.status) {
      case DownloadStatus.downloading:
      case DownloadStatus.saving:
      case DownloadStatus.paused:
        final received = formatBytes(item.receivedBytes);
        final total = item.totalBytes;
        return total != null ? '$received / ${formatBytes(total)}' : received;
      case DownloadStatus.completed:
        return formatBytes(item.totalBytes ?? item.receivedBytes);
      case DownloadStatus.queued:
      case DownloadStatus.failed:
      case DownloadStatus.cancelled:
        return formatBytes(item.receivedBytes);
    }
  }

  String _formatTimestamp(DateTime dt) {
    final day = dt.day.toString().padLeft(2, '0');
    final month = _monthAbbreviations[dt.month - 1];
    final hour = dt.hour.toString().padLeft(2, '0');
    final minute = dt.minute.toString().padLeft(2, '0');
    return '$day $month ${dt.year} · $hour:$minute';
  }

  List<Widget> _buildGridFields(
    DownloadItem item,
    GannetColors colors,
    TextTheme textTheme,
  ) {
    final showSize = item.receivedBytes > 0 ||
        item.totalBytes != null ||
        item.status == DownloadStatus.completed;
    return <Widget>[
      if (showSize)
        _buildField(
          colors: colors,
          textTheme: textTheme,
          label: 'Size',
          value: _sizeLabel(item),
        ),
      if (item.status == DownloadStatus.downloading)
        _buildField(
          colors: colors,
          textTheme: textTheme,
          label: 'Speed',
          value: formatSpeed(item.bytesPerSecond),
        ),
      if (item.startedAt != null)
        _buildField(
          colors: colors,
          textTheme: textTheme,
          label: 'Started',
          value: _formatTimestamp(item.startedAt!),
        ),
    ];
  }

  List<Widget> _buildGridRows(List<Widget> fields) {
    final rows = <Widget>[];
    for (var i = 0; i < fields.length; i += 2) {
      if (rows.isNotEmpty) {
        rows.add(const SizedBox(height: GannetSpacing.md));
      }
      final left = fields[i];
      final right = i + 1 < fields.length ? fields[i + 1] : null;
      rows.add(
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: <Widget>[
            Expanded(child: left),
            const SizedBox(width: GannetSpacing.lg),
            Expanded(child: right ?? const SizedBox.shrink()),
          ],
        ),
      );
    }
    return rows;
  }

  Widget _buildField({
    required GannetColors colors,
    required TextTheme textTheme,
    required String label,
    required String value,
    bool tabular = true,
  }) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: <Widget>[
        Text(
          label,
          style: textTheme.bodySmall?.copyWith(color: colors.textSecondary),
        ),
        const SizedBox(height: 2),
        Text(
          value,
          style: GannetTypography.mono(
            colors,
            color: colors.textPrimary,
            tabular: tabular,
          ),
        ),
      ],
    );
  }

  Widget _buildCopyableField({
    required Key containerKey,
    required GannetColors colors,
    required TextTheme textTheme,
    required String label,
    required String value,
    required VoidCallback onTap,
  }) {
    final borderRadius = BorderRadius.circular(GannetSpacing.sm);
    return Container(
      key: containerKey,
      child: Material(
        color: Colors.transparent,
        borderRadius: borderRadius,
        child: InkWell(
          borderRadius: borderRadius,
          onTap: onTap,
          child: _buildField(
            colors: colors,
            textTheme: textTheme,
            label: label,
            value: value,
            tabular: false,
          ),
        ),
      ),
    );
  }

  Widget? _buildPrimaryAction(DownloadItem item, {required bool isMissing}) {
    switch (item.status) {
      case DownloadStatus.completed:
        if (isMissing) {
          return GPrimaryButton(
            key: const Key('details-retry'),
            expanded: true,
            label: 'Retry',
            icon: const Icon(Icons.refresh),
            onPressed: () => widget.manager.retry(item.id),
          );
        }
        return GPrimaryButton(
          key: const Key('details-open'),
          expanded: true,
          label: 'Open',
          icon: const Icon(Icons.open_in_new),
          onPressed: () => _open(item.id),
        );
      case DownloadStatus.failed:
      case DownloadStatus.cancelled:
        return GPrimaryButton(
          key: const Key('details-retry'),
          expanded: true,
          label: 'Retry',
          icon: const Icon(Icons.refresh),
          onPressed: () => widget.manager.retry(item.id),
        );
      case DownloadStatus.downloading:
        return GPrimaryButton(
          key: const Key('details-pause'),
          expanded: true,
          label: 'Pause',
          icon: const Icon(Icons.pause),
          onPressed: () => widget.manager.pause(item.id),
        );
      case DownloadStatus.paused:
        return GPrimaryButton(
          key: const Key('details-resume'),
          expanded: true,
          label: 'Resume',
          icon: const Icon(Icons.play_arrow),
          onPressed: () => widget.manager.resume(item.id),
        );
      case DownloadStatus.queued:
      case DownloadStatus.saving:
        return null;
    }
  }

  List<Widget> _buildActionTiles(
    DownloadItem item, {
    required bool isMissing,
  }) {
    return <Widget>[
      if (item.status == DownloadStatus.completed &&
          item.savedUri != null &&
          !isMissing)
        _DetailsActionTile(
          tileKey: const Key('details-share'),
          icon: Icons.share,
          label: 'Share',
          onTap: () => _share(item.id),
        ),
      _DetailsActionTile(
        tileKey: const Key('details-copy-link'),
        icon: Icons.copy,
        label: 'Copy link',
        onTap: () => _copyLink(item.url),
      ),
      _DetailsActionTile(
        tileKey: const Key('details-show-qr'),
        icon: Icons.qr_code_2,
        label: 'Show QR',
        onTap: () => _showQr(item.url),
      ),
    ];
  }

  List<Widget> _spaceTiles(List<Widget> tiles) {
    final spaced = <Widget>[];
    for (var i = 0; i < tiles.length; i++) {
      if (i > 0) {
        spaced.add(const SizedBox(width: GannetSpacing.sm));
      }
      spaced.add(Expanded(child: tiles[i]));
    }
    return spaced;
  }
}

class _DetailsActionTile extends StatelessWidget {
  const _DetailsActionTile({
    required this.tileKey,
    required this.icon,
    required this.label,
    required this.onTap,
  });

  final Key tileKey;
  final IconData icon;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return Semantics(
      button: true,
      label: label,
      child: DecoratedBox(
        decoration: BoxDecoration(
          color: colors.panel,
          borderRadius: GannetRadii.buttonBorder,
          border: Border.all(
            color: colors.hairline,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
        child: Material(
          color: Colors.transparent,
          borderRadius: GannetRadii.buttonBorder,
          child: InkWell(
            key: tileKey,
            onTap: onTap,
            borderRadius: GannetRadii.buttonBorder,
            child: SizedBox(
              height: 60,
              child: Column(
                mainAxisAlignment: MainAxisAlignment.center,
                children: <Widget>[
                  Icon(icon, size: 20, color: colors.textPrimary),
                  const SizedBox(height: GannetSpacing.xs),
                  Text(
                    label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: textTheme.bodySmall?.copyWith(
                      color: colors.textSecondary,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
