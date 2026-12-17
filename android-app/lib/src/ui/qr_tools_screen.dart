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
import 'theme/gannet_components.dart';
import 'theme/gannet_tokens.dart';

const MethodChannel _storageChannel = MethodChannel('com.gannet.downloader/storage');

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
    this.onOpenSettings,
  });

  final int initialIndex;
  final String initialUrl;
  final ScannerBuilder? scannerBuilder;
  final Future<void> Function()? onOpenSettings;

  @override
  State<QrToolsScreen> createState() => _QrToolsScreenState();
}

/// Permission-denied / camera-unavailable empty state for [QrToolsScreen].
class QrCameraPermissionState extends StatelessWidget {
  const QrCameraPermissionState({
    super.key,
    required this.onOpenSettings,
  });

  final VoidCallback onOpenSettings;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return Center(
      child: Padding(
        padding: const EdgeInsets.all(GannetSpacing.xl),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            Icon(
              Icons.videocam_off_outlined,
              size: 48,
              color: colors.error,
            ),
            const SizedBox(height: GannetSpacing.md),
            Text(
              'Camera access is off',
              style: textTheme.titleMedium,
              textAlign: TextAlign.center,
            ),
            const SizedBox(height: GannetSpacing.sm),
            Text(
              'Gannet needs the camera to scan QR codes. Allow camera access in Settings.',
              style: textTheme.bodyMedium?.copyWith(
                color: colors.textSecondary,
              ),
              textAlign: TextAlign.center,
            ),
            const SizedBox(height: GannetSpacing.lg),
            GSecondaryButton(
              key: const Key('qr-open-settings'),
              label: 'Open settings',
              icon: const Icon(Icons.settings),
              onPressed: onOpenSettings,
            ),
          ],
        ),
      ),
    );
  }
}

/// Bordered 48dp flashlight toggle button for the QR scanner bottom panel.
class TorchButton extends StatelessWidget {
  const TorchButton({
    super.key,
    required this.on,
    required this.onPressed,
  });

  final bool on;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);

    return Semantics(
      button: true,
      selected: on,
      label: 'Flashlight',
      child: DecoratedBox(
        decoration: BoxDecoration(
          color: on ? colors.selected : colors.panel,
          borderRadius: GannetRadii.buttonBorder,
          border: Border.all(
            color: on ? colors.hairlineStrong : colors.hairline,
            width: GannetSpacing.hairlineWidth,
          ),
        ),
        child: Material(
          color: Colors.transparent,
          borderRadius: GannetRadii.buttonBorder,
          child: InkWell(
            key: const Key('qr-torch-button'),
            onTap: onPressed,
            borderRadius: GannetRadii.buttonBorder,
            child: SizedBox(
              width: GannetSpacing.minTouchTarget,
              height: GannetSpacing.minTouchTarget,
              child: Icon(
                on ? Icons.flash_on : Icons.flash_off_outlined,
                color: on ? colors.textPrimary : colors.textSecondary,
              ),
            ),
          ),
        ),
      ),
    );
  }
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
  bool _isResumed = true;
  late bool _scannerRunning;
  bool _torchOn = false;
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
    _scannerRunning = _scannerController != null;
    _tabController = TabController(
      length: 2,
      vsync: this,
      initialIndex: widget.initialIndex.clamp(0, 1),
    );
    _tabController.addListener(_onTabChanged);
    _urlController = TextEditingController(text: widget.initialUrl);
    _updateQrInput(_urlController.text);
  }

  void _onTabChanged() {
    if (!mounted) {
      return;
    }
    setState(() {});
    _syncScanner();
  }

  void _syncScanner() {
    final c = _scannerController;
    if (c == null) {
      return;
    }
    final want = _tabController.index == 0 && _isResumed;
    if (want && !_scannerRunning) {
      _scannerRunning = true;
      unawaited(c.start().catchError((_) {}));
    } else if (!want && _scannerRunning) {
      _scannerRunning = false;
      unawaited(c.stop().catchError((_) {}));
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    _isResumed = state == AppLifecycleState.resumed;
    _syncScanner();
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _tabController.removeListener(_onTabChanged);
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
    final normalized = normalizeLinkInput(raw);
    if (normalized.isEmpty) {
      _qrUri = null;
      _qrError = null;
      return;
    }

    final parsed = parseDownloadUri(normalized);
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
    return GDialog.show<String>(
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
    final uri =
        parseDownloadUri(normalizeLinkInput(_urlController.text)) ?? _qrUri;
    if (uri == null) {
      return;
    }

    await Clipboard.setData(ClipboardData(text: uri.toString()));
    if (!mounted) {
      return;
    }
    GSnackbar.show(context, 'Link copied');
  }

  Future<void> _shareQrLink() async {
    final uri =
        parseDownloadUri(normalizeLinkInput(_urlController.text)) ?? _qrUri;
    if (uri == null) {
      return;
    }
    try {
      await _storageChannel.invokeMethod<void>(
        'shareText',
        <String, dynamic>{'text': uri.toString()},
      );
    } catch (_) {
      if (mounted) {
        GSnackbar.show(context, 'Could not share the link.', isError: true);
      }
    }
  }

  Future<void> _toggleTorch() async {
    final c = _scannerController;
    if (c == null) {
      return;
    }
    try {
      await c.toggleTorch();
      if (!mounted) {
        return;
      }
      setState(() {
        _torchOn = c.value.torchState == TorchState.on;
      });
    } catch (_) {
      if (mounted) {
        GSnackbar.show(context, 'Flashlight is unavailable.', isError: true);
      }
    }
  }

  Future<void> _openAppSettings() async {
    if (widget.onOpenSettings != null) {
      await widget.onOpenSettings!();
      return;
    }
    try {
      await _storageChannel.invokeMethod<void>('openAppSettings');
    } catch (_) {
      if (mounted) {
        GSnackbar.show(
          context,
          'Open Settings > Apps > Gannet > Permissions to allow the camera.',
        );
      }
    }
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
      appBar: GTopBar(
        title: 'QR code',
        showLogo: false,
        bottom: PreferredSize(
          preferredSize: const Size.fromHeight(72),
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 12),
            child: GFilterSegments<String>(
              selected: _tabController.index == 0 ? 'scan' : 'create',
              onSelected: (value) =>
                  _tabController.animateTo(value == 'scan' ? 0 : 1),
              options: const <GSegmentOption<String>>[
                GSegmentOption<String>(
                  value: 'scan',
                  label: 'Scan',
                  itemKey: Key('qr-tab-scan'),
                ),
                GSegmentOption<String>(
                  value: 'create',
                  label: 'Create',
                  itemKey: Key('qr-tab-create'),
                ),
              ],
            ),
          ),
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
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final scannerWidget = widget.scannerBuilder != null
        ? widget.scannerBuilder!(context, _handleScannedCode)
        : MobileScanner(
            controller: _scannerController,
            onDetect: _onDetect,
            errorBuilder: (context, error, child) {
              return QrCameraPermissionState(
                onOpenSettings: () => unawaited(_openAppSettings()),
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
              Positioned.fill(
                child: IgnorePointer(
                  child: CustomPaint(
                    painter: _ScannerOverlayPainter(
                      scrim: colors.scrim,
                      corner: Colors.white,
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
        Container(
          width: double.infinity,
          decoration: BoxDecoration(
            color: colors.panel,
            border: Border(
              top: BorderSide(
                color: colors.hairline,
                width: GannetSpacing.hairlineWidth,
              ),
            ),
          ),
          padding: EdgeInsets.fromLTRB(
            GannetSpacing.lg,
            GannetSpacing.lg,
            GannetSpacing.lg,
            GannetSpacing.lg + MediaQuery.paddingOf(context).bottom,
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: <Widget>[
              Row(
                children: <Widget>[
                  Expanded(
                    child: GSecondaryButton(
                      key: const Key('upload-qr-image'),
                      label: 'Upload image',
                      icon: const Icon(Icons.image),
                      onPressed: _uploadQrImage,
                    ),
                  ),
                  if (_scannerController != null)
                    ListenableBuilder(
                      listenable: _scannerController!,
                      builder: (BuildContext context, _) {
                        if (_scannerController!.value.torchState ==
                            TorchState.unavailable) {
                          return const SizedBox.shrink();
                        }
                        return Padding(
                          padding: const EdgeInsets.only(left: GannetSpacing.sm),
                          child: TorchButton(
                            on: _torchOn,
                            onPressed: _toggleTorch,
                          ),
                        );
                      },
                    ),
                ],
              ),
              const SizedBox(height: GannetSpacing.sm),
              Text(
                'Point the camera at a QR code.',
                textAlign: TextAlign.center,
                style: textTheme.bodyMedium?.copyWith(
                  color: colors.textSecondary,
                ),
              ),
              if (_scanStatus != null) ...<Widget>[
                const SizedBox(height: GannetSpacing.sm),
                Text(
                  _scanStatus!,
                  key: const Key('gannet-scan-status'),
                  textAlign: TextAlign.center,
                  style: GannetTypography.mono(colors),
                ),
              ],
              if (_activeSession != null &&
                  _activeSession!.partCount > 1) ...<Widget>[
                const SizedBox(height: GannetSpacing.sm),
                Text(
                  '${_activeSession!.collectedCount} of ${_activeSession!.partCount} parts',
                  key: const Key('gannet-scan-parts'),
                  style: GannetTypography.mono(colors),
                ),
                const SizedBox(height: 6),
                GProgressLine(
                  key: const Key('gannet-scan-progress'),
                  value:
                      _activeSession!.collectedCount / _activeSession!.partCount,
                ),
              ],
              if (_pendingEncryptedSession != null) ...<Widget>[
                const SizedBox(height: GannetSpacing.sm),
                GGhostButton(
                  key: const Key('enter-passphrase'),
                  label: 'Enter passphrase',
                  onPressed: () {
                    final session = _pendingEncryptedSession;
                    if (session != null) {
                      unawaited(_finishGannetTransfer(session));
                    }
                  },
                ),
              ],
              if (_scanError != null) ...<Widget>[
                const SizedBox(height: GannetSpacing.sm),
                Text(
                  _scanError!,
                  textAlign: TextAlign.center,
                  style: textTheme.bodyMedium?.copyWith(color: colors.error),
                ),
              ],
            ],
          ),
        ),
      ],
    );
  }

  Widget _buildCreateTab(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final uri = _qrUri;

    return LayoutBuilder(
      builder: (BuildContext innerContext, BoxConstraints constraints) {
        final effectiveHeight =
            constraints.maxHeight - MediaQuery.viewInsetsOf(innerContext).bottom;
        final isCompact = effectiveHeight < 460;
        final double qrSize = effectiveHeight < 320
            ? 120
            : (isCompact ? 160 : 240);
        final sectionGap = isCompact ? GannetSpacing.md : GannetSpacing.lg;
        final tilePadding = isCompact ? GannetSpacing.md : GannetSpacing.lg;

        return SingleChildScrollView(
          padding: EdgeInsets.fromLTRB(
            GannetSpacing.lg,
            GannetSpacing.lg,
            GannetSpacing.lg,
            GannetSpacing.lg + MediaQuery.paddingOf(innerContext).bottom,
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: <Widget>[
              GInput(
                fieldKey: const Key('qr-url-field'),
                controller: _urlController,
                mono: true,
                labelText: 'Download link',
                hintText: 'https://example.com/file.zip',
                keyboardType: TextInputType.url,
                textInputAction: TextInputAction.done,
                autocorrect: false,
                errorText: _qrError,
                onChanged: (value) => setState(() => _updateQrInput(value)),
                onSubmitted: (_) => FocusScope.of(innerContext).unfocus(),
              ),
              SizedBox(
                height: isCompact ? GannetSpacing.md : GannetSpacing.xl,
              ),
              if (uri != null) ...<Widget>[
                Center(
                  child: Container(
                    decoration: BoxDecoration(
                      color: Colors.white,
                      borderRadius: GannetRadii.cardBorder,
                      border: Border.all(
                        color: colors.hairlineStrong,
                        width: GannetSpacing.hairlineWidth,
                      ),
                    ),
                    padding: EdgeInsets.all(tilePadding),
                    child: QrImageView(
                      key: const Key('qr-image'),
                      data: uri.toString(),
                      version: QrVersions.auto,
                      size: qrSize,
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
                ),
                SizedBox(height: sectionGap),
                Text(
                  'Scan this code with another device to open the download link.',
                  textAlign: TextAlign.center,
                  style: textTheme.bodyMedium,
                ),
                SizedBox(height: sectionGap),
                Row(
                  children: <Widget>[
                    Expanded(
                      child: GSecondaryButton(
                        key: const Key('copy-qr-link'),
                        label: 'Copy link',
                        icon: const Icon(Icons.copy),
                        onPressed: _copyQrLink,
                      ),
                    ),
                    const SizedBox(width: GannetSpacing.sm),
                    Expanded(
                      child: GPrimaryButton(
                        key: const Key('share-qr-link'),
                        label: 'Share link',
                        icon: const Icon(Icons.share),
                        onPressed: _shareQrLink,
                      ),
                    ),
                  ],
                ),
              ] else if (_urlController.text.trim().isEmpty) ...<Widget>[
                const SizedBox(height: GannetSpacing.xl),
                Icon(
                  Icons.qr_code_2,
                  size: 72,
                  color: colors.textMuted,
                ),
                const SizedBox(height: GannetSpacing.md),
                Text(
                  'Enter a link to create a QR code.',
                  textAlign: TextAlign.center,
                  style: textTheme.bodyMedium?.copyWith(
                    color: colors.textSecondary,
                  ),
                ),
              ],
            ],
          ),
        );
      },
    );
  }
}

class _ScannerOverlayPainter extends CustomPainter {
  const _ScannerOverlayPainter({
    required this.scrim,
    required this.corner,
  });

  final Color scrim;
  final Color corner;

  @override
  void paint(Canvas canvas, Size size) {
    final hole = Rect.fromCenter(
      center: Offset(size.width / 2, size.height / 2),
      width: 240,
      height: 240,
    );
    final path = Path()
      ..addRect(Offset.zero & size)
      ..addRect(hole)
      ..fillType = PathFillType.evenOdd;
    canvas.drawPath(path, Paint()..color = scrim);

    final cornerPaint = Paint()
      ..color = corner
      ..style = PaintingStyle.stroke
      ..strokeWidth = 3
      ..strokeCap = StrokeCap.round;
    const double cornerLen = 28;

    final corners = <(Offset, Offset, Offset)>[
      (
        Offset(hole.left, hole.top + cornerLen),
        hole.topLeft,
        Offset(hole.left + cornerLen, hole.top),
      ),
      (
        Offset(hole.right - cornerLen, hole.top),
        hole.topRight,
        Offset(hole.right, hole.top + cornerLen),
      ),
      (
        Offset(hole.right, hole.bottom - cornerLen),
        hole.bottomRight,
        Offset(hole.right - cornerLen, hole.bottom),
      ),
      (
        Offset(hole.left + cornerLen, hole.bottom),
        hole.bottomLeft,
        Offset(hole.left, hole.bottom - cornerLen),
      ),
    ];
    for (final (start, vertex, end) in corners) {
      canvas.drawPath(
        Path()
          ..moveTo(start.dx, start.dy)
          ..lineTo(vertex.dx, vertex.dy)
          ..lineTo(end.dx, end.dy),
        cornerPaint,
      );
    }
  }

  @override
  bool shouldRepaint(covariant _ScannerOverlayPainter oldDelegate) {
    return scrim != oldDelegate.scrim || corner != oldDelegate.corner;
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
    return GDialogFrame(
      title: 'Passphrase required',
      content: GInput(
        fieldKey: const Key('passphrase-field'),
        controller: _controller,
        obscureText: true,
        autofocus: true,
        labelText: 'Passphrase',
        onSubmitted: (value) => Navigator.of(context).pop(value),
      ),
      actions: <Widget>[
        GGhostButton(
          key: const Key('passphrase-cancel'),
          label: 'Cancel',
          onPressed: () => Navigator.of(context).pop(),
        ),
        GPrimaryButton(
          key: const Key('passphrase-submit'),
          label: 'Decrypt',
          onPressed: () => Navigator.of(context).pop(_controller.text),
        ),
      ],
    );
  }
}
