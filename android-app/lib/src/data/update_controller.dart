import 'package:flutter/foundation.dart';

import '../core/app_version.dart';
import 'state_store.dart';
import 'update_service.dart';

/// Lifecycle phase of an application update check.
enum UpdateCheckPhase { idle, checking, upToDate, updateAvailable, failed }

/// Coordinates checking for updates and persisting dismissed release versions.
class UpdateController extends ChangeNotifier {
  UpdateController({
    required UpdateChecker checker,
    required StateStore stateStore,
    AppVersion currentVersion = currentAppVersion,
    String? dismissedVersion,
  })  : _checker = checker,
        _stateStore = stateStore,
        _currentVersion = currentVersion,
        _dismissedVersion =
            dismissedVersion ?? stateStore.current.updateDismissedVersion;

  final UpdateChecker _checker;
  final StateStore _stateStore;
  final AppVersion _currentVersion;

  UpdateCheckPhase _phase = UpdateCheckPhase.idle;
  AppRelease? _release;
  String? _errorMessage;
  String? _dismissedVersion;
  Future<void>? _inFlightCheck;
  bool _disposed = false;

  UpdateCheckPhase get phase => _phase;

  bool get isChecking => _phase == UpdateCheckPhase.checking;

  AppRelease? get release => _release;

  String? get errorMessage => _errorMessage;

  String? get dismissedVersion => _dismissedVersion;

  bool get hasAvailableUpdate =>
      _release != null &&
      _release!.version.compareTo(_currentVersion) > 0 &&
      _release!.version.display != _dismissedVersion;

  /// Checks for a newer release, coalescing concurrent calls.
  Future<void> check() {
    final existing = _inFlightCheck;
    if (existing != null) {
      return existing;
    }
    final future = _runCheck();
    _inFlightCheck = future;
    return future;
  }

  Future<void> _runCheck() async {
    _phase = UpdateCheckPhase.checking;
    _errorMessage = null;
    _notify();
    try {
      final result = await _checker.check();
      switch (result.status) {
        case UpdateCheckStatus.updateAvailable:
          _release = result.release;
          _phase = UpdateCheckPhase.updateAvailable;
          _errorMessage = null;
        case UpdateCheckStatus.upToDate:
          _release = null;
          _phase = UpdateCheckPhase.upToDate;
          _errorMessage = null;
        case UpdateCheckStatus.failed:
          _phase = UpdateCheckPhase.failed;
          _errorMessage = result.message ?? "Couldn't check for updates.";
      }
    } catch (_) {
      _phase = UpdateCheckPhase.failed;
      _errorMessage = "Couldn't check for updates.";
    } finally {
      _inFlightCheck = null;
      _notify();
    }
  }

  /// Marks the currently known release as dismissed and persists the choice.
  Future<void> dismissCurrent() async {
    final currentRelease = _release;
    if (currentRelease == null) {
      return;
    }
    _dismissedVersion = currentRelease.version.display;
    _notify();
    try {
      await _stateStore.updateUpdateDismissedVersion(_dismissedVersion);
    } catch (_) {
      // Persistence failures must not break UI dismissal.
    }
  }

  void _notify() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }
}
