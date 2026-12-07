# Gannet Cross-Platform Plan — Linux, macOS, Android, iOS

**Status:** Proposed for owner review  
**Date:** 2026-12-01  
**Scope:** Bring the Gannet download experience to Linux, macOS, Android, and iOS, with adaptive layouts from 320 px phones through ultrawide desktops  
**Current product:** Windows 10/11, WPF, .NET 10, per-user installer, MV3 browser connector, native-messaging host

---

## 0. Executive summary

Gannet should not be rewritten as one UI that runs everywhere. The evidence in this repository and the platform rules point to a **shared product model with two delivery tracks**:

1. **Desktop track (Linux and macOS):** keep the existing C# download engine and add an **Avalonia 12 desktop shell** on **.NET 10 LTS**. This reuses the hardest, most valuable code (segmented downloads, resume journals, queues, scheduler, FTP, grabber, HLS/DASH, proxy, rules) and replaces only Windows-bound services.
2. **Mobile track (Android and iOS):** build **native shells** — Kotlin/Jetpack Compose on Android and Swift/SwiftUI on iOS — around each OS's background transfer APIs, share targets, storage model, notifications, and browser extension support. Mobile is a deliberately narrower product: capture, queue, download, resume, history, and handoff to a desktop Gannet.

This is not a compromise for its own sake. It is the smallest architecture that satisfies the actual constraints:

- Android and iOS do not allow a desktop-style always-running multi-connection downloader. Android requires user-initiated transfer jobs or foreground services with strict time limits; iOS hands background transfers to a system process and does not permit arbitrary long-running app code.
- Chrome on Android still does not run extensions, and Firefox for Android does not expose native messaging to ordinary extensions. Mobile capture must be share-sheet/clipboard/Safari-extension based, not the desktop native-messaging pipe.
- The Apple App Store has a documented licensing conflict with GPLv3. Gannet is GPL-3.0. **iOS is therefore a Phase 5 decision gate, not an automatic deliverable.**
- Linux and macOS can reuse the C# engine, but not the WPF views. Avalonia is the mature .NET choice that covers both desktop targets.

**Recommended sequence:** foundation → Linux → macOS → Android → iOS (conditional) → hardening. A team of two experienced engineers plus part-time design/QA should plan for **10–12 months to public 1.0 on Linux, macOS, and Android**, with iOS adding **3–4 months** after the licensing decision. A solo developer should plan for **18–24 months**.

**Non-negotiable product rules preserved:** free, no telemetry, no license checks, no adware, no cloud dependency, local-first data, and the same download-engine correctness bar (crash-safe resume, hash-verified output).

---

## 1. What exists today (code-grounded inventory)

### 1.1 Projects and size

| Area | Evidence | Portability today |
|---|---|---|
| `Gannet.Core` | 455 C# files, ~571 public types, `net10.0` | Mostly portable, but contains Windows-specific services |
| `Gannet.Shell` | 650 C# files, WPF, `net10.0-windows10.0.19041.0` | Windows-only UI and integrations |
| `Gannet.Host` | .NET 10 console, native-messaging stdio bridge | Protocol portable; pipe implementation is Windows-specific |
| `Gannet.Installer` | WPF, `net10.0-windows` | Windows-only; each platform needs its own installer/package |
| `extension/` | MV3 Chromium extension, Firefox build script | Reusable on desktop browsers; not in Chrome Android |
| Tests | Core 294 files; Shell and Installer test projects | Core tests must be made to run on Linux/macOS CI |

### 1.2 Windows coupling found in Core

These are the concrete blockers to a portable core, not hypothetical concerns:

| File/service | Windows dependency | Replacement direction |
|---|---|---|
| `Engine/PartFileWriter.cs` | `kernel32` sparse-file `DeviceIoControl` on Windows | Keep Windows branch; add `fallocate`/`fcntl` on Linux, `F_PREALLOCATE`/`ftruncate` on macOS behind `IFilePreallocator` |
| `Engine/DashMuxer.cs` | Media Foundation (`mfplat.dll`, `mfreadwrite.dll`) | `IMediaMuxer`: Media Foundation on Windows, FFmpeg on Linux/macOS, AVFoundation/Media3 on mobile |
| `Networking/CaptureIpcProtocol.cs` | `NamedPipeServerStream`, Windows pipe ACLs, `CreateNamedPipeW` | `ICaptureEndpoint`: named pipe on Windows, Unix domain socket with peer-UID check on macOS/Linux |
| `Models/SecretProtector.cs`, `Security/NativeWin32Secrets.cs` | DPAPI / Windows crypto | `ISecretStore`: DPAPI, macOS Keychain, libsecret, Android Keystore, iOS Keychain |
| `Engine/StartupRegistrationService.cs` | HKCU `Run` key | LaunchAgent/`SMAppService` on macOS; XDG autostart on Linux; none on mobile |
| `Engine/SystemProxyReader.cs` | Windows registry proxy settings | macOS SystemConfiguration; Linux environment/GNOME/KDE settings |
| `Schedules/WindowsSystemPowerExecutor.cs` | `powrprof`, shutdown/hibernate APIs | macOS `pmset`/AppleScript; Linux logind/systemctl; mobile unsupported |
| `Security/MotwWriter.cs` | Windows Mark-of-the-Web | macOS quarantine xattr; Linux no equivalent; mobile OS sandbox |
| `Security/ProcessHardening.cs`, `SafeFileGuard.cs` | Windows DLL search order and handle rules | Platform-specific implementations; keep strict path guards in Core |
| `Updates/WindowsAuthenticodeVerifier.cs` | Authenticode | macOS `codesign`/notarization checks; Linux detached signatures/checksums; mobile store signatures |
| `NativeToast/*` | WinRT toasts + AUMID | `INotificationService`: UNUserNotificationCenter, libnotify/DBus, Android NotificationManager, iOS UNUserNotificationCenter |

`PartFileWriter` already guards the sparse call with `OperatingSystem.IsWindows()` and uses `RandomAccess`, so the writer is closer to portable than the raw `DllImport` list suggests. The audit should distinguish **compile blockers** from **runtime-only Windows branches**.

### 1.3 What can be reused almost unchanged

- HTTP/HTTPS segmented download engine and resume journal.
- Queueing, scheduler policy, quota policy, speed limiting, proxy profiles, site logins.
- URL validation, filename sanitization, category taxonomy.
- SQLite persistence and JSON migration patterns.
- QR/download-list transfer payload (`QrTransfer`, `gannet.download-list` v1) — useful as the basis for mobile-to-desktop handoff.
- Browser-extension capture protocol (desktop only).
- Localization catalog and string-key discipline, once RTL is fixed.
- Test fixtures: loopback Range server, crash harness, hash verification.

---

## 2. Goals, non-goals, and product tiers

### 2.1 Goals

1. **Same trust promise on every platform:** free, local-first, no telemetry, no account, no ads.
2. **A credible download manager on Linux and macOS**, not a remote-control client for Windows. It must download, resume, queue, capture from browsers, notify, and survive crashes on its own.
3. **A useful mobile Gannet**, optimized for the mobile job: "send this link/file to Gannet, let it finish reliably, find it later."
4. **All-screen support** as an acceptance criterion: phone, tablet, foldable, laptop, desktop, ultrawide, portrait/landscape, split-screen, 100–300% scaling, keyboard/touch/stylus, screen readers, RTL.
5. **One product identity and data contract**, even where the implementation is native.
6. **No regression on Windows.** Windows remains the reference implementation and must stay green throughout.

### 2.2 Non-goals

- Full IDM feature parity on mobile. FTP/SFTP, site grabber, torrent preview, arbitrary process execution, and OS shutdown scheduling are desktop features.
- Silent takeover of every browser download on mobile. The OS does not expose that capability.
- Background clipboard monitoring on Android 10+ or iOS. Those platforms restrict it; use share targets and explicit paste.
- Running downloaded executables on iOS, or bundling `yt-dlp`/`aria2c`/FFmpeg executables there.
- Mac App Store distribution. Native messaging and GPL constraints make direct notarized distribution the target.
- Cloud sync or a Gannet account. Cross-device handoff is local-network/QR based.
- A Windows UI rewrite in this program. WPF remains until Avalonia desktop reaches parity and the owner explicitly approves convergence.

### 2.3 Product tiers

**Tier A — every platform**
Manual URL add; capture via share/paste/clipboard where allowed; download queue; pause/resume/cancel; crash-recovery; categories/history; notifications; settings; export/import; localization; adaptive UI; accessibility.

**Tier B — desktop only**
Browser takeover via native messaging; tray/menu bar; multi-connection segmentation (default up to 32); HLS/DASH muxing; FTP/SFTP; site grabber; torrent metadata preview; scheduler with sleep/shutdown; autostart; arbitrary filesystem destinations; bundled helper tools.

**Tier C — platform-specific**
macOS: Safari web extension, menu-bar extra, login item, quarantine integration.  
Linux: XDG autostart, AppImage/deb/rpm, Wayland/X11.  
Android: share target, user-initiated transfer jobs, SAF, notification actions.  
iOS: Share Extension, Safari web extension, Files integration, background URLSession.

---

## 3. Platform capability matrix

Legend: **✅** full; **◐** limited/conditional; **—** not supported.

| Capability | Windows (today) | Linux | macOS | Android | iOS |
|---|---|---|---|---|---|
| Manual URL add | ✅ | ✅ | ✅ | ✅ | ✅ |
| Share target / paste capture | ✅ drop/clipboard | ✅ drop/clipboard | ✅ drop/clipboard | ✅ share/paste | ✅ share/paste |
| Browser takeover (silent) | ✅ Chromium/Firefox | ✅ Chromium/Firefox | ✅ Chromium/Firefox | — | — |
| Browser explicit "Download with Gannet" | ✅ | ✅ | ✅ + Safari | — | ◐ Safari extension |
| Queue/history | ✅ | ✅ | ✅ | ✅ | ✅ |
| Pause/resume/crash recovery | ✅ | ✅ | ✅ | ✅ | ◐ system-managed |
| Multi-connection segments | ✅ up to 32 | ✅ up to 32 | ✅ up to 32 | ◐ foreground, 1–8 | — (single system transfer) |
| Background/ screen-off | ✅ | ✅ | ✅ | ◐ UIDT / foreground service | ◐ background URLSession |
| HLS/DASH mux | ✅ Media Foundation | ✅ FFmpeg | ✅ FFmpeg | ◐ Media3 | ◐ AVFoundation |
| FTP/SFTP | ✅ | ✅ | ✅ | — | — |
| Site grabber | ✅ | ✅ | ✅ | — | — |
| Torrent metadata preview | ✅ | ✅ | ✅ | — | — |
| Scheduler + power actions | ✅ | ✅ | ✅ | ◐ queue only | ◐ queue only |
| Notification actions | ✅ | ✅ | ✅ | ✅ | ✅ |
| Tray / menu bar | ✅ | ◐ desktop-dependent | ✅ | — | — |
| Autostart | ✅ | ✅ XDG | ✅ login item | — | — |
| Arbitrary save folder | ✅ | ✅ | ✅ | ◐ SAF tree | ◐ app container/Files |
| Update check | ✅ manual + opt-in weekly | ✅ manual + opt-in weekly | ✅ manual + opt-in weekly | store | store |
| RTL / 200% text | ◐ RTL missing | target ✅ | target ✅ | target ✅ | target ✅ |

This matrix is the contract. A platform is not "done" because it compiles; it is done when its rows in the matrix and its acceptance gates pass.

---

## 4. Architecture decision

### 4.1 Options considered

| Option | Desktop Linux | Desktop macOS | Mobile | Core reuse | Assessment |
|---|---|---|---|---|---|
| **Avalonia 12 + .NET 10, native mobile** | ✅ mature | ✅ mature | native | high on desktop | **Chosen** |
| Avalonia for all five targets | ✅ | ✅ | ◐ 12 is new to production mobile | highest | Revisit after desktop; mobile integration risk |
| .NET MAUI | ❌ no Linux | ✅ | ✅ | high | Rejected: no Linux desktop |
| Uno Platform | ◐ Skia Linux, less mature | ✅ | ✅ | high (WinUI XAML) | Viable fallback; heavier and less proven on Linux |
| Flutter | ✅ | ✅ | ✅ | none (full rewrite) | Rejected: would discard the engine and native integrations |
| Qt/C++ | ✅ | ✅ | ✅ | none | Rejected: 2–5× effort, memory-safety cost |
| Electron/Tauri | ✅ | ✅ | ◐ | partial | Rejected: runtime bloat and poor OS integration for a download manager |

### 4.2 Decision

**Use .NET 10 LTS everywhere on the desktop track.** .NET 8 reached end of support on 2026-11-10; .NET 10 is supported to 2028-11-14. The Windows app should move to .NET 10 in Phase 1 as well, so there is one supported runtime and one dependency graph.

**Use Avalonia 12 for the Linux/macOS shell.** It supports Windows, macOS, Linux, iOS, Android, and WebAssembly; desktop macOS is a tier-1 target, Linux uses X11 by default with a native Wayland backend opt-in from 12.1 (experimental). It renders its own controls, so the desktop UI is consistent across distributions and does not depend on GTK/Qt versions.

**Use native mobile shells.** Native is not chosen because C# cannot work on mobile; it is chosen because the product's mobile value comes from OS integration:
- Android: `JobScheduler` user-initiated data transfer jobs, foreground services, SAF, `POST_NOTIFICATIONS`, share intents, `WindowManager` fold posture.
- iOS: background `URLSession`, Share Extension, Safari Web Extension, Files integration, App Store review.

If, after the desktop track ships, the team wants to collapse the mobile UI into Avalonia, that remains an option. Keep `Gannet.Core` free of desktop UI assumptions so the decision can be revisited without another engine rewrite.

### 4.3 Target layout

```
Gannet.sln
  src/
    Gannet.Core/                     net10.0, no platform packages
    Gannet.Platform/                 abstractions, no OS packages
    Gannet.Platform.Windows/         net10.0-windows
    Gannet.Platform.Mac/             net10.0-macos (or net10.0 + native interop)
    Gannet.Platform.Linux/           net10.0
    Gannet.Desktop/                  Avalonia 12, net10.0
    Gannet.Shell/                    existing WPF, net10.0-windows (unchanged product)
    Gannet.Host/                     net10.0 console, cross-platform publish
    Gannet.Installer/                Windows installer (unchanged)
  mobile/
    android/                         Kotlin 2.x, Compose, Gradle
    ios/                             Swift 6, SwiftUI, XcodeGen/Tuist
  shared/
    protocol/                        capture-v1, handoff-v1 JSON schema + vectors
    design/                          tokens -> Avalonia/Compose/SwiftUI
  packaging/
    linux/                           AppImage, deb, rpm recipes
    macos/                           .app, entitlements, notarization scripts
```

Windows keeps `Gannet.Shell`; it does **not** switch to Avalonia in this plan. The shared Core and Platform assemblies must keep the Windows build green at every step.

---

## 5. Shared core and platform abstraction

### 5.1 Interfaces to extract

| Interface | Responsibility | Windows | macOS | Linux | Android/iOS |
|---|---|---|---|---|---|
| `IAppPaths` | downloads, data, cache, logs, temp | `%LOCALAPPDATA%` | `~/Library/Application Support`, `~/Library/Logs` | XDG dirs | app sandbox |
| `ISecretStore` | proxy/site passwords, tokens | DPAPI | Keychain | libsecret | Keystore / Keychain |
| `ICaptureEndpoint` | URL handoff from host/extension | named pipe + ACL | Unix socket + peer UID | Unix socket + peer UID | in-process/share container |
| `INotificationService` | progress/complete/fail + actions | WinRT toast | UNUserNotificationCenter | libnotify/DBus | NotificationManager / UN |
| `IAutostartService` | launch at login | HKCU Run | `SMAppService` login item | XDG autostart | unsupported |
| `IPowerService` | sleep/shutdown/hibernate after queue | powrprof | `pmset` | logind/systemctl | unsupported |
| `IProxyResolver` | system proxy/PAC | registry | SystemConfiguration | env/GNOME/KDE | platform HTTP client |
| `IFilePreallocator` | sparse/preallocate large parts | `DeviceIoControl` | `F_PREALLOCATE` | `fallocate` | n/a |
| `IMediaMuxer` | HLS/DASH remux | Media Foundation | FFmpeg | FFmpeg | AVFoundation / Media3 |
| `IFileQuarantine` | warn on untrusted downloads | MOTW | quarantine xattr | no-op | OS sandbox |
| `IToolProvider` | locate bundled helper binaries | `.exe` beside app | per-arch binaries in bundle | per-arch binaries | none |
| `IUpdateTrust` | verify update artifacts | Authenticode | codesign/notary | checksums/signature | store |
| `IClipboardReader` | URL clipboard capture | polling allowed | polling allowed | polling allowed | foreground only |

Core must reference **only** `Gannet.Platform`; no `DllImport`, registry, WPF, WinRT, or `Microsoft.Win32` types. A CI rule can enforce this: `rg "DllImport|Microsoft.Win32|System.Windows|Windows\." src/Gannet.Core` must return only approved files.

### 5.1.1 `IUpdateTrust` on Linux and macOS

All desktops share the manifest and artifact checksum path: `UpdateVerifier` validates the pinned Ed25519 key, expiry, channel, anti-downgrade rules, exact installer size, and SHA-256 before `UpdateClient` stages the file. `IUpdateTrust` then supplies the platform's publisher/artifact check before the staged installer is launched:

- **macOS:** verify the staged `.app`/`.pkg` with Security.framework (`SecStaticCodeCheckValidity`, `kSecCSCheckAllArchitectures`), require the pinned Developer ID team identifier rather than merely a valid signature, require a valid notarization ticket (stapled, or accepted by Gatekeeper), and assess with `spctl` for the artifact type. A wrong team ID, missing hardened runtime, or failed notarization deletes the staged file and aborts the install.
- **Linux:** recheck the artifact against the signed manifest SHA-256, then verify a detached Ed25519 signature from the pinned release key set over the artifact (or over a `SHA256SUMS` file naming it). For deb/rpm, a distribution package signature is accepted only if its key is pinned; AppImage has no OS-level verification, so the signed manifest plus detached signature is the trust boundary.

Both implementations run after download and again immediately before launch, mirroring the Windows Authenticode recheck, and report every failure as a verification error that blocks installation rather than a dismissible warning.

### 5.2 IPC design

The current named pipe is per-user ACL-protected. The Unix replacement:

- Socket path: `$XDG_RUNTIME_DIR/gannet/capture.sock` on Linux; `~/Library/Application Support/Gannet/capture.sock` on macOS.
- Directory mode `0700`, socket mode `0600`.
- Verify peer credentials: `SO_PEERCRED` on Linux, `LOCAL_PEERCRED` on macOS. Reject any UID other than the current user.
- Keep the exact JSON line protocol and 1 MiB cap used by `Gannet.Host`; do not fork the protocol.
- On macOS, the app is not sandboxed (direct distribution), so the socket is reachable by the host launched by Chrome. If Mac App Store sandboxing were ever attempted, this design would have to change; that is another reason MAS is out of scope.

### 5.3 Native messaging host

`Gannet.Host` becomes a cross-platform `net10.0` publish:

- Linux: `linux-x64`, `linux-arm64`; macOS: `osx-x64`, `osx-arm64`.
- Manifest paths are per browser and per platform:
  - Chrome macOS: `~/Library/Application Support/Google/Chrome/NativeMessagingHosts/com.gannet.host.json`
  - Chrome Linux: `~/.config/google-chrome/NativeMessagingHosts/com.gannet.host.json`
  - Chromium/Edge/Brave have their own directories; Firefox uses `~/.mozilla/native-messaging-hosts/` on Linux and `~/Library/Application Support/Mozilla/NativeMessagingHosts/` on macOS.
- The manifest `path` must be absolute on macOS/Linux. Register it on every app launch so moving the app bundle repairs a stale path.
- Keep `allowed_origins` (Chromium) / `allowed_extensions` (Firefox) generated from the existing extension-id store.

### 5.4 Secrets, logs, and data

- Use OS secret stores on every platform; never write plaintext proxy/site passwords to `settings.json` on new platforms. Migrate Windows DPAPI behind the same interface.
- Logs: `%LOCALAPPDATA%\Gannet\logs`, `~/Library/Logs/Gannet`, `$XDG_STATE_HOME/gannet/logs`, app sandbox on mobile. Rotate and cap; no automatic upload.
- Data schema stays versioned. Keep the existing `downloads.json` compatibility; mobile uses its own local schema with the same export format.

---

## 6. Desktop track — Linux and macOS

### 6.1 UI scope

**MVP (must ship):**
- Main window: sidebar/categories, download list, toolbar, status bar.
- Add URL / File Info dialog with probe, filename, category, destination, connections.
- Pause, resume, cancel, remove (with file choice), open file, open folder.
- Settings: downloads/paths, connections, proxy, categories, language, notifications.
- Queue with max concurrent downloads.
- Tray/menu-bar presence and close-to-tray behavior.
- Native notifications with actions (open file/folder).
- Crash recovery and resume on launch.

**Parity (ship before calling the desktop 1.0):**
- Scheduler (idle/daily + sleep/shutdown where supported).
- FTP/SFTP, site grabber, torrent preview, HLS/DASH remux.
- Proxy profiles and site logins.
- Browser capture: Chrome/Edge/Brave/Firefox native messaging; Safari web extension on macOS.
- CLI flags where meaningful (`--download`, `--start-queue`) without pretending to be IDM.
- Localization + RTL.

**Explicitly Windows-only:** any-app network capture/driver integration, Windows shell extensions, AUMID toast identity, Authenticode/MOTW specifics.

### 6.2 Avalonia implementation notes

- Use Avalonia 12 stable, CommunityToolkit.Mvvm, `Avalonia.Desktop`, Fluent theme as the base, custom tokens for Gannet.
- Reuse Core services directly; create `Gannet.Desktop` view models. Do not try to port WPF XAML mechanically: WPF-specific bindings, `MessageBox`, `OpenFolderDialog`, `DispatcherTimer`, and WinRT interop do not map one-to-one.
- Use `Avalonia.Headless` + XUnit for UI tests and screenshot goldens at breakpoints.
- Native menus: macOS app menu (`About`, `Preferences`, `Services`, `Hide`, `Quit`) via Avalonia's native menu; Linux app menu/desktop actions via `.desktop`.
- Tray: Avalonia `TrayIcon`; on Linux, StatusNotifier/AppIndicator support varies (GNOME needs an extension), so the app must remain fully usable without a tray.
- File pickers: Avalonia StorageProvider; on macOS use native panels where possible; on Linux respect XDG portals.
- Fonts: bundle a UI font only if needed; respect system font scaling and fontconfig.

### 6.3 macOS specifics

- Distribution: Developer ID-signed `.app` in a DMG, **Hardened Runtime enabled**, notarized with `notarytool`, ticket stapled. A Mac with Xcode is required for signing/notarization even though Avalonia can cross-compile.
- Bundle layout: `Gannet.app/Contents/MacOS/Gannet` (apphost), `Gannet.Host`, helper binaries, `Contents/Resources`; sign nested executables individually, then the bundle.
- `Gannet.Host` must be executable inside the bundle. Chrome launching an app-bundle binary is supported, but the manifest path must be absolute; re-register on launch.
- Login item: `SMAppService.mainApp` / login item (macOS 13+); no legacy `LaunchAgent` unless supporting older systems.
- Notifications require a signed bundle and user permission. Provide an in-app fallback status when denied.
- Quarantine: set `com.apple.quarantine` on downloaded files unless the user opts out; do not strip it silently. Gatekeeper behavior should be explained in the UI.
- Apple Silicon and Intel: ship `osx-arm64` and `osx-x64` builds initially. A universal binary is possible but requires careful `lipo`/publish work; do not block the release on it.
- Sleep prevention while downloading: use `IOPMAssertion`/`caffeinate` equivalent behind `IPowerService`; do not prevent display sleep unnecessarily.
- Safari: build a Safari Web Extension target in Xcode with a native `SafariWebExtensionHandler`; it shares the app group/container with the main app. This is separate from Chromium native messaging.

### 6.4 Linux specifics

- Primary packages: **AppImage** (portable), **.deb** (Debian/Ubuntu), **.rpm** (Fedora/openSUSE). Parcel can generate deb/rpm/zip; AppImage needs an AppDir recipe.
- Flatpak/Snap: defer. Browser native messaging from a sandboxed package cannot reliably launch an external host and write browser config; Flatpak portals do not solve native-messaging registration. Document this limitation rather than shipping a broken package.
- Runtime dependencies: X11 (default), Wayland via XWayland; test native Wayland when Avalonia 12.1's backend is enabled. Audio/notification/DBus may be absent in minimal environments; degrade gracefully.
- Autostart: write `~/.config/autostart/gannet.desktop` only when the user enables it; remove on uninstall.
- Default paths: `XDG_DOWNLOAD_DIR` (fallback `~/Downloads`), `$XDG_DATA_HOME/gannet`, `$XDG_CACHE_HOME/gannet`, `$XDG_STATE_HOME/gannet`.
- Browser registration: per-user browser config directories; detect installed browsers; never overwrite another app's manifest.
- Packaging must include the correct `Gannet.Host` binary and helper tools per architecture; AppImage must not rely on host .NET.
- Uninstall: remove autostart entry, browser manifests it owns, desktop file, and app files; preserve user downloads/data.

### 6.5 Desktop acceptance gates

A Linux/macOS build is releasable only when:

1. Fresh install launches without a terminal or missing runtime.
2. A 1 GiB loopback download completes with matching SHA-256.
3. Kill the process at ≥70%; relaunch resumes and hash-matches.
4. Chrome/Edge/Firefox capture opens File Info and completes a real download (macOS Safari too).
5. Notification appears and its Open File/Open Folder action works.
6. Autostart toggle survives logout/login (macOS login item, Linux XDG).
7. Sleep prevention works during a download and is released afterward.
8. App works at 100%, 150%, 200% scaling and at 800×600, 1280×720, 1920×1080, 3840×2160.
9. macOS: `spctl -a -vv` accepts the notarized app; no Gatekeeper bypass instructions.
10. Uninstall preserves user data and leaves no owned autostart/browser entries.
11. Opt-in weekly update check: off by default and no scheduled request while off; when on and due, exactly one signed-manifest request per 7 days (using the time seam); manual **Check Now** still works with the schedule off; Settings and the Updates page agree after either is toggled.
12. Update trust: a tampered manifest (bad Ed25519 signature, expired, wrong channel, downgrade) and a tampered installer (wrong size/SHA-256, wrong macOS Team ID or notarization, missing Linux detached signature) are rejected before launch with no staged installer left behind.

---

## 7. Android track

### 7.1 Product shape

Android Gannet is a **capture-and-queue downloader**, not a desktop clone:

- Share a link from Chrome/Firefox/any app to Gannet.
- Paste a URL or scan a QR download list.
- Probe filename/size, choose folder (SAF) or default Downloads.
- Queue, pause/resume/cancel, retry.
- Background download with a visible notification; survives screen-off and process death.
- History and open/share actions.
- Optional handoff to desktop Gannet over LAN/QR.

### 7.2 Stack

- Kotlin 2.x, Jetpack Compose, Material 3 Adaptive, Navigation Compose.
- `OkHttp` for HTTP(S), Range requests, and probes; no C# engine on Android in v1.
- `Room` for history/queue; `DataStore` for settings.
- `WorkManager` for retries/metadata; **user-initiated data transfer jobs** (`JobScheduler` + `setUserInitiated`) for long user-started downloads on Android 14+; foreground `dataSync` service as fallback with a clear notification.
- `WindowManager` for window size classes and fold posture.
- Media3/ExoPlayer for preview; Media3 Transformer optional for muxing. No FFmpeg executable.

### 7.3 Capture

- `ACTION_SEND` with `text/plain` and `text/*` for shared links.
- `ACTION_VIEW` for `http`/`https` links where the user chooses Gannet.
- Explicit paste; clipboard read only while visible.
- Do **not** promise background clipboard monitoring: Android 10+ restricts clipboard access to the foreground/default IME.
- Do **not** ship a Chrome extension strategy: Chrome Android does not support extensions. Firefox Android supports add-ons but not native messaging for ordinary extensions; a local HTTP bridge is a security risk and is out of scope.
- If a browser exposes "share", Gannet appears there. That is the supported mobile capture path.

### 7.4 Background and storage rules

- Android 13+: request `POST_NOTIFICATIONS` in context; foreground services still require a notification.
- Android 14+: declare `dataSync` foreground service type and `FOREGROUND_SERVICE_DATA_SYNC`; `dataSync` has a 6-hour/24-hour budget on Android 15+, so long transfers must handle timeout and reschedule.
- Prefer **user-initiated data transfer jobs** for downloads the user explicitly started; they are designed for long, visible transfers and are exempt from ordinary job quotas.
- Do not start a `dataSync` foreground service from `BOOT_COMPLETED` on Android 15+; do not promise resume-after-reboot.
- Storage: use app-specific storage for partials; publish completed files through `MediaStore.Downloads` or a user-selected SAF tree with persisted URI permission. Avoid `MANAGE_EXTERNAL_STORAGE`; Play policy restricts it and it is unnecessary for a download manager.
- Handle scoped storage: no raw `/sdcard` paths, no arbitrary writes outside granted trees.
- Save to Downloads requires no broad permission; custom folders require the SAF picker.

### 7.5 UI and platform integration

- Bottom navigation on compact; navigation rail on medium/expanded; list/detail two-pane on tablets and unfolded foldables.
- Notification actions: Pause/Resume, Cancel, Open; progress updates throttled to avoid battery drain.
- Foreground service notification must be honest: "Downloading 1 of 3" and a Stop action.
- Share sheet receives links; if the URL is unsupported, explain and offer paste.
- Open completed file via `FileProvider` + `ACTION_VIEW`; share via `ACTION_SEND`.
- No autostart; no shutdown/sleep; no FTP/grabber/torrent.
- Respect Data Saver: warn/queue on metered networks if the user opts in.

### 7.6 Play policy and release

- Target the current Play API level (API 36 in late 2026; verify at build time), minSdk 26 or 28 depending on supported library versions.
- Declare foreground service types and `POST_NOTIFICATIONS`; complete the Play Data Safety form; privacy policy states no telemetry.
- Provide GPL corresponding source for the shipped build and third-party notices.
- Do not use `MANAGE_EXTERNAL_STORAGE`; explain SAF in onboarding.
- Test on Android 11, 13, 14, 15, 16; Pixel, Samsung, a foldable, and a low-RAM device.

### 7.7 Android acceptance gates

1. Share a URL from Chrome → Gannet opens with probe → download completes.
2. Screen off, app backgrounded: transfer continues with notification; no ANR.
3. Kill the process; relaunch and resume without corruption.
4. Save to Downloads (no permission) and to a SAF folder (persisted permission).
5. Rotate/fold/split-screen: no lost state; compact/medium/expanded layouts correct.
6. TalkBack reaches every action; 200% font; dark theme.
7. Notification Pause/Resume/Open actions work.
8. 6-hour/24-hour dataSync timeout and UIDT fallback are handled without silently failing.

---

## 8. iOS track (conditional)

### 8.1 Licensing gate — read this first

Gannet is GPL-3.0. The Free Software Foundation's long-standing position is that Apple's App Store terms impose restrictions beyond GPLv3 §10 ("no further restrictions"); GNU Go was removed in 2010 and VLC in 2011, returning only after relicensing. Current App Store terms still restrict transfer, redistribution, and installation, and iOS code signing does not provide the GPLv3 §6 "Installation Information" for modified builds.

**Therefore iOS App Store distribution is a release gate, not a scheduling detail.** Options for the owner:

1. **Dual-license the iOS client** under a permissive license, possible only if the owner holds all copyrights (or has contributor agreements). This does not by itself cure Apple's terms, but it removes the GPL conflict for the client.
2. **Grant a GPLv3 §7 additional permission** for App Store distribution. This may still fail the §6 installation-information issue; legal review is required.
3. **Build a clean-room, protocol-compatible iOS client** that contains no GPL code and talks to Gannet via documented JSON. It would not share `Gannet.Core`; it is a separate product with a shared file format.
4. **Do not ship on the App Store.** Offer source/Xcode build instructions only, or target EU alternative distribution where legally available. This has limited reach.
5. **Relicense the core** to LGPL/MPL before accepting contributions, if that aligns with the project's goals. This is a community decision, not a technical one.

Do not start iOS implementation beyond a disposable prototype until this is decided. Android and desktop are not blocked by this gate.

### 8.2 Product shape

iOS Gannet is a **share-sheet downloader with a Safari extension**:

- Share a URL from Safari/other apps to Gannet.
- Paste or scan a QR download list.
- Download in the background via `URLSession` (system-managed), with progress in the app and notifications.
- Keep files in the app container, expose via Files, export/share.
- Optional Safari Web Extension action: "Download with Gannet" for the current page/link.
- History, queue, settings, handoff to desktop.

### 8.3 Stack and integration

- Swift 6, SwiftUI, Swift Concurrency.
- `URLSessionConfiguration.background(withIdentifier:)` with one shared background session; `sessionSendsLaunchEvents = true`; handle `handleEventsForBackgroundURLSession`. Background transfers are performed by a system process and continue while the app is suspended.
- Important limits: background sessions support HTTP/HTTPS only, always follow redirects, and do not use app-defined protocol handlers. Do not rely on multi-connection segmentation; treat each item as one system transfer.
- Share Extension: `NSExtensionActivationRule` for URLs/text; pass data through an App Group container to the main app. The extension can start a background URLSession but must be fast and memory-light.
- Safari Web Extension: Xcode target; MV3 with a **nonpersistent** background page; native messages go to `SafariWebExtensionHandler` in the containing app, not a stdio host. It can offer an explicit action/context menu; silent takeover of Safari downloads is not guaranteed.
- Files: `UIFileSharingEnabled` and `LSSupportsOpeningDocumentsInPlace`; completed files visible in Files. Use a document browser/UTType-aware UI for imports.
- Notifications: `UNUserNotificationCenter`; ask in context; actions for Open/Share.
- Background limits: iOS schedules transfers; the user force-quitting the app stops background sessions. No autostart, no sleep/shutdown, no arbitrary process execution.
- Media: AVFoundation/AVAssetExportSession for HLS/DASH where supported; no FFmpeg binary, no `yt-dlp`.
- App Store review: ensure Files integration (guideline 2.5.15), extension rules (4.4), no downloaded executable code, clear copyright/terms, and a privacy policy.

### 8.4 UI and platform integration

- Compact: tab bar (Downloads, Capture, History, Settings), single-pane detail, sheets.
- Regular/iPad: sidebar + list/detail; support Split View, Slide Over, Stage Manager, external keyboard.
- Safe areas: Dynamic Island/notch, home indicator, rounded corners.
- Share extension UI: confirm title/filename/folder and Start; no mini-download-manager.
- Use `UTType` and Quick Look for previews; open-in-place for supported documents.
- VoiceOver, Dynamic Type up to accessibility sizes, Reduce Motion, high contrast.

### 8.5 iOS acceptance gates

1. Share a URL from Safari → Gannet → background download completes while app is suspended/locked.
2. Relaunch after system termination: background session events reconcile state.
3. Files app shows completed downloads; share/export works.
4. Safari extension action reaches the app via `SafariWebExtensionHandler`.
5. iPad Split View/Stage Manager: layout adapts; no clipped controls.
6. VoiceOver and 200% Dynamic Type pass.
7. App Store review dry run passes after the licensing decision.

---

## 9. All-screen support

"All screen" is an acceptance requirement across five form factors and every window state, not a single responsive pass.

### 9.1 Breakpoints

Use Material 3 window size classes as the common vocabulary; map them to Avalonia, Compose, and SwiftUI.

| Class | Width | Typical context | Layout |
|---|---|---|---|
| Compact | < 600 dp | phone portrait, narrow desktop window | single pane; bottom nav/tab bar; FAB; full-screen detail; 16 dp margins |
| Medium | 600–839 dp | tablet portrait, unfolded foldable portrait | nav rail; list + detail (40/60); 24 dp margins |
| Expanded | 840–1199 dp | tablet landscape, small laptop | persistent nav + list + inspector; 24 dp |
| Large | 1200–1599 dp | laptop/desktop | three panes; 32 dp; resizable columns |
| Extra-large | ≥ 1600 dp | desktop/ultrawide | max content width; optional secondary inspector; avoid stretched rows |

Height classes matter too: a phone in landscape (compact height) should not force a two-pane layout just because width is medium. Use width **and** height.

### 9.2 Per-platform layout rules

- **Avalonia desktop:** min window 480×600 (compact internal layout at <600); grid collapses to cards below 720; detail inspector becomes an overlay below 1000; sidebar collapses below 900. Support tiling WMs and arbitrary aspect ratios.
- **Android:** `WindowSizeClass.compute`; fold posture via `WindowManager` (tabletop = content above/below hinge; book = two panes). Handle freeform/DeX.
- **iOS:** horizontal/vertical size classes, not device idiom. Compact width = tab bar + stack; regular width = sidebar + detail. Support iPad multitasking sizes (1/3, 1/2, 2/3, Slide Over).
- **macOS:** resizable window, full-screen, Stage Manager; native toolbar/sidebar behavior; menu bar commands for common actions.
- **Linux:** X11/Wayland, tiling; no assumptions about decorations; test GNOME and KDE at 100–200%.

### 9.3 Input and accessibility

- Touch targets: 44×44 pt iOS, 48×48 dp Android, 32×32 px minimum desktop with pointer; 8 px spacing.
- Hover, focus, pressed, selected, disabled states for pointer; visible focus ring for keyboard; logical tab order; Escape/Enter conventions.
- Keyboard shortcuts on desktop; external keyboard on iPad; no keyboard-only traps.
- Screen readers: Narrator (Windows), VoiceOver (macOS/iOS), TalkBack (Android), Orca (Linux). Test names, roles, values, and live-region progress.
- Text scaling: 200% without loss of function; no fixed-height text containers; truncate with accessible full label.
- Contrast: WCAG 2.2 AA (4.5:1 normal text, 3:1 large text/UI); never color-only status.
- Motion: respect Reduce Motion; progress animations optional.
- RTL: fix the existing hardcoded `FlowDirection.LeftToRight`; mirror layout, not icons that imply direction; test Arabic and Hebrew. Add RTL to the existing five locales before claiming all-screen support.

### 9.4 Screen and device test matrix

| Platform | Required coverage |
|---|---|
| Android | 320×568 phone, 360×800, 412×915, 600×960 tablet, 840×1280 tablet, unfolded foldable, landscape, split-screen, DeX/freeform |
| iOS | iPhone SE (small), iPhone 16/17 (notch/Dynamic Island), Pro Max, iPad mini, iPad Air 11", iPad Pro 13", Split View 1/3–2/3, Slide Over, Stage Manager |
| macOS | 13" MacBook Air (default + 200% scaled), 16" MacBook Pro, external 4K at 100/150/200%, Stage Manager |
| Linux | 1366×768, 1920×1080, 2560×1440, ultrawide 3440×1440, 4K; GNOME/KDE; X11 and Wayland; 100/125/150/200% |
| Desktop windows | 480×600, 600×800, 840×600, 1200×800, maximized, half-screen tiled |

### 9.5 Performance budgets (targets to measure, not claims)

- Cold start: desktop < 1.5 s; mobile < 2 s on mid-range hardware.
- Idle RAM: desktop < 150 MB; mobile < 80 MB.
- 10,000-row history scroll: 60 fps, no jank > 16 ms.
- No network or disk I/O on the UI thread; progress updates coalesced to ≤ 4 Hz.
- Download throughput within 5% of the existing Windows engine on the same network.
- Battery: no wake locks when idle; foreground service stops when queue empties.

---

## 10. Shared protocol and cross-device continuity

### 10.1 Shared contracts

- `capture-v1`: URL, referrer, filename hint, content type, origin; no cookies by default. Reuse `Gannet.Core` models where possible.
- `handoff-v1`: a versioned download list (reuse `QrTransfer`'s `gannet.download-list` v1) for "send to desktop".
- `settings-export-v1`: portable settings without secrets; secrets never export.
- JSON Schema plus golden vectors in `shared/protocol`; all platforms run the same validation tests.

### 10.2 Local handoff

- Desktop shows a QR containing a one-time token, local address, port, and certificate fingerprint.
- Mobile scans, verifies the fingerprint, and POSTs the download list over ephemeral TLS on the LAN.
- No cloud relay, no account. Token expires after one use/short TTL.
- If LAN discovery is blocked, fall back to exporting a file/QR payload the user can move manually.
- Do not send cookies/passwords by default; make sensitive fields explicit and off.

### 10.3 No sync by default

History and settings remain local. Optional export/import is user-initiated. This preserves the no-telemetry promise and avoids building an account system.

---

## 11. Security, privacy, and licensing

### 11.1 Threat model additions

- Malicious local process connecting to the capture socket → peer UID check, restrictive permissions, strict URL validation.
- Malicious web page invoking the extension → keep `allowed_origins`, validate sender, never accept `file:`/`javascript:`/`data:` targets.
- Path traversal/symlink attacks on downloaded filenames → keep `SafeFileGuard` semantics on every platform; sanitize per-OS reserved names, Unicode normalization, max path.
- Dangerous file types → warn before opening executables; macOS quarantine; Android/iOS cannot execute downloads.
- Proxy/site credentials → OS secret store, never logs, never QR export by default.
- Update artifacts → signed/notarized on macOS, checksums/signatures on Linux, store signatures on mobile.
- Extension least privilege → review broad `http://*/*` host permissions; Safari/App Store review is stricter.

### 11.2 GPL and bundled tools

- Gannet code: GPL-3.0; publish corresponding source for every binary release.
- FFmpeg: use an LGPL-compatible build where possible; ship license notices and source offer. Do not bundle GPL-incompatible codecs.
- `yt-dlp` (Unlicense) and `aria2` (GPLv2) are separate executables on desktop; keep them separate, provide notices, and never link them into the app.
- Mobile: no bundled executables; use OS media frameworks. This avoids App Store executable-code rules and license complexity.
- Android: provide source and notices; complete Play policy requirements.
- iOS: do not proceed without the licensing decision in §8.1.

### 11.3 Store and signing accounts

- Apple Developer Program (macOS Developer ID + notarization; iOS only if gate passes).
- Google Play Console account; Android keystore with offline backup.
- Linux: no store account required for AppImage/deb/rpm; optional Flathub later.
- Windows: existing code-signing path unchanged.

---

## 12. Delivery plan

Estimates assume **two experienced engineers** (one desktop/C#, one mobile) plus part-time design/QA. They are calendar ranges, not promises; add 25% buffer for platform/store surprises.

### Phase 0 — Decisions and guardrails (2–3 weeks)

**Work**
- Resolve the iOS licensing gate (§8.1) and distribution strategy.
- Approve the capability matrix and desktop/mobile scope.
- Choose minimum OS versions: Linux glibc baseline, macOS 13+, Android 26+, iOS 17+ (provisional).
- Create ADRs: Avalonia, native mobile, .NET 10, IPC, secrets, packaging.
- Set up Apple/Google accounts and signing custody.
- Define "no telemetry" CI checks and privacy policy.

**Exit:** signed decisions; no engineering blocked except iOS.

### Phase 1 — Portable core and .NET 10 (8–10 weeks)

**Work**
- Move Windows-specific services out of `Gannet.Core` behind `Gannet.Platform`.
- Add `IAppPaths`, `ISecretStore`, `ICaptureEndpoint`, `INotificationService`, `IAutostartService`, `IPowerService`, `IProxyResolver`, `IFilePreallocator`, `IMediaMuxer`, `IFileQuarantine`, `IToolProvider`, `IUpdateTrust`.
- Upgrade Windows, Host, Core, tests to .NET 10; keep WPF/WinRT working.
- Implement macOS/Linux path, secret, socket, notification, autostart, proxy, power, quarantine services.
- Make Core tests run on Linux/macOS; add CI matrix.
- Publish cross-platform `Gannet.Host`; verify protocol against the existing extension.

**Exit criteria**
- `dotnet test Gannet.Core.Tests` passes on Windows, Linux, macOS.
- `Gannet.Host` speaks native messaging on macOS/Linux and reaches a test socket.
- No unapproved `DllImport`/registry/WPF references in Core.
- Windows installer and toast smoke still pass.

### Phase 2 — Desktop MVP: Linux, then macOS (12–14 weeks)

**Work**
- Avalonia shell: design tokens, navigation, download list, detail, add URL, File Info, settings, queue.
- Platform integration: notifications, tray/menu bar, autostart, file pickers, open file/folder.
- Browser native messaging for Chrome/Edge/Brave/Firefox; register/repair manifests.
- Packaging: AppImage + deb/rpm; macOS `.app` + DMG; signing/notarization pipeline.
- Crash/resume, single-instance, CLI entry.

**Sequencing:** Linux MVP first (no notarization gate), then macOS reuse. macOS Safari extension can follow in Phase 3.

**Exit criteria:** §6.5 gates 1–8; Linux public beta; macOS notarized beta.

### Phase 3 — Desktop parity and polish (10–12 weeks)

**Work**
- HLS/DASH via FFmpeg; FTP/SFTP; grabber; torrent preview; scheduler/power; proxy/login parity.
- Safari web extension for macOS.
- RTL, localization expansion, accessibility, high-DPI and ultrawide polish.
- Performance profiling (startup, memory, 10k rows, throughput).
- Opt-in weekly update checks on Linux/macOS, reusing the Core `UpdateClient`/`UpdateVerifier` signed-manifest path (default-off, 7-day policy in `update_state.json`); manual checks and release notes/changelog on all platforms, with installer trust through `IUpdateTrust` (macOS codesign/notary, Linux checksums/signatures; §5.1.1).

**Exit criteria:** desktop feature matrix complete; §6.5 gates 1–12; macOS notarization + Safari capture; accessibility audit; public 1.0 for Linux/macOS.

### Phase 4 — Android (10–12 weeks)

**Work**
- Compose app: capture, queue, history, settings, adaptive layouts.
- OkHttp engine with Range resume; Room/DataStore.
- UIDT/foreground service, notifications, boot/timeout behavior.
- SAF and MediaStore storage; FileProvider open/share.
- LAN/QR handoff to desktop.
- Play listing, privacy policy, GPL source offer, beta track.

**Exit criteria:** §7.7 gates; internal/closed beta on phones, tablet, foldable.

### Phase 5 — iOS, conditional (10–12 weeks after gate)

**Work**
- Resolve licensing; choose distribution path.
- SwiftUI app, background URLSession, Share Extension, Safari Web Extension, Files integration.
- Adaptive iPad layouts, VoiceOver, Dynamic Type.
- App Store review dry run; privacy labels; GPL notices if applicable.

**Exit criteria:** §8.5 gates; App Store approval or documented alternative distribution.

### Phase 6 — Hardening and 1.0 (6–8 weeks)

**Work**
- Full screen/device matrix, accessibility audits, RTL, 200% text.
- Soak tests (24–72 h), crash/resume, network flapping, proxy, IPv6, captive portal.
- Security review: IPC, path handling, secrets, extension permissions, update trust.
- Release engineering: reproducible builds, SBOM, checksums, signing, rollback plan.
- Docs: install, recovery, browser integration, mobile limitations.

**Exit:** all platform gates; release checklist signed.

### 12.1 Timeline summary

| Track | Duration | Dependency |
|---|---|---|
| Phase 0 | 2–3 weeks | owner decisions |
| Phase 1 | 8–10 weeks | Phase 0 |
| Phase 2 Linux | 6–7 weeks | Phase 1 |
| Phase 2 macOS | 6–7 weeks | Phase 1; can overlap Linux |
| Phase 3 desktop parity | 10–12 weeks | Phase 2 |
| Phase 4 Android | 10–12 weeks | Phase 1 protocol; can start after Phase 1 |
| Phase 5 iOS | 10–12 weeks | licensing gate; after Phase 4 |
| Phase 6 | 6–8 weeks | all tracks |

With two streams (desktop + mobile), **10–12 months** to Linux/macOS/Android 1.0 is realistic; iOS adds 3–4 months after the gate. Solo: 18–24 months.

---

## 13. Testing and CI/CD

### 13.1 Test pyramid

- **Unit:** Core policy/engine tests on all three desktop OSes; shared protocol vectors on all five platforms.
- **Integration:** loopback HTTP/1.1 and h2 servers, Range/no-Range, flaky server, crash-kill harness, 1 GiB hash checks, proxy/SOCKS, FTP fixtures.
- **UI:** Avalonia.Headless + screenshot goldens at 5 breakpoints; Compose screenshot tests; SwiftUI previews/XCUITest; accessibility tree assertions.
- **End-to-end:** native messaging from real Chrome/Edge/Firefox; Safari extension; Android share sheet; iOS share extension; background/kill/relaunch.
- **Soak:** 24–72 h queue, scheduler, repeated pause/resume, disk-full, network change.
- **Security:** path traversal fuzz, malformed IPC, oversized native messages, extension origin checks, notarization verification.

### 13.2 Device/OS matrix

- Linux: Ubuntu 22.04/24.04, Fedora current, Arch; X11 + Wayland; GNOME/KDE.
- macOS: 13, 14, 15, 26; Apple Silicon + Intel.
- Windows: Windows 10 22H2, Windows 11 24H2+ (regression only).
- Android: API 26, 31, 34, 35, 36; Pixel, Samsung, foldable, low-RAM.
- iOS: 17, 18, 26; iPhone SE, Pro, Pro Max, iPad.

### 13.3 CI/CD

- GitHub Actions matrix: `windows-latest`, `macos-14`/`macos-15`, `ubuntu-22.04`/`24.04`.
- Jobs: restore/build/test; Avalonia headless; package Linux; sign/notarize macOS (tag only); Android Gradle + emulator smoke; iOS xcodebuild + simulator tests (macOS runner).
- Cache NuGet/Gradle/SwiftPM; pin SDKs; generate SBOM; upload artifacts with SHA-256.
- Release: draft GitHub release, signed artifacts, changelog, source tag. Mobile: Play internal/closed track; TestFlight/App Store only after gate.
- Secrets: Developer ID cert, notary credentials, Android keystore, Play service account — restricted environment, manual approval for production.

### 13.4 Definition of done (every platform)

- Capability matrix rows implemented or explicitly marked unsupported in-app.
- Acceptance gates pass on real hardware, not just emulators.
- No P0/P1 accessibility issues; screen reader walkthrough recorded.
- No telemetry/network calls beyond user downloads and optional update check.
- Installer/uninstaller preserves user data; no orphaned registry/config/autostart entries.
- Docs updated: install, recovery, browser integration, limitations, licenses.
- Windows regression suite green.

---

## 14. Risks and mitigations

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| GPLv3 blocks iOS App Store | High | High | Phase 0 legal gate; dual-license/clean-room/no-store options; do iOS last |
| Mobile scope balloons into desktop parity | High | High | Freeze Tier A mobile scope; explicit non-goals; ship share/queue/download first |
| Android background limits break long downloads | High | Medium | UIDT first, dataSync fallback, timeout handling, honest UI; no reboot promise |
| iOS background transfers behave differently | Medium | Medium | One background session, reconcile on launch, test system termination; no multi-connection claim |
| Browser native messaging breaks after app move/update | Medium | Medium | Re-register manifests on every launch; absolute paths; self-check UI |
| Linux desktop fragmentation | Medium | Medium | AppImage + deb as primary; test X11/Wayland; no tray dependency; Flatpak deferred |
| macOS notarization/signing failures | Medium | High | CI from day one; sign nested host/helpers; `spctl`/`stapler` checks; Mac runner |
| Avalonia UI gaps vs WPF | Medium | Medium | Spike before Phase 2; reuse Core not XAML; headless tests; fallback Uno |
| Mobile native duplicates logic and drifts | Medium | Medium | Shared protocol + test vectors; narrow mobile scope; optional KMP later |
| FFmpeg/yt-dlp licensing or size | Medium | Medium | Separate executables on desktop; no executables on mobile; notices; LGPL build |
| GPL source compliance on stores | Medium | High | Publish tagged source per release; legal review; notices screen |
| Performance regressions | Medium | Medium | Budgets, benchmarks, throughput comparison against Windows engine |
| Contributor licensing for dual-license | Medium | High | CLA or explicit App Store permission before outside contributions |

---

## 15. Open decisions for the owner

1. **iOS licensing/distribution** — the hard blocker. Choose dual-license, §7 exception, clean-room client, or no App Store.
2. **Windows UI convergence** — keep WPF indefinitely, or migrate to Avalonia after desktop parity? Recommendation: defer until Linux/macOS 1.0.
3. **Mobile runtime** — native (recommended) vs Avalonia all-five after desktop proves the UI. Revisit with real mobile prototype data.
4. **Minimum OS versions** — macOS 13+, Android 26+, iOS 17+ proposed; confirm support burden.
5. **Linux package priority** — AppImage + deb first; rpm and Flathub later? Confirm target distros.
6. **Feature parity bar** — which desktop features are allowed to lag (grabber, torrent, FTP) at 1.0?
7. **Brand/domain/store assets** — screenshots, privacy policy, support URL, trademark check.
8. **Team/budget** — two engineers + design/QA, or solo with a longer schedule.

---

## 16. Sources and research notes

All links checked 2026-12-01. Primary sources are preferred; where a platform policy is summarized by a secondary source, the limitation is noted.

1. .NET support policy — .NET 8 ended 2026-11-10; .NET 10 LTS supported to 2028-11-14: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core
2. .NET 11 announcement (confirms .NET 8/9 end of support): https://devblogs.microsoft.com/dotnet/announcing-dotnet-11
3. Avalonia supported platforms (desktop tiering, .NET 10 mobile minimum, Linux/Wayland note): https://docs.avaloniaui.net/docs/supported-platforms
4. Avalonia 12 announcement (mobile production claims): https://avaloniaui.net/blog/avalonia-12
5. Avalonia Linux deployment (deb/rpm/zip, dependencies): https://docs.avaloniaui.net/docs/deployment/linux
6. Avalonia macOS deployment (bundle/sign/notarize): https://docs.avaloniaui.net/docs/deployment/macos
7. .NET MAUI support policy (Android/iOS/Mac Catalyst/macOS; no Linux): https://dotnet.microsoft.com/en-us/platform/support/policy/maui
8. Android long-running workers / foreground services: https://developer.android.com/develop/background-work/background-tasks/persistent/how-to/long-running
9. Android user-initiated data transfer jobs: https://developer.android.com/develop/background-work/background-tasks/uidt
10. Android foreground service types (`dataSync`, 6-hour/24-hour limit, boot restriction): https://developer.android.com/develop/background-work/services/fgs/service-types
11. Android notification permission: https://developer.android.com/develop/ui/compose/notifications/notification-permission
12. Android scoped storage: https://developer.android.com/guide/topics/data
13. Android share intents: https://developer.android.com/develop/ui/compose/sharing/receive
14. Chrome Android extensions (no support; Oct 2026 confirmation, secondary): https://extensionlaunch.com/blog/chrome-extensions-on-android
15. Firefox Android native messaging (not available to ordinary extensions): https://bugzilla.mozilla.org/show_bug.cgi?id=1897738
16. Chrome native messaging host locations: https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging
17. Firefox native manifests: https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/Native_manifests
18. Safari web extensions (macOS/iOS/visionOS, MV3): https://developer.apple.com/documentation/safariservices/safari-web-extensions
19. Safari web extension compatibility (nonpersistent background on iOS): https://developer.apple.com/documentation/safariservices/assessing-your-safari-web-extension-s-browser-compatibility
20. iOS background URLSession downloads (system process, limitations): https://developer.apple.com/documentation/foundation/downloading-files-in-the-background
21. iOS app extensions / background downloads in share extensions: https://developer.apple.com/library/archive/documentation/General/Conceptual/ExtensibilityPG/ExtensionScenarios.html
22. App Store Review Guidelines (Files integration 2.5.15, extensions 4.4): https://developer.apple.com/app-store/review/guidelines
23. macOS Developer ID, hardened runtime, notarization: https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution
24. macOS hardened runtime: https://developer.apple.com/documentation/security/hardened-runtime
25. macOS `SMAppService` login items: https://developer.apple.com/documentation/servicemanagement/smappservice
26. Material 3 breakpoints: https://m3.material.io/foundations/layout/breakpoints/overview
27. Android window size classes: https://developer.android.com/develop/ui/views/layout/use-window-size-classes
28. Apple HIG layout/size classes: https://developer.apple.com/design/human-interface-guidelines/layout
29. FSF on App Store/GPL conflict (GNU Go, VLC): https://www.fsf.org/blogs/licensing/more-about-the-app-store-gpl-enforcement
30. FSF VLC enforcement: https://www.fsf.org/blogs/licensing/vlc-enforcement

**Research conclusions that shaped this plan**

- .NET 8 is no longer supported; starting a multi-year port on it would be a security and maintenance mistake.
- Avalonia is the only .NET UI framework with mature Linux **and** macOS desktop support; its mobile support is real in Avalonia 12 but newer than its desktop base. Native mobile remains the lower-risk path for OS-integrated download behavior.
- Android cannot provide desktop-style always-on multi-connection downloads. UIDT is the correct primary API for user-started downloads; `dataSync` foreground services have a 6-hour/24-hour budget on Android 15+ and cannot be started from boot.
- iOS background transfers are system-managed, support only HTTP/HTTPS, and do not honor app protocol handlers; multi-connection segmentation is not a valid mobile promise.
- Desktop native messaging is viable on Linux/macOS, but not on Chrome Android; Firefox Android's native messaging is restricted to privileged extensions. Share targets are the mobile capture path.
- GPLv3 + App Store is a genuine, enforced conflict, not a theoretical concern. iOS must be gated on an explicit licensing decision.
- "All screen" requires breakpoint-driven layouts, not device-specific designs; Material and Apple both recommend window size classes, and Android explicitly warns not to use deprecated adaptive APIs.

---

## Appendix A — First 30 days

**Week 1**
- Owner decisions: iOS licensing path, target OS floors, mobile scope, team.
- Create ADR-001 (Avalonia), ADR-002 (.NET 10), ADR-003 (native mobile), ADR-004 (IPC/secrets).
- Inventory Windows APIs with a CI allowlist; open the Core portability epic.

**Week 2**
- Upgrade `Gannet.Core`, `Gannet.Host`, and tests to .NET 10; keep Windows Shell green.
- Add Linux/macOS CI jobs running Core tests.
- Spike: publish `Gannet.Host` for linux-x64/osx-arm64 and speak the framing protocol to a Unix socket test server.

**Week 3**
- Extract `IAppPaths`, `ISecretStore`, `ICaptureEndpoint`; implement Linux/macOS versions.
- Add peer-UID checks and socket permission tests.
- Avalonia "hello download" spike: list + add URL + progress against the loopback server.

**Week 4**
- Extract `INotificationService`, `IAutostartService`, `IProxyResolver`, `IFilePreallocator`.
- Measure Avalonia startup/memory on Linux and macOS; decide whether the UI approach holds.
- Review this plan against the spike results; update estimates and go/no-go for Phase 2.

## Appendix B — Platform release checklist

- [ ] Capability matrix reviewed; unsupported rows documented in-app.
- [ ] Crash/resume/hash test passes on real hardware.
- [ ] Browser capture E2E passes for every supported browser.
- [ ] Notification actions pass with permission denied and granted.
- [ ] Installer/package signed; macOS notarized and stapled.
- [ ] Uninstall preserves user data and removes owned integration.
- [ ] Screen matrix + 200% text + screen reader + RTL pass.
- [ ] No telemetry; privacy policy and licenses shipped.
- [ ] GPL corresponding source tagged for the exact build.
- [ ] Store listings (if any) approved; rollback artifact retained.
- [ ] Windows regression suite green.
