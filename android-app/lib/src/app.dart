import 'package:flutter/material.dart';

import 'data/download_manager.dart';
import 'ui/home_screen.dart';
import 'ui/qr_tools_screen.dart';

/// Root Material 3 application widget for Gannet.
class GannetApp extends StatelessWidget {
  const GannetApp({
    super.key,
    required this.manager,
    this.scannerBuilder,
  });

  final DownloadManager manager;
  final ScannerBuilder? scannerBuilder;

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Gannet',
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        useMaterial3: true,
        colorScheme: ColorScheme.fromSeed(seedColor: const Color(0xFF2563EB)),
      ),
      home: HomeScreen(
        manager: manager,
        scannerBuilder: scannerBuilder,
      ),
    );
  }
}
