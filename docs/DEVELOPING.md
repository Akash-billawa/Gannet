# Developer guide

This guide covers the day-to-day development loop. User-facing installation and
download instructions are in the root [README](../README.md) and
[docs/INSTALL.md](INSTALL.md).

## Repository layout

| Path | Contents |
| --- | --- |
| `src/Gannet.Core` | Engine, policies, stores, protocols and torrent logic |
| `src/Gannet.Shell` | WPF desktop application |
| `src/Gannet.Host` | Native messaging host used by the browser connector |
| `src/Gannet.Harness` | Loopback test servers and crash/resume harness |
| `src/Gannet.Installer` | Per-user installer and rollback engine |
| `src/Gannet.Core.Tests` | Core unit and integration tests |
| `src/Gannet.Installer.Tests` | Installer transaction tests |
| `src/Gannet.Shell.Tests` | Shell wiring and UX tests |
| `extension/` | Shared Chromium/Firefox connector source and Node tests |
| `android-app/` | Flutter Android application |
| `packaging/` | Installer build, runtime provisioning, native launcher |
| `local/` | UI language catalogs |
| `docs/` | Architecture and integration documentation |
| `tools/` | UI verification scripts |
| `scripts/` | Long-running soak launcher |

## Build

### Prerequisites

- Windows 10 build 19041+ or Windows 11, x64
- .NET 10 SDK (10.0.404; see global.json)
- PowerShell 7 (`pwsh`) for the build and packaging scripts
- Node.js 20 or later for the browser-extension tests
- Optional, for `android-app/`: Flutter 3.41+ and an Android SDK
- Optional, for a full installer build: LLVM `clang` and `lld-link`, the Windows
  10/11 SDK (`rc.exe`, `windows.h`), and the third-party tool binaries described
  under [Installer loop](#installer-loop)

Build-time .NET 10 requirement is separate from the runtime that the installer
bundles.

```powershell
dotnet restore .\Gannet.sln
dotnet build .\Gannet.sln -c Release --no-restore
```

Useful variants:

```powershell
dotnet build .\src\Gannet.Core\Gannet.Core.csproj -c Release
dotnet build .\src\Gannet.Shell\Gannet.Shell.csproj -c Release
dotnet build .\src\Gannet.Host\Gannet.Host.csproj -c Release
```

The shell output is under
`src\Gannet.Shell\bin\Release\net10.0-windows10.0.19041.0\`. The shell loads the
bundled UI catalogs from `local\` and the in-app changelog from `CHANGELOG.md`;
both are copied beside the executable by the build. When
`publish_out\aria2c.exe`, `publish_out\yt-dlp.exe` and `publish_out\ffmpeg.exe`
exist, the shell project copies them beside the executable; otherwise the build
still succeeds and those features report the missing tool at runtime.

## Test layout

- **`Gannet.Core.Tests`** — unit tests plus integration tests against loopback
  HTTP, FTP and torrent fixtures. The `Gannet.Harness` project provides the
  servers and child-process crash/resume tools.
- **`Gannet.Installer.Tests`** — installer planning, transaction, rollback and
  locked-file tests. They use temporary directories and do not install into the
  real user profile.
- **`Gannet.Shell.Tests`** — shell wiring, update verification and UX tests.
- **`extension/*.test.mjs`** — Node's built-in test runner, no npm install
  required.

Run everything sequentially:

```powershell
dotnet test .\Gannet.sln -c Release --no-build --no-restore -m:1
node --test "extension/*.test.mjs"
```

Several tests bind loopback ports or create named pipes, so parallel runs can
collide. `-m:1` is deliberate. Run the full suite before opening a pull
request.

### Android app tests

```powershell
cd android-app
flutter pub get
flutter analyze
flutter test
```

### Soak tests

Long-running tests are opt-in through environment variables used by
`scripts/run-phase7-overnight-soak.ps1` and are skipped in a normal run:

- `GANNET_RUN_FINAL_SOAK=1`
- `GANNET_SOAK_HOURS`
- `GANNET_CHAOS_KILLS`
- `GANNET_FUZZ_ITERATIONS`
- `GANNET_SOAK_REPORT_PATH`

Do not set these in normal CI runs.

## Running the desktop app

After a Release build, start:

```text
src\Gannet.Shell\bin\Release\net10.0-windows10.0.19041.0\Gannet.Shell.exe
```

State and logs live under `%LOCALAPPDATA%\Gannet`; the crash journal is under
`%LOCALAPPDATA%\Gannet\journal`. Use a disposable Windows profile or back up that
folder before testing destructive download scenarios.

## Browser connector loop

1. Build the host:

   ```powershell
   dotnet build .\src\Gannet.Host\Gannet.Host.csproj -c Release
   ```

2. Load `extension\` as an unpacked extension in a Chromium browser. For
   Firefox, generate the Gecko-shaped build first:

   ```powershell
   pwsh .\extension\build-firefox.ps1
   ```

   `extension-firefox\` is generated output and is not tracked.

3. Register the native host with the extension ID shown by the browser:

   ```powershell
   pwsh .\extension\register-host.ps1 -ExtensionId "<id>" -Browsers Chrome,Edge
   ```

4. For a host-only smoke test, the harness can send a capture request without a
   browser:

   ```powershell
   .\src\Gannet.Harness\bin\Release\net10.0\Gannet.Harness.exe --nm-send "https://example.com/file.zip"
   ```

The host writes its generated manifests under `%LOCALAPPDATA%\Gannet`. The
registration script only touches HKCU, never HKLM.

## Installer loop

```powershell
pwsh .\packaging\build-installer.ps1
```

`packaging\build-installer.ps1` performs a full offline assembly:

1. framework-dependent publish of the shell, host and installer;
2. staging of `aria2c.exe`, `yt-dlp.exe` and `ffmpeg.exe` from `publish_out\`;
3. staging of one private .NET 10 Desktop runtime;
4. native launchers compiled with `clang` and `lld-link`;
5. `payload.zip` appended to the native bootstrap, producing
   `dist\SetupGannet.exe`.

The script requires the Windows SDK (`rc.exe`, `windows.h`), LLVM and the three
tool binaries. Those binaries are third-party downloads and are not tracked in
this repository; see [`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md) and
[`docs/INSTALL.md`](INSTALL.md). It is not part of the default solution build or
CI. Test installer changes with the installer tests first, then with a
disposable user profile.

## Localisation

Catalogs are `local\en.json`, `es.json`, `de.json`, `fr.json` and `ru.json`.
Keys must exist in all five files. The shell copies the catalogs beside the
executable at build time. When adding a string, add the English key first, then
the other locales; a missing key falls back through the loader but should not be
left missing in a pull request.

## Build outputs and hygiene

The repository ignores `bin/`, `obj/`, `dist/`, `publish_out/`, `TestResults/`,
`extension-firefox/`, `docs/evidence/`, local databases, logs and signing keys.
Do not force-add ignored output. Never commit `packaging/gannet-private.pem` or
any `.pfx`, `.p12`, `.pem`, `.snk` or `.key` file.

## Troubleshooting

- **Tests fail only in a full run:** rerun the failing project alone, then rerun
  the suite with `-m:1`. Loopback port and named-pipe collisions are the usual
  cause.
- **Shell cannot find aria2c/ffmpeg/yt-dlp:** stage the binaries in
  `publish_out\` and rebuild, or use the installer build.
- **Browser capture does nothing:** confirm the shell is running, the HKCU
  native-messaging key points at the generated manifest, and the extension ID in
  the manifest matches the loaded extension.
- **Firefox drops the connector after restart:** temporary add-ons are removed
  on restart; reload it from `about:debugging#/runtime/this-firefox` or use a
  signed build.
