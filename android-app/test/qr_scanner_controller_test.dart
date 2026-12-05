import 'dart:ui';

import 'package:flutter_test/flutter_test.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import 'package:readm/src/ui/qr_tools_screen.dart';

void main() {
  test(
    'createGannetQrScannerController configures QR-only unrestricted scanning with 1280x720 resolution',
    () {
      final controller = createGannetQrScannerController();

      expect(controller.formats, const <BarcodeFormat>[BarcodeFormat.qrCode]);
      expect(controller.detectionSpeed, DetectionSpeed.unrestricted);
      expect(controller.cameraResolution, const Size(1280, 720));
      expect(controller.value.zoomScale, 1.0);
    },
  );
}
