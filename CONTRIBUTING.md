# Contributing to Gannet

Thanks for taking the time to improve Gannet. This project is a Windows download
manager written in C#/.NET 8, with a JavaScript browser connector and a Flutter
Android app. Contributions of bug reports, tests, documentation and code are
welcome.

By participating you agree to the [Code of Conduct](CODE_OF_CONDUCT.md). Report
security problems privately as described in [SECURITY.md](SECURITY.md).

## Before you start

- Search existing issues and pull requests first.
- Use the issue forms (bug report, crash report, feature request) when opening an issue — they ask for the version, Windows build and steps needed to reproduce.
- Open an issue before a large change, a new dependency, a protocol change or a
  storage-format change, so the design can be agreed before implementation.
- Keep a pull request focused. Refactors and behaviour changes are easier to
  review separately.
- Do not include generated output, local databases, logs, signing keys,
  screenshots containing personal data, or third-party binaries.

## Development setup

Requirements:

- Windows 10 build 19041+ or Windows 11, x64
- .NET 8 SDK (8.0.x)
- PowerShell 7 (`pwsh`)
- Node.js 22+ for the browser-extension tests (CI uses Node 22)
- Optional: Flutter 3.41+ and the Android SDK for `android-app/`
- Optional: LLVM `clang`/`lld-link` and the Windows SDK for the installer

Build and test:

```powershell
dotnet restore .\Gannet.sln
dotnet build .\Gannet.sln -c Release --no-restore
dotnet test .\Gannet.sln -c Release --no-build --no-restore -m:1
node --test "extension/*.test.mjs"
```

The full .NET suite is long and is run sequentially (`-m:1`) because several
tests use loopback servers, named pipes and local files. Run the relevant
project while iterating, then the full suite before opening a pull request.

More detail, including the extension and installer loops, is in
[docs/DEVELOPING.md](docs/DEVELOPING.md).

## Coding guidelines

- Keep `Gannet.Core` free of WPF and `System.Windows` references. CI enforces
  this isolation.
- Keep builds warning-free; CI builds with `-warnaserror`.
- Prefer small, pure policy classes for new rules and evaluate them with unit
  tests, following the existing `Gannet.Core` patterns.
- Do not add a new external service, telemetry channel or network call at
  startup. Gannet is local-first.
- Do not use string-built shell command lines for engines; use the existing
  structured argument builders and loopback RPC.
- For UI strings, add the key to every catalog in `local/` (`en`, `es`, `de`,
  `fr`, `ru`). Do not hardcode user-facing English in XAML.
- For the browser connector, stay within MV3 constraints, keep the shared
  Chromium/Firefox sources in `extension/`, and add tests under
  `extension/*.test.mjs`.
- For Android, keep changes in `android-app/`, run `flutter analyze` and
  `flutter test`, and keep the existing `com.gannet.downloader` package identifier
  unless a migration is designed and verified.

## Tests

- New behaviour needs a test. Bug fixes need a regression test where practical.
- Tests must be deterministic and must not depend on the public internet. Use
  `Gannet.Harness` and the loopback fixtures already in the test projects.
- Do not weaken or delete an existing assertion to make a change pass. If a test
  is genuinely obsolete, explain why in the pull request.
- If you run only part of the suite, say exactly which projects you ran.

## Commit and pull-request style

- Write commit subjects in the imperative mood, for example
  `Add resume guard for changed ETags` or `Fix host framing on partial reads`.
- Keep unrelated changes out of a commit.
- In the pull request, describe the problem, the approach, the user-visible
  effect, and the commands you actually ran with their results.
- Link the issue being fixed.
- Do not force-push over other contributors' work.

## Licensing of contributions

Gannet is distributed under GPL-3.0 (see [LICENSE](LICENSE)). By submitting a
contribution you confirm that you have the right to license it under GPL-3.0 and
that it contains no code you cannot license that way.

If you add or update a third-party component, update
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), record the exact version, and
confirm that its license is compatible with GPL-3.0. Do not add a dependency
with an unknown or proprietary license.

## Reporting bugs

Include:

- Gannet version and Windows build;
- browser and browser version, when the connector is involved;
- whether the build came from a release installer or a local build;
- steps to reproduce, expected and actual behaviour;
- relevant log text with credentials, cookies, URLs containing tokens and
  personal paths redacted.

Use the bug or crash report form in this repository's issue tracker so the details
above are captured consistently. Never attach a private key, a token, a cookie jar
or a database containing personal data.
