# Gannet Android App

Gannet is a lightweight Material 3 download manager for Android built with Flutter. It downloads files over HTTP and HTTPS into the device Downloads directory and includes built-in QR code tools for sharing and scanning download links.

## Features

- **HTTP/HTTPS Download Manager**: Validate and start downloads from pasted or typed links, track live progress, bytes transferred, and speed, cancel active transfers, clear finished entries, and save completed files to `Download/Gannet`.
- **QR Code Scan & Create**: Scan QR codes containing HTTP/HTTPS links to start downloads immediately, or generate and copy a shareable QR code from any valid download URL.

## Requirements

- Flutter 3.41+
- Android 10 (API 29+) or newer

## Commands

```sh
flutter pub get
flutter analyze
flutter test
flutter run
flutter build apk --debug
```

## Architecture

- **Core & Engine (`lib/src/core/`)**: Pure Dart URL validation and filename sanitization (`url_utils.dart`), QR payload classification (`qr_payload.dart`), transfer models and cancellation tokens (`download_models.dart`), and streaming HTTP/HTTPS downloader (`download_engine.dart`).
- **Storage & MediaStore Bridge (`lib/src/data/download_store.dart`, Android native channel)**: `PlatformDownloadStore` resolves temporary storage via `path_provider` and invokes the `com.gannet.downloader/storage` method channel to commit completed files via Android MediaStore into `Download/Gannet`.
- **Download Manager (`lib/src/data/download_manager.dart`)**: `ChangeNotifier` state coordinator managing active/finished items, unique filename allocation, progress updates, cancellation, and cleanup.
- **UI & QR Tools (`lib/src/app.dart`, `lib/src/ui/`)**: `GannetApp` configures the Material 3 theme; `HomeScreen` handles link entry and the reactive download list; `QrToolsScreen` provides live camera scanning (`mobile_scanner`) and QR rendering (`qr_flutter`).

## Limitations

- Download history is stored in memory only and resets when the app restarts.
- Downloads run only while the app is active; there is no background service or pause/resume support.
- Cleartext HTTP links are permitted so user-provided HTTP URLs can be downloaded.
- A device camera and camera permission are required for live QR scanning.
- Saved files are written to the public `Download/Gannet` directory on Android.
