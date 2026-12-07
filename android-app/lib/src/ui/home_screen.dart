import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/url_utils.dart';
import '../data/download_manager.dart';
import 'qr_tools_screen.dart';
import 'support_card.dart';

/// Main screen for entering download URLs, launching QR tools, and viewing downloads.
class HomeScreen extends StatefulWidget {
  const HomeScreen({
    super.key,
    required this.manager,
    this.scannerBuilder,
  });

  final DownloadManager manager;
  final ScannerBuilder? scannerBuilder;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  final TextEditingController _urlController = TextEditingController();
  final UrlLauncher _urlLauncher = UrlLauncherImpl();
  String? _urlError;

  @override
  void dispose() {
    _urlController.dispose();
    super.dispose();
  }

  void _showSnackBar(String message) {
    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(content: Text(message)));
  }

  Future<void> _pasteFromClipboard() async {
    final data = await Clipboard.getData(Clipboard.kTextPlain);
    if (!mounted) {
      return;
    }
    final text = data?.text;
    if (text != null) {
      setState(() {
        _urlController.text = text;
        _urlError = null;
      });
    }
  }

  void _startFromInput() {
    final uri = parseDownloadUri(_urlController.text);
    if (uri == null) {
      setState(() {
        _urlError = 'Enter a valid http(s) link';
      });
      return;
    }

    widget.manager.start(uri);
    _urlController.clear();
    setState(() {
      _urlError = null;
    });
    _showSnackBar('Download started');
  }

  Future<void> _openQrTools() async {
    final result = await Navigator.of(context).push<QrScanResult>(
      MaterialPageRoute<QrScanResult>(
        builder: (_) => QrToolsScreen(
          initialIndex: 0,
          initialUrl: _urlController.text,
          scannerBuilder: widget.scannerBuilder,
        ),
      ),
    );

    if (!mounted || result == null || result.items.isEmpty) {
      return;
    }

    setState(() {
      _urlController.text = result.items.first.url.toString();
      _urlError = null;
    });

    for (final item in result.items) {
      widget.manager.start(item.url, preferredFileName: item.fileName);
    }

    final String message;
    if (!result.fromGannet) {
      message = 'QR link added';
    } else {
      final count = result.items.length;
      final noun = count == 1 ? 'download' : 'downloads';
      final base = 'Gannet QR: $count $noun added';
      message = result.skipped > 0 ? '$base, ${result.skipped} skipped' : base;
    }
    _showSnackBar(message);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Gannet'),
        actions: <Widget>[
          IconButton(
            key: const Key('qr-tools-button'),
            tooltip: 'QR code tools',
            icon: const Icon(Icons.qr_code_2),
            onPressed: _openQrTools,
          ),
        ],
      ),
      body: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            _buildUrlCard(),
            const SizedBox(height: 16),
            Expanded(
              child: ListenableBuilder(
                listenable: widget.manager,
                builder: (context, _) {
                  final items = widget.manager.items;
                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: <Widget>[
                      Row(
                        mainAxisAlignment: MainAxisAlignment.spaceBetween,
                        children: <Widget>[
                          Text(
                            'Downloads',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          if (widget.manager.hasFinished)
                            TextButton(
                              onPressed: widget.manager.clearFinished,
                              child: const Text('Clear finished'),
                            ),
                        ],
                      ),
                      const SizedBox(height: 8),
                      Expanded(
                        child: items.isEmpty
                            ? ListView(
                                children: <Widget>[
                                  Padding(
                                    padding: const EdgeInsets.symmetric(
                                      vertical: 24,
                                    ),
                                    child: _buildEmptyState(context),
                                  ),
                                  SupportAboutSection(launcher: _urlLauncher),
                                ],
                              )
                            : ListView.builder(
                                itemCount: items.length + 1,
                                itemBuilder: (context, index) {
                                  if (index == items.length) {
                                    return SupportAboutSection(
                                      launcher: _urlLauncher,
                                    );
                                  }
                                  return _buildDownloadCard(
                                    context,
                                    items[index],
                                  );
                                },
                              ),
                      ),
                    ],
                  );
                },
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildUrlCard() {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            TextField(
              key: const Key('url-field'),
              controller: _urlController,
              keyboardType: TextInputType.url,
              autocorrect: false,
              textInputAction: TextInputAction.go,
              onSubmitted: (_) => _startFromInput(),
              onChanged: (_) {
                if (_urlError != null) {
                  setState(() {
                    _urlError = null;
                  });
                }
              },
              decoration: InputDecoration(
                labelText: 'Download link',
                hintText: 'https://example.com/file.zip',
                border: const OutlineInputBorder(),
                errorText: _urlError,
                suffixIcon: IconButton(
                  tooltip: 'Paste',
                  icon: const Icon(Icons.content_paste),
                  onPressed: _pasteFromClipboard,
                ),
              ),
            ),
            const SizedBox(height: 12),
            Row(
              children: <Widget>[
                Expanded(
                  child: FilledButton.icon(
                    key: const Key('download-button'),
                    onPressed: _startFromInput,
                    icon: const Icon(Icons.download),
                    label: const Text('Download'),
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: OutlinedButton.icon(
                    key: const Key('scan-button'),
                    onPressed: _openQrTools,
                    icon: const Icon(Icons.qr_code_scanner),
                    label: const Text('Scan QR'),
                  ),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildEmptyState(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    return Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: <Widget>[
          Icon(
            Icons.folder_open,
            size: 48,
            color: colorScheme.outline,
          ),
          const SizedBox(height: 12),
          Text(
            'No downloads yet',
            style: Theme.of(context).textTheme.titleMedium,
          ),
          const SizedBox(height: 4),
          const Text(
            'Paste a link or scan a QR code to begin.',
            textAlign: TextAlign.center,
          ),
        ],
      ),
    );
  }

  Widget _buildDownloadCard(BuildContext context, DownloadItem item) {
    return Card(
      key: Key('download-item-${item.id}'),
      margin: const EdgeInsets.only(bottom: 8),
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            Row(
              children: <Widget>[
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: <Widget>[
                      Text(
                        item.fileName,
                        style: Theme.of(context).textTheme.titleSmall,
                      ),
                      const SizedBox(height: 2),
                      Text(
                        item.url,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                    ],
                  ),
                ),
                if (item.status == DownloadStatus.downloading)
                  IconButton(
                    key: Key('cancel-${item.id}'),
                    tooltip: 'Cancel',
                    icon: const Icon(Icons.close),
                    onPressed: () => widget.manager.cancel(item.id),
                  ),
              ],
            ),
            const SizedBox(height: 8),
            _buildStatusBody(context, item),
          ],
        ),
      ),
    );
  }

  Widget _buildStatusBody(BuildContext context, DownloadItem item) {
    final colorScheme = Theme.of(context).colorScheme;
    switch (item.status) {
      case DownloadStatus.downloading:
        final fraction = item.fraction;
        final totalBytes = item.totalBytes;
        final sizeText = totalBytes != null
            ? '${_formatBytes(item.receivedBytes)} / ${_formatBytes(totalBytes)}'
            : _formatBytes(item.receivedBytes);
        final speedText = _formatSpeed(item.bytesPerSecond);
        final percentText =
            fraction != null ? '${(fraction * 100).round()}%' : null;

        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            LinearProgressIndicator(value: fraction),
            const SizedBox(height: 6),
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: <Widget>[
                Flexible(
                  child: Text(
                    percentText != null
                        ? '$percentText  •  $sizeText'
                        : sizeText,
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                ),
                const SizedBox(width: 8),
                Text(
                  speedText,
                  style: Theme.of(context).textTheme.bodySmall,
                ),
              ],
            ),
          ],
        );

      case DownloadStatus.saving:
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: <Widget>[
            const LinearProgressIndicator(),
            const SizedBox(height: 6),
            Text(
              'Saving to Downloads...',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
        );

      case DownloadStatus.completed:
        return Row(
          children: <Widget>[
            const Icon(Icons.check_circle, color: Colors.green, size: 18),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                'Saved to ${item.savedPath ?? ''}',
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ),
          ],
        );

      case DownloadStatus.failed:
        return Row(
          children: <Widget>[
            Icon(Icons.error, color: colorScheme.error, size: 18),
            const SizedBox(width: 8),
            Expanded(
              child: Text(
                item.error ?? 'Download failed',
                style: Theme.of(context)
                    .textTheme
                    .bodySmall
                    ?.copyWith(color: colorScheme.error),
              ),
            ),
          ],
        );

      case DownloadStatus.cancelled:
        return Row(
          children: <Widget>[
            Icon(Icons.cancel_outlined, color: colorScheme.outline, size: 18),
            const SizedBox(width: 8),
            Text(
              'Cancelled',
              style: Theme.of(context)
                  .textTheme
                  .bodySmall
                  ?.copyWith(color: colorScheme.outline),
            ),
          ],
        );
    }
  }
}

String _formatBytes(num bytes) {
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

String _formatSpeed(double bytesPerSecond) =>
    '${_formatBytes(bytesPerSecond)}/s';
