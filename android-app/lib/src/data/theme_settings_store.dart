import 'package:flutter/material.dart';

import 'state_store.dart';

/// Persists minimal app appearance settings via [StateStore].
class ThemeSettingsStore {
  const ThemeSettingsStore(this._stateStore);

  final StateStore _stateStore;

  /// Loads the persisted [ThemeMode], defaulting to [ThemeMode.system] on
  /// missing, unreadable, or malformed state.
  Future<ThemeMode> loadThemeMode() async {
    try {
      final state = await _stateStore.load();
      return parseThemeMode(state.appearance);
    } catch (_) {
      return ThemeMode.system;
    }
  }

  /// Saves [mode] via [StateStore].
  Future<void> saveThemeMode(ThemeMode mode) async {
    try {
      await _stateStore.updateAppearance(encodeThemeMode(mode));
    } catch (_) {
      // Best-effort local preference persistence.
    }
  }

  static ThemeMode parseThemeMode(String? value) {
    switch (value?.trim().toLowerCase()) {
      case 'dark':
        return ThemeMode.dark;
      case 'light':
        return ThemeMode.light;
      case 'system':
      default:
        return ThemeMode.system;
    }
  }

  static String encodeThemeMode(ThemeMode mode) {
    switch (mode) {
      case ThemeMode.dark:
        return 'dark';
      case ThemeMode.light:
        return 'light';
      case ThemeMode.system:
        return 'system';
    }
  }
}

/// Reactive [ThemeMode] controller backed by [ThemeSettingsStore].
class ThemeModeController extends ValueNotifier<ThemeMode> {
  ThemeModeController({
    ThemeMode initialMode = ThemeMode.system,
    ThemeSettingsStore? store,
  })  : _store = store,
        super(initialMode);

  final ThemeSettingsStore? _store;

  /// Loads the saved [ThemeMode] from storage if a store is configured.
  Future<void> load() async {
    final store = _store;
    if (store == null) {
      return;
    }
    value = await store.loadThemeMode();
  }

  /// Updates [value] immediately and persists [mode] if a store is configured.
  Future<void> setThemeMode(ThemeMode mode) async {
    if (value != mode) {
      value = mode;
    }
    final store = _store;
    if (store != null) {
      await store.saveThemeMode(mode);
    }
  }
}
