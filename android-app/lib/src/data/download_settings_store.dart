import 'package:flutter/foundation.dart';

import 'state_store.dart';

/// Persists download concurrency settings via [StateStore].
class DownloadSettingsStore {
  const DownloadSettingsStore(this._stateStore);

  static const int minConcurrency = 1;
  static const int maxConcurrency = 3;
  static const int defaultConcurrency = 2;

  final StateStore _stateStore;

  /// Loads the persisted concurrency limit (`1..3`), or `null` on missing,
  /// unreadable, or out-of-range state.
  Future<int?> load() async {
    try {
      final state = await _stateStore.load();
      return normalizeOrNull(state.maxConcurrentDownloads);
    } catch (_) {
      return null;
    }
  }

  /// Saves [value] (valid `1..3`, otherwise `null`) via [StateStore].
  Future<void> save(int? value) async {
    try {
      await _stateStore.updateMaxConcurrentDownloads(normalizeOrNull(value));
    } catch (_) {
      // Best-effort local preference persistence.
    }
  }

  /// Returns [value] if within `1..3`, or `null` otherwise.
  static int? normalizeOrNull(int? value) {
    if (value == null || value < minConcurrency || value > maxConcurrency) {
      return null;
    }
    return value;
  }
}

/// Reactive download concurrency controller backed by [DownloadSettingsStore].
class DownloadConcurrencyController extends ValueNotifier<int> {
  DownloadConcurrencyController({
    int initialConcurrency = DownloadSettingsStore.defaultConcurrency,
    DownloadSettingsStore? store,
  })  : _store = store,
        super(clamp(initialConcurrency));

  final DownloadSettingsStore? _store;

  /// Loads the saved concurrency limit from storage, defaulting to `2`.
  Future<void> load() async {
    final store = _store;
    if (store == null) {
      return;
    }
    final loaded = await store.load();
    value = loaded ?? DownloadSettingsStore.defaultConcurrency;
  }

  /// Updates [value] immediately (clamped to `1..3`) and persists if a store
  /// is configured.
  Future<void> setConcurrency(int count) async {
    final clamped = clamp(count);
    if (value != clamped) {
      value = clamped;
    }
    final store = _store;
    if (store != null) {
      await store.save(clamped);
    }
  }

  /// Clamps [count] into the supported `1..3` concurrency range.
  static int clamp(int count) => count.clamp(
        DownloadSettingsStore.minConcurrency,
        DownloadSettingsStore.maxConcurrency,
      );
}
