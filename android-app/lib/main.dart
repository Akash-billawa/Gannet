import 'package:flutter/widgets.dart';

import 'src/app.dart';
import 'src/core/download_engine.dart';
import 'src/data/download_manager.dart';
import 'src/data/download_store.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  const store = PlatformDownloadStore();
  final engine = DownloadEngine(
    tempDirectoryProvider: store.temporaryDirectory,
  );
  final manager = DownloadManager(
    download: engine.download,
    store: store,
  );
  runApp(GannetApp(manager: manager));
}
