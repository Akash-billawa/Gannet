import 'dart:async';

import 'package:flutter/services.dart';

/// Payload received from an Android `ACTION_SEND` or `ACTION_VIEW` intent.
class SharedLinkPayload {
  const SharedLinkPayload({
    required this.text,
    this.fromView = false,
  });

  final String text;
  final bool fromView;

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is SharedLinkPayload &&
          runtimeType == other.runtimeType &&
          text == other.text &&
          fromView == other.fromView;

  @override
  int get hashCode => Object.hash(text, fromView);

  @override
  String toString() => 'SharedLinkPayload(text: $text, fromView: $fromView)';
}

/// Bridge for consuming initial and streamed shared links from the host platform.
abstract class ShareIntentBridge {
  Future<SharedLinkPayload?> consumeInitial();

  Stream<SharedLinkPayload> get links;

  void dispose();
}

/// [ShareIntentBridge] implementation backed by Android platform channels.
class PlatformShareIntentBridge implements ShareIntentBridge {
  PlatformShareIntentBridge({
    MethodChannel channel = const MethodChannel('com.gannet.downloader/share'),
    EventChannel eventsChannel =
        const EventChannel('com.gannet.downloader/share/events'),
  })  : _channel = channel,
        _eventsChannel = eventsChannel;

  final MethodChannel _channel;
  final EventChannel _eventsChannel;

  StreamController<SharedLinkPayload>? _linksController;
  StreamSubscription<dynamic>? _eventSubscription;
  bool _disposed = false;

  @override
  Future<SharedLinkPayload?> consumeInitial() async {
    if (_disposed) {
      return null;
    }
    try {
      final result = await _channel.invokeMethod<dynamic>('consumeInitial');
      return _parsePayload(result);
    } on MissingPluginException {
      return null;
    }
  }

  @override
  Stream<SharedLinkPayload> get links {
    if (_disposed) {
      return const Stream<SharedLinkPayload>.empty();
    }
    final existing = _linksController;
    if (existing != null) {
      return existing.stream;
    }
    final controller = StreamController<SharedLinkPayload>.broadcast(
      onListen: _startListening,
      onCancel: _stopListening,
    );
    _linksController = controller;
    return controller.stream;
  }

  void _startListening() {
    if (_disposed || _eventSubscription != null) {
      return;
    }
    _eventSubscription = _eventsChannel.receiveBroadcastStream().listen(
      (dynamic event) {
        final payload = _parsePayload(event);
        final controller = _linksController;
        if (payload != null && controller != null && !controller.isClosed) {
          controller.add(payload);
        }
      },
      onError: (Object error, StackTrace stackTrace) {
        if (error is MissingPluginException) {
          return;
        }
        final controller = _linksController;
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
      unawaited(sub.cancel().catchError((_) {}));
    }
  }

  static SharedLinkPayload? _parsePayload(dynamic raw) {
    if (raw is! Map) {
      return null;
    }
    final rawText = raw['text'];
    if (rawText is! String || rawText.isEmpty) {
      return null;
    }
    final rawFromView = raw['fromView'];
    final fromView = rawFromView is bool ? rawFromView : false;
    return SharedLinkPayload(text: rawText, fromView: fromView);
  }

  @override
  void dispose() {
    if (_disposed) {
      return;
    }
    _disposed = true;
    _stopListening();
    final controller = _linksController;
    _linksController = null;
    if (controller != null && !controller.isClosed) {
      unawaited(controller.close());
    }
  }
}
