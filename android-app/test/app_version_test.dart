import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/core/app_version.dart';

void main() {
  test('constants expose expected 1.0.10+4 app metadata', () {
    expect(appVersionName, '1.0.10');
    expect(appVersionBuild, 4);
    expect(appVersionFull, '1.0.10+4');
    expect(appVersionLabel, 'Version 1.0.10 (4)');
    expect(currentAppVersion, const AppVersion(1, 0, 10));
  });

  test('tryParse accepts supported tags, prefixes, metadata, and 2-part versions', () {
    expect(AppVersion.tryParse('v1.2.3'), const AppVersion(1, 2, 3));
    expect(AppVersion.tryParse('V1.2.3'), const AppVersion(1, 2, 3));
    expect(AppVersion.tryParse(' android-v1.2.3 '), const AppVersion(1, 2, 3));
    expect(AppVersion.tryParse('android-1.2.3'), const AppVersion(1, 2, 3));
    expect(AppVersion.tryParse('1.2.3+5'), const AppVersion(1, 2, 3));
    expect(AppVersion.tryParse('android-v1.2.3-beta.1+5'), const AppVersion(1, 2, 3));
    expect(AppVersion.tryParse('1.2'), const AppVersion(1, 2, 0));
  });

  test('tryParse rejects invalid version strings', () {
    expect(AppVersion.tryParse(''), isNull);
    expect(AppVersion.tryParse('   '), isNull);
    expect(AppVersion.tryParse('v'), isNull);
    expect(AppVersion.tryParse('latest'), isNull);
    expect(AppVersion.tryParse('1'), isNull);
    expect(AppVersion.tryParse('1.x'), isNull);
    expect(AppVersion.tryParse('1.2.3.4'), isNull);
    expect(AppVersion.tryParse('vv1.2.3'), isNull);
    expect(AppVersion.tryParse('1.-2.3'), isNull);
    expect(AppVersion.tryParse('1.+2.3'), isNull);
  });

  test('compareTo orders major, minor, and patch numerically', () {
    const base = AppVersion(1, 2, 3);
    expect(base.compareTo(const AppVersion(1, 2, 3)), 0);
    expect(const AppVersion(1, 2, 4).compareTo(base), greaterThan(0));
    expect(const AppVersion(1, 2, 2).compareTo(base), lessThan(0));
    expect(const AppVersion(1, 3, 0).compareTo(base), greaterThan(0));
    expect(const AppVersion(1, 1, 9).compareTo(base), lessThan(0));
    expect(const AppVersion(2, 0, 0).compareTo(base), greaterThan(0));
    expect(const AppVersion(0, 9, 9).compareTo(base), lessThan(0));
    expect(
      const AppVersion(1, 10, 0).compareTo(const AppVersion(1, 9, 9)),
      greaterThan(0),
    );
  });

  test('equality, hashCode, display, and toString match canonical version', () {
    const a = AppVersion(1, 2, 3);
    const b = AppVersion(1, 2, 3);
    const c = AppVersion(1, 2, 4);

    expect(a, equals(b));
    expect(a.hashCode, equals(b.hashCode));
    expect(a, isNot(equals(c)));
    expect(a.display, '1.2.3');
    expect(a.toString(), '1.2.3');
  });

  test('orders 1.0.9 < 1.0.10 < 1.1.0 numerically', () {
    expect(
      const AppVersion(1, 0, 9).compareTo(const AppVersion(1, 0, 10)),
      lessThan(0),
    );
    expect(
      const AppVersion(1, 0, 10).compareTo(const AppVersion(1, 0, 9)),
      greaterThan(0),
    );
    expect(
      const AppVersion(1, 0, 10).compareTo(const AppVersion(1, 1, 0)),
      lessThan(0),
    );
    expect(
      const AppVersion(1, 1, 0).compareTo(const AppVersion(1, 0, 10)),
      greaterThan(0),
    );
    expect(AppVersion.tryParse('android-v1.0.10'), const AppVersion(1, 0, 10));
  });
}
