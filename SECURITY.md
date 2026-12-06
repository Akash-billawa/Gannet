# Security policy

## Supported versions

| Version | Supported |
| --- | --- |
| 1.0.x (current source tree) | Yes |
| 0.5.11 (latest published binary release) | Yes |
| Older releases | No |

## Reporting a vulnerability

Do **not** open a public issue for a security problem. Email
**poojaryakash55@gmail.com** with:

- a description of the issue and its impact;
- the Gannet version and Windows build;
- reproduction steps or a proof of concept;
- any suggested fix.

Alternatively, if private vulnerability reporting is enabled on this repository, you may report through GitHub's private vulnerability reporting instead of email.

You will receive an acknowledgement when the report is triaged. Please allow
time for a fix and coordinated disclosure before publishing details. Redact live
credentials, personal data and third-party data from reports.

## Scope

In scope: the Gannet desktop application, installer, native messaging host,
browser connector, Android app, and the build and packaging scripts in this
repository.

Out of scope: vulnerabilities in third-party components (FFmpeg, yt-dlp, aria2,
.NET, browsers, Flutter packages) — report those upstream; and issues that
require an attacker to already control the user's Windows account or browser
profile.

## Data handling

Gannet has no account, no telemetry and no operator-run backend. Settings, the
download queue, the journal and logs stay under `%LOCALAPPDATA%\Gannet`. See
[PRIVACY.md](PRIVACY.md).
