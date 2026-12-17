/// Application version metadata and semantic version parsing helpers.
const String appVersionName = '1.0.10';
const int appVersionBuild = 4;
const String appVersionFull = '$appVersionName+$appVersionBuild';
const String appVersionLabel = 'Version $appVersionName ($appVersionBuild)';
const AppVersion currentAppVersion = AppVersion(1, 0, 10);

/// Parsed three-part semantic version (`major.minor.patch`).
class AppVersion implements Comparable<AppVersion> {
  const AppVersion(this.major, this.minor, this.patch);

  static final RegExp _digitsOnly = RegExp(r'^[0-9]+$');

  final int major;
  final int minor;
  final int patch;

  /// Canonical `major.minor.patch` string representation.
  String get display => '$major.$minor.$patch';

  /// Parses [raw] into an [AppVersion], returning `null` if invalid.
  static AppVersion? tryParse(String raw) {
    var value = raw.trim();
    if (value.isEmpty) {
      return null;
    }

    if (value.startsWith('android-')) {
      value = value.substring('android-'.length);
    }
    if (value.startsWith('v') || value.startsWith('V')) {
      value = value.substring(1);
    }

    final plusIndex = value.indexOf('+');
    if (plusIndex != -1) {
      value = value.substring(0, plusIndex);
    }
    final dashIndex = value.indexOf('-');
    if (dashIndex != -1) {
      value = value.substring(0, dashIndex);
    }

    final parts = value.split('.');
    if (parts.length < 2 || parts.length > 3) {
      return null;
    }
    for (final part in parts) {
      if (part.isEmpty || !_digitsOnly.hasMatch(part)) {
        return null;
      }
    }

    final parsedMajor = int.tryParse(parts[0]);
    final parsedMinor = int.tryParse(parts[1]);
    final parsedPatch = parts.length == 3 ? int.tryParse(parts[2]) : 0;
    if (parsedMajor == null || parsedMinor == null || parsedPatch == null) {
      return null;
    }
    return AppVersion(parsedMajor, parsedMinor, parsedPatch);
  }

  @override
  int compareTo(AppVersion other) {
    if (major != other.major) {
      return major.compareTo(other.major);
    }
    if (minor != other.minor) {
      return minor.compareTo(other.minor);
    }
    return patch.compareTo(other.patch);
  }

  @override
  bool operator ==(Object other) {
    return other is AppVersion &&
        other.major == major &&
        other.minor == minor &&
        other.patch == patch;
  }

  @override
  int get hashCode => Object.hash(major, minor, patch);

  @override
  String toString() => display;
}
