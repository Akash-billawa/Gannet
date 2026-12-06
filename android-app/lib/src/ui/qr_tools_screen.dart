import 'dart:async';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:image/image.dart' as img;
import 'package:image_picker/image_picker.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import 'package:qr_flutter/qr_flutter.dart';
import 'package:zxing2/qrcode.dart' as zxing;

import '../core/gannet_envelope.dart';
import '../core/gannet_transfer.dart';
import '../core/qr_payload.dart';
import '../core/url_utils.dart';

/// Builder for a custom QR scanner widget, used in tests to inject fake scans.
typedef ScannerBuilder = Widget Function(
  BuildContext context,
  ValueChanged<String> onCode,
);

/// A single download entry returned by [QrToolsScreen].
class QrScanItem {
  final Uri url;
  final String? fileName;

  const QrScanItem({required this.url, this.fileName});
}

/// Result returned when [QrToolsScreen] finishes scanning a download or Gannet QR.
class QrScanResult {
  final List<QrScanItem> items;
  final int skipped;
  final bool fromGannet;

  const QrScanResult({
    required this.items,
    this.skipped = 0,
    this.fromGannet = false,
  });
}

/// Creates the configured [MobileScannerController] for Gannet QR scanning.
MobileScannerController createGannetQrScannerController() =>
    MobileScannerController(
      formats: const <BarcodeFormat>[BarcodeFormat.qrCode],
      detectionSpeed: DetectionSpeed.unrestricted,
      cameraResolution: const Size(1280, 720),
    );

/// Screen providing QR code scanning and QR code generation tabs.
class QrToolsScreen extends StatefulWidget {
  const QrToolsScreen({
    super.key,
    this.initialIndex = 0,
    this.initialUrl = '',
    this.scannerBuilder,
  });

  final int initialIndex;
  final String initialUrl;
  final ScannerBuilder? scannerBuilder;

  @override
  State<QrToolsScreen> createState() => _QrToolsScreenState();
}

class _QrToolsScreenState extends State<QrToolsScreen>
    with SingleTickerProviderStateMixin, WidgetsBindingObserver {
  static const Duration _invalidRepeatCooldown = Duration(seconds: 2);

  late final TabController _tabController;
  late final TextEditingController _urlController;
  final GannetTransferCollector _collector = GannetTransferCollector();
  MobileScannerController? _scannerController;

  bool _handled = false;
  bool _finishingTransfer = false;
  String? _scanError;
  String? _scanStatus;
  GannetTransferSession? _activeSession;
  GannetTransferSession? _pendingEncryptedSession;
  String? _lastInvalidPayload;
  DateTime? _lastInvalidAt;

  Uri? _qrUri;
  String? _qrError;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    if (widget.scannerBuilder == null) {
      _scannerController = createGannetQrScannerController();
    }
    _tabController = TabController(
      length: 2,
      vsync: this,
      initialIndex: widget.initialIndex.clamp(0, 1),
    );
    _urlController = TextEditingController(text: widget.initialUrl);
    _updateQrInput(_urlController.text);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    final controller = _scannerController;
    if (controller == null) {
      return;
    }
    switch (state) {
      case AppLifecycleState.resumed:
        unawaited(controller.start().catchError((_) {}));
      case AppLifecycleState.inactive:
      case AppLifecycleState.hidden:
      case AppLifecycleState.paused:
      case AppLifecycleState.detached:
        unawaited(controller.stop().catchError((_) {}));
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _tabController.dispose();
    _urlController.dispose();
    super.dispose();
    final controller = _scannerController;
    if (controller != null) {
      try {
        unawaited(controller.dispose().catchError((_) {}));
      } catch (_) {}
    }
  }

  void _updateQrInput(String raw) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) {
      _qrUri = null;
      _qrError = null;
      return;
    }

    final parsed = parseDownloadUri(trimmed);
    if (parsed == null) {
      _qrUri = null;
      _qrError = 'Enter a valid http(s) link';
      return;
    }

    _qrUri = parsed;
    _qrError = null;
  }

  void _onDetect(BarcodeCapture capture) {
    try {
      for (final barcode in capture.barcodes) {
        final raw = barcode.rawValue;
        if (raw != null && raw.isNotEmpty) {
          _handleScannedCode(raw);
          return;
        }
      }
    } catch (_) {
      // Never throw from scanner callback.
    }
  }

  void _handleScannedCode(String raw) {
    try {
      if (_handled || !mounted) {
        return;
      }

      final trimmed = raw.trim();
      if (GannetEnvelope.looksLikeEnvelope(trimmed)) {
        final GannetEnvelope envelope;
        try {
          envelope = GannetEnvelope.parse(trimmed);
        } on GannetEnvelopeException catch (e) {
          _setScanErrorWithCooldown(trimmed, 'Gannet QR rejected: ${e.message}');
          return;
        }

        final result = _collector.add(envelope);
        switch (result.status) {
          case GannetPartStatus.conflict:
            setState(() {
              _scanError =
                  'Gannet QR: this part conflicts with the current transfer';
            });
            return;
          case GannetPartStatus.duplicate:
            return;
          case GannetPartStatus.added:
            final session = result.session;
            final String status;
            if (session.partCount == 1) {
              status = 'Gannet transfer: part received';
            } else {
              final base =
                  'Gannet transfer: ${session.collectedCount}/${session.partCount} parts received';
              final missing = session.missingPartIndices;
              final missingLabel =
                  missing.length == 1 ? 'missing part' : 'missing parts';
              final missingText = missing.map((index) => index + 1).join(', ');
              status = session.isComplete
                  ? base
                  : '$base - keep the QR playing ($missingLabel $missingText)';
            }
            setState(() {
              _scanError = null;
              _activeSession = session;
              _scanStatus = status;
            });
            if (session.isComplete && !_finishingTransfer) {
              unawaited(_finishGannetTransfer(session));
            }
            return;
        }
      }

      final payload = classifyQrPayload(trimmed);
      final url = payload.url;
      if (payload.isDownloadLink && url != null) {
        _handled = true;
        Navigator.of(context).pop(
          QrScanResult(
            items: <QrScanItem>[QrScanItem(url: url)],
            fromGannet: false,
          ),
        );
        return;
      }

      _setScanErrorWithCooldown(
        trimmed,
        payload.error ?? 'QR code does not contain an http(s) link',
      );
    } catch (_) {
      // Never throw from scanner callback.
    }
  }

  void _setScanErrorWithCooldown(String payloadKey, String message) {
    final now = DateTime.now();
    if (_lastInvalidPayload == payloadKey &&
        _lastInvalidAt != null &&
        now.difference(_lastInvalidAt!) < _invalidRepeatCooldown) {
      return;
    }

    _lastInvalidPayload = payloadKey;
    _lastInvalidAt = now;
    setState(() {
      _scanError = message;
    });
  }

  Future<String?> _promptPassphrase() {
    return showDialog<String>(
      context: context,
      builder: (_) => const _PassphraseDialog(),
    );
  }

  Future<void> _finishGannetTransfer(GannetTransferSession session) async {
    if (_finishingTransfer || _handled || !mounted) {
      return;
    }
    _finishingTransfer = true;
    try {
      String? passphrase;
      if (session.isEncrypted) {
        passphrase = await _promptPassphrase();
        if (!mounted || _handled) {
          return;
        }
        if (passphrase == null || passphrase.isEmpty) {
          setState(() {
            _pendingEncryptedSession = session;
            _scanStatus =
                'Encrypted Gannet transfer ready - passphrase required';
            _scanError = null;
          });
          return;
        }
      }

      final payload = session.reconstruct(passphrase: passphrase);
      if (payload.items.isEmpty) {
        _collector.remove(session.transferId);
        final reasons = payload.skipped.take(3).join('; ');
        final message = reasons.isEmpty
            ? 'Gannet QR contained no usable downloads'
            : 'Gannet QR contained no usable downloads: $reasons';
        setState(() {
          if (_pendingEncryptedSession?.transferId == session.transferId) {
            _pendingEncryptedSession = null;
          }
          if (_activeSession?.transferId == session.transferId) {
            _activeSession = null;
          }
          _scanStatus = null;
          _scanError = message;
        });
        return;
      }

      if (_handled || !mounted) {
        return;
      }
      _handled = true;
      _pendingEncryptedSession = null;
      _collector.remove(session.transferId);
      final items = payload.items
          .map((item) => QrScanItem(url: item.url, fileName: item.fileName))
          .toList(growable: false);
      Navigator.of(context).pop(
        QrScanResult(
          items: items,
          skipped: payload.skipped.length,
          fromGannet: true,
        ),
      );
    } on GannetTransferException catch (e) {
      if (!mounted) {
        return;
      }
      if (e.code == 'ERR_DECRYPTION_FAILED') {
        setState(() {
          _pendingEncryptedSession = session;
          _scanError = 'Wrong passphrase. Try again.';
        });
      } else {
        _collector.remove(session.transferId);
        setState(() {
          if (_pendingEncryptedSession?.transferId == session.transferId) {
            _pendingEncryptedSession = null;
          }
          _scanError = 'Gannet transfer failed: ${e.message}';
        });
      }
    } catch (e) {
      if (mounted) {
        setState(() {
          _scanError = 'Gannet transfer failed: $e';
        });
      }
    } finally {
      _finishingTransfer = false;
    }
  }

  Future<void> _copyQrLink() async {
    final uri = _qrUri;
    if (uri == null) {
      return;
    }

    await Clipboard.setData(ClipboardData(text: uri.toString()));
    if (!mounted) {
      return;
    }
    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(const SnackBar(content: Text('Link copied')));
  }

  String? _decodeQrWithZxing(img.Image decoded) {
    final rgba = decoded.convert(
      format: img.Format.uint8,
      numChannels: 4,
      noAnimation: true,
    );
    if (rgba.width <= 0 || rgba.height <= 0) {
      return null;
    }

    final pixels = Int32List(rgba.width * rgba.height);
    var index = 0;
    for (final pixel in rgba) {
      final a = pixel.a.toInt();
      final r = a == 255
          ? pixel.r.toInt()
          : (pixel.r.toInt() * a + 255 * (255 - a)) ~/ 255;
      final g = a == 255
          ? pixel.g.toInt()
          : (pixel.g.toInt() * a + 255 * (255 - a)) ~/ 255;
      final b = a == 255
          ? pixel.b.toInt()
          : (pixel.b.toInt() * a + 255 * (255 - a)) ~/ 255;
      pixels[index++] = (r << 16) | (g << 8) | b;
    }

    final source = zxing.RGBLuminanceSource(rgba.width, rgba.height, pixels);
    final hints = zxing.DecodeHints()..put(zxing.DecodeHintType.tryHarder);
    final reader = zxing.QRCodeReader();

    for (final binarizer in <zxing.Binarizer>[
      zxing.HybridBinarizer(source),
      zxing.GlobalHistogramBinarizer(source),
    ]) {
      try {
        final result = reader.decode(
          zxing.BinaryBitmap(binarizer),
          hints: hints,
        );
        if (result.text.isNotEmpty) {
          return result.text;
        }
      } on zxing.ReaderException {
        // Fall through to the next binarizer or MobileScanner.analyzeImage.
      }
    }
    return null;
  }

  Future<void> _uploadQrImage() async {
    try {
      final List<XFile> files = await ImagePicker().pickMultiImage();
      if (files.isEmpty || !mounted || _handled || _finishingTransfer) {
        return;
      }

      final controller = _scannerController;
      if (controller == null) {
        setState(() => _scanError = 'Image uploads need the camera scanner');
        return;
      }

      var decodedImages = 0;
      var failedImages = 0;

      for (final file in files) {
        if (!mounted || _handled || _finishingTransfer) {
          break;
        }

        try {
          final bytes = await file.readAsBytes();
          if (!mounted || _handled || _finishingTransfer) {
            break;
          }

          final decoded = img.decodeImage(bytes);
          if (decoded != null) {
            final text = _decodeQrWithZxing(decoded);
            if (text != null && text.trim().isNotEmpty) {
              decodedImages++;
              _handleScannedCode(text);
              continue;
            }
          }

          final capture = await controller.analyzeImage(file.path);
          if (!mounted || _handled || _finishingTransfer) {
            break;
          }

          final values = capture?.barcodes
                  .map((b) => b.rawValue)
                  .whereType<String>()
                  .where((s) => s.trim().isNotEmpty)
                  .toList(growable: false) ??
              const <String>[];

          if (values.isEmpty) {
            failedImages++;
            continue;
          }

          decodedImages++;
          for (final value in values) {
            _handleScannedCode(value);
            if (!mounted || _handled || _finishingTransfer) {
              break;
            }
          }
        } catch (_) {
          failedImages++;
        }
      }

      if (!mounted || _handled || _finishingTransfer) {
        return;
      }

      if (decodedImages == 0) {
        setState(() => _scanError = 'No QR code found in the selected images');
      } else if (failedImages > 0) {
        setState(
          () => _scanError =
              'Read $decodedImages of ${files.length} images; no QR code in the rest',
        );
      } else {
        setState(() => _scanError = null);
      }
    } catch (e) {
      if (mounted) {
        setState(() => _scanError = 'Could not read QR image: $e');
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('QR code'),
        bottom: TabBar(
          controller: _tabController,
          tabs: const <Tab>[
            Tab(text: 'Scan'),
            Tab(text: 'Create'),
          ],
        ),
      ),
      body: TabBarView(
        controller: _tabController,
        children: <Widget>[
          _buildScanTab(context),
          _buildCreateTab(context),
        ],
      ),
    );
  }

  Widget _buildScanTab(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    final scannerWidget = widget.scannerBuilder != null
        ? widget.scannerBuilder!(context, _handleScannedCode)
        : MobileScanner(
            controller: _scannerController,
            onDetect: _onDetect,
            errorBuilder: (context, error, child) {
              return Center(
                child: Padding(
                  padding: const EdgeInsets.all(24),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: <Widget>[
                      Icon(
                        Icons.videocam_off_outlined,
                        size: 48,
                        color: colorScheme.error,
                      ),
                      const SizedBox(height: 12),
                      const Text(
                        'Camera unavailable or permission denied',
                        textAlign: TextAlign.center,
                      ),
                    ],
                  ),
                ),
              );
            },
          );

    return Column(
      children: <Widget>[
        Expanded(
          child: Stack(
            fit: StackFit.expand,
            children: <Widget>[
              scannerWidget,
              IgnorePointer(
                child: Center(
                  child: Container(
                    width: 240,
                    height: 240,
                    decoration: BoxDecoration(
                      border: Border.all(
                        color: colorScheme.primary,
                        width: 3,
                      ),
                      borderRadius: BorderRadius.circular(16),
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
        Container(
          width: double.infinity,
          padding: const EdgeInsets.all(16),
          color: colorScheme.surface,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: <Widget>[
              FilledButton.tonalIcon(
                key: const Key('upload-qr-image'),
                onPressed: _uploadQrImage,
                icon: const Icon(Icons.image),
                label: const Text('Upload image'),
              ),
              const SizedBox(height: 8),
              const Text(
                'Point the camera at a download link or a Gannet QR code. For multi-part Gannet codes, keep the QR playing until every part is collected.',
                textAlign: TextAlign.center,
              ),
              if (_scanStatus != null) ...<Widget>[
                const SizedBox(height: 8),
                Text(
                  _scanStatus!,
                  key: const Key('gannet-scan-status'),
                  textAlign: TextAlign.center,
                ),
              ],
              if (_activeSession != null &&
                  _activeSession!.partCount > 1) ...<Widget>[
                const SizedBox(height: 8),
                LinearProgressIndicator(
                  key: const Key('gannet-scan-progress'),
                  value:
                      _activeSession!.collectedCount / _activeSession!.partCount,
                ),
              ],
              if (_pendingEncryptedSession != null) ...<Widget>[
                const SizedBox(height: 8),
                TextButton(
                  key: const Key('enter-passphrase'),
                  onPressed: () {
                    final session = _pendingEncryptedSession;
                    if (session != null) {
                      unawaited(_finishGannetTransfer(session));
                    }
                  },
                  child: const Text('Enter passphrase'),
                ),
              ],
              if (_scanError != null) ...<Widget>[
                const SizedBox(height: 8),
                Text(
                  _scanError!,
                  textAlign: TextAlign.center,
                  style: TextStyle(color: colorScheme.error),
                ),
              ],
            ],
          ),
        ),
      ],
    );
  }

  Widget _buildCreateTab(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    final uri = _qrUri;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: <Widget>[
          TextField(
            key: const Key('qr-url-field'),
            controller: _urlController,
            keyboardType: TextInputType.url,
            autocorrect: false,
            decoration: InputDecoration(
              labelText: 'Download link',
              hintText: 'https://example.com/file.zip',
              border: const OutlineInputBorder(),
              errorText: _qrError,
            ),
            onChanged: (value) {
              setState(() {
                _updateQrInput(value);
              });
            },
          ),
          const SizedBox(height: 24),
          if (uri != null) ...<Widget>[
            Center(
              child: QrImageView(
                key: const Key('qr-image'),
                data: uri.toString(),
                version: QrVersions.auto,
                size: 240,
                backgroundColor: Colors.white,
                eyeStyle: const QrEyeStyle(
                  eyeShape: QrEyeShape.square,
                  color: Colors.black,
                ),
                dataModuleStyle: const QrDataModuleStyle(
                  dataModuleShape: QrDataModuleShape.square,
                  color: Colors.black,
                ),
              ),
            ),
            const SizedBox(height: 16),
            Text(
              'Scan this code with another device to open the download link.',
              textAlign: TextAlign.center,
              style: Theme.of(context).textTheme.bodyMedium,
            ),
            const SizedBox(height: 16),
            Center(
              child: FilledButton.tonalIcon(
                key: const Key('copy-qr-link'),
                onPressed: _copyQrLink,
                icon: const Icon(Icons.copy),
                label: const Text('Copy link'),
              ),
            ),
          ] else if (_urlController.text.trim().isEmpty) ...<Widget>[
            const SizedBox(height: 24),
            Icon(
              Icons.qr_code_2,
              size: 72,
              color: colorScheme.outline,
            ),
            const SizedBox(height: 12),
            const Text(
              'Enter a link to create a QR code.',
              textAlign: TextAlign.center,
            ),
          ],
        ],
      ),
    );
  }
}

class _PassphraseDialog extends StatefulWidget {
  const _PassphraseDialog();

  @override
  State<_PassphraseDialog> createState() => _PassphraseDialogState();
}

class _PassphraseDialogState extends State<_PassphraseDialog> {
  final TextEditingController _controller = TextEditingController();

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('Passphrase required'),
      content: TextField(
        key: const Key('passphrase-field'),
        controller: _controller,
        obscureText: true,
        autofocus: true,
        decoration: const InputDecoration(
          labelText: 'Passphrase',
          border: OutlineInputBorder(),
        ),
        onSubmitted: (value) => Navigator.of(context).pop(value),
      ),
      actions: <Widget>[
        TextButton(
          key: const Key('passphrase-cancel'),
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        FilledButton(
          key: const Key('passphrase-submit'),
          onPressed: () => Navigator.of(context).pop(_controller.text),
          child: const Text('Decrypt'),
        ),
      ],
    );
  }
}
