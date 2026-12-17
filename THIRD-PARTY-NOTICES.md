# Third-party notices

Gannet Download Manager is licensed under GPL-3.0 (see LICENSE). This file lists
the third-party components that Gannet uses or bundles. Each component remains
under its own license; nothing in this repository relicenses it.

## Bundled by the Windows installer

These tools are staged into the installer payload by
`packaging/build-installer.ps1` and run locally on the user's machine:

| Component | License | Upstream |
| --- | --- | --- |
| .NET 8 Desktop Runtime | MIT | https://github.com/dotnet/runtime |
| FFmpeg (`ffmpeg.exe`) | GPL-3.0 (the shipped build is configured with `--enable-gpl --enable-version3`) | https://ffmpeg.org/ |
| yt-dlp (`yt-dlp.exe`) | Unlicense | https://github.com/yt-dlp/yt-dlp |
| aria2 (`aria2c.exe`) | GPL-2.0-or-later | https://github.com/aria2/aria2 |

The FFmpeg and aria2 binaries are separate programs; they are not part of
Gannet's source code and are not relicensed by it. Corresponding source for each
is available from the upstream project. Anyone who redistributes a Gannet
installer is responsible for satisfying those projects' source-availability and
notice requirements.

## NuGet dependencies (Windows application and tests)

| Package | License |
| --- | --- |
| Microsoft.Data.Sqlite | MIT |
| SQLitePCLRaw.bundle_e_sqlite3 | Apache-2.0 |
| System.IO.Pipes.AccessControl | MIT |
| System.Security.Cryptography.ProtectedData | MIT |
| xunit / xunit.runner.visualstudio | Apache-2.0 |
| coverlet.collector | MIT |
| Microsoft.NET.Test.Sdk | MIT |
| System.Net.Http | MIT |
| System.Text.RegularExpressions | MIT |

Exact resolved versions are recorded in the project files and in the generated
dependency inventory that CI produces.

## Android application

The Android app is built with Flutter and Dart (BSD-3-Clause) and uses packages
declared in `android-app/pubspec.yaml`. Each package keeps its own license,
recorded in `android-app/pubspec.lock` and in the package itself. The app is not
a Flutter or Dart redistribution.

## Fonts, icons and images

The Gannet application icons and logo are project assets. No third-party icon
font or stock image set is bundled.

## Bundled fonts (Android app)

| Font | License | Upstream |
| --- | --- | --- |
| JetBrains Mono | SIL Open Font License 1.1 | https://github.com/JetBrains/JetBrainsMono |

The full SIL Open Font License 1.1 text ships at `android-app/assets/fonts/OFL-JetBrainsMono.txt`.

## Reporting a licensing problem

If you believe a component is missing a required notice, email
poojaryakash55@gmail.com with the file and component concerned.

## Buy Me a Coffee name and mark

The Buy Me a Coffee name and cup mark are trademarks of their owner. They are used unmodified in Gannet only to link to the developer's own Buy Me a Coffee page. No endorsement is implied, and they are not covered by the GPL-3.0 license that covers Gannet's code.
