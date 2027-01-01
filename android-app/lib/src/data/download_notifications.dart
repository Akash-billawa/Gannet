import 'dart:async';

import 'package:flutter/services.dart';

/// User actions triggered from download notifications.
enum DownloadNotificationActionType {
  pause,
  resume,
  cancel,
  retry,
  pauseAll,
  cancelAll,
}

/// Action event emitted by platform download notifications.
class DownloadNotificationAction {
  const DownloadNotificationAction({
    required this.type,
    this.downloadId,
  });

  final DownloadNotificationActionType type;
  final String? downloadId;

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is DownloadNotificationAction &&
          runtimeType == other.runtimeType &&
          type == other.type &&
          downloadId == other.downloadId;

  @override
  int get hashCode => Object.hash(type, downloadId);

  @override
  String toString() =>
      'DownloadNotificationAction(type: $type, downloadId: $downloadId)';
}

/// Platform abstraction for background download foreground service and notifications.
abstract class DownloadNotifications {
  Future<bool> ensurePermission();

  Future<void> startForeground();

  Future<void> updateProgress({
    required int activeCount,
    String? singleId,
    String? singleFileName,
    int? percent,
    String? subtitle,
  });

  Future<void> stopForeground();

  Future<void> showFinished({
    required String downloadId,
    required String fileName,
    required bool success,
    String? error,
  });

  Stream<DownloadNotificationAction> get actions;

  void dispose();
}

/// [DownloadNotifications] implementation backed by Android platform channels.
class PlatformDownloadNotifications implements DownloadNotifications {
  PlatformDownloadNotifications({
    MethodChannel channel =
        const MethodChannel('com.gannet.downloader/notifications'),
    EventChannel actionsChannel =
        const EventChannel('com.gannet.downloader/notifications/actions'),
  })  : _channel = channel,
        _actionsChannel = actionsChannel;

  final MethodChannel _channel;
  final EventChannel _actionsChannel;

  StreamController<DownloadNotificationAction>? _actionsController;
  StreamSubscription<dynamic>? _eventSubscription;
  bool _disposed = false;

  @override
  Future<bool> ensurePermission() async {
    if (_disposed) {
      return false;
    }
    try {
      return await _channel.invokeMethod<bool>('ensurePermission') ?? false;
    } on MissingPluginException {
      return false;
    }
  }

  @override
  Future<void> startForeground() async {
    if (_disposed) {
      return;
    }
    try {
      await _channel.invokeMethod<void>('start');
    } on MissingPluginException {
      // No-op on non-Android platforms and in tests without channel mocks.
    }
  }

  @override
  Future<void> updateProgress({
    required int activeCount,
    String? singleId,
    String? singleFileName,
    int? percent,
    String? subtitle,
  }) async {
    if (_disposed) {
      return;
    }
    try {
      await _channel.invokeMethod<void>(
        'update',
        <String, dynamic>{
          'activeCount': activeCount,
          'singleId': singleId,
          'singleFileName': singleFileName,
          'percent': percent,
          'subtitle': subtitle,
        },
      );
    } on MissingPluginException {
      // No-op on non-Android platforms and in tests without channel mocks.
    }
  }

  @override
  Future<void> stopForeground() async {
    if (_disposed) {
      return;
    }
    try {
      await _channel.invokeMethod<void>('stop');
    } on MissingPluginException {
      // No-op on non-Android platforms and in tests without channel mocks.
    }
  }

  @override
  Future<void> showFinished({
    required String downloadId,
    required String fileName,
    required bool success,
    String? error,
  }) async {
    if (_disposed) {
      return;
    }
    try {
      await _channel.invokeMethod<void>(
        'finished',
        <String, dynamic>{
          'downloadId': downloadId,
          'fileName': fileName,
          'success': success,
          'error': error,
        },
      );
    } on MissingPluginException {
      // No-op on non-Android platforms and in tests without channel mocks.
    }
  }

  @override
  Stream<DownloadNotificationAction> get actions {
    if (_disposed) {
      return const Stream<DownloadNotificationAction>.empty();
    }
    final existing = _actionsController;
    if (existing != null) {
      return existing.stream;
    }
    final controller = StreamController<DownloadNotificationAction>.broadcast(
      onListen: _startListening,
      onCancel: _stopListening,
    );
    _actionsController = controller;
    return controller.stream;
  }

  void _startListening() {
    if (_disposed || _eventSubscription != null) {
      return;
    }
    _eventSubscription = _actionsChannel.receiveBroadcastStream().listen(
      (dynamic event) {
        final action = _parseAction(event);
        final controller = _actionsController;
        if (action != null && controller != null && !controller.isClosed) {
          controller.add(action);
        }
      },
      onError: (Object error, StackTrace stackTrace) {
        if (error is MissingPluginException) {
          return;
        }
        final controller = _actionsController;
        if (controller != null && !controller.isClosed) {
          controller.addError(error, stackTrace);
        }
      },
    );
  }

  void _stopListening() {
    final sub = _eventSubscription;
    _eventSubscription = null;
    if (sub != null) {
      unawaited(sub.cancel());
    }
  }

  static DownloadNotificationAction? _parseAction(dynamic event) {
    if (event is! Map) {
      return null;
    }
    final rawType = event['action'];
    if (rawType is! String || rawType.isEmpty) {
      return null;
    }
    DownloadNotificationActionType? type;
    for (final candidate in DownloadNotificationActionType.values) {
      if (candidate.name == rawType) {
        type = candidate;
        break;
      }
    }
    if (type == null) {
      return null;
    }
    final rawId = event['downloadId'] ?? event['id'];
    final downloadId =
        rawId is String && rawId.isNotEmpty ? rawId : null;
    return DownloadNotificationAction(type: type, downloadId: downloadId);
  }

  @override
  void dispose() {
    if (_disposed) {
      return;
    }
    _disposed = true;
    _stopListening();
    final controller = _actionsController;
    _actionsController = null;
    if (controller != null && !controller.isClosed) {
      unawaited(controller.close());
    }
  }
}
