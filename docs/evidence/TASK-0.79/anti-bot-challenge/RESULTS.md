# TASK 0.79 — Anti-bot challenge resolution fix — SourceForge direct file URL

## Issue
`https://downloads.sourceforge.net/project/metasploitable/Metasploitable2/Metasploitable2-Linux/Metasploitable2-Linux.zip`
failed resolution with "Resolution failed / Found 0 candidate link(s) on the landing page". It is an
**explicit direct file URL** (path ends in `.zip`), not a landing page.

## Root cause (verified)
SourceForge fronts the file with a Cloudflare anti-bot challenge:
- default UA → `404 text/html` (Cloudflare "not found" shell)
- browser UA → `403` + `cf-mitigated: challenge` (Cloudflare "Just a moment..." interstitial)

The resolver branched purely on `Content-Type: text/html` → `ResolveLandingAsync` → `FindCandidates`
found no download anchors → `Failed`. A 403 was also mislabelled `AuthenticationRequired` ("Sign-in
required"), which is wrong for a bot gate.

## Fix (`src/Gannet.Core/Engine/DownloadResolver.cs`)
1. `IsChallengeResponse(response)` — detects `cf-mitigated: challenge` header.
2. `LooksLikeAntiBotChallengeHtml(html)` — public static detector for interstitial markers
   ("Just a moment", `cf-challenge`, `challenges.cloudflare.com`, "Enable JavaScript and cookies",
   `_cf_chl_opt`, "Checking your browser", captcha, …).
3. `IsDownloadShaped(uri)` — last path segment ends in a known download extension or `.torrent`.
4. `DirectFromChallenge(input, head)` — returns `Direct` on the **original** URL (query preserved),
   filename derived from path, length `-1`, `ContentType = null`, explicit diagnostic. Never claims
   the HTML page is the file; never silently downloads HTML.
5. Wired into three paths: challenge-flagged 401/403 in `ResolveAsync` and both HEAD/range probes;
   and challenge HTML body in `ResolveLandingAsync`.

Result: the user's file URL is kept as a Direct download. The browser-captured cookies / UA / Referer
(which the dialog already carries via `ProbeClient()`) are what pass the challenge during transfer.

## Tests
- `LandingFixtureServer`: + `ChallengeZipUrl` (200 HTML challenge), `Challenge403ZipUrl`
  (403 + `cf-mitigated: challenge`), `ChallengeLandingUrl` (non-file landing), challenge page builder.
- `DownloadResolverTests`: + `AntiBotChallenge_OnDirectFileUrl_KeepsFileUrlAsDirect`,
  `AntiBotChallenge403_OnDirectFileUrl_KeepsFileUrlAsDirect`,
  `AntiBotChallenge_OnLandingUrl_StillFailsHonestly`,
  `LooksLikeAntiBotChallengeHtml_DetectsInterstitials` (5 inline cases).

Build 0 warnings / 0 errors. Suite 1607 Core + 4 Installer = 1611 green (was 1603).
Live probe (browser UA) now returns `Direct`, `FinalUrl` = original `.zip`, filename
`Metasploitable2-Linux.zip`, diagnostic names the anti-bot challenge.
