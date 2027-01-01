# Firefox Connector Signing (Unlisted XPI)

Firefox refuses unsigned permanent extensions in standard release channels. Without a signed `.xpi` package, the installer falls back to the `TemporaryAddon` strategy (`about:debugging#/runtime/this-firefox` -> Load Temporary Add-on), which clears the extension whenever Firefox restarts.

## 1. Prerequisites

1. Node.js and `web-ext` (`npm install -g web-ext` or `npx web-ext`).
2. An addons.mozilla.org (AMO) developer account with API credentials (JWT issuer + JWT secret) created in the AMO Developer Hub under **Manage API Keys**. Never commit API keys or secrets into this repository.
3. A generated Firefox extension directory built from the shared source:
   ```pwsh
   pwsh extension\build-firefox.ps1 -NoZip
   ```
   Verify `extension-firefox\manifest.json` contains `browser_specific_settings.gecko.id` matching the id allowlisted in `allowed_extensions` (`gannet-connector@example.com` by default, or your own AMO-registered add-on id).

## 2. Sign as an Unlisted Add-on

Run `web-ext sign` targeting the unlisted channel so Mozilla signs the `.xpi` for self-distribution without listing it publicly on AMO:

```pwsh
web-ext sign `
  --source-dir extension-firefox `
  --artifacts-dir dist\firefox-signed `
  --channel=unlisted `
  --api-key="$env:AMO_JWT_ISSUER" `
  --api-secret="$env:AMO_JWT_SECRET"
```

Keep the AMO API key scope limited to extension submission/signing, and store credentials only in environment variables or a local secret store outside git.

## 3. Staging the Signed `.xpi` in Packaging

1. Place the resulting signed `.xpi` inside the installer connector Firefox directory (`connector\firefox\*.xpi`, e.g. via `extension-firefox\` before running `packaging\build-installer.ps1`, or directly into the staged `connector\firefox\` folder).
2. In `packaging\connector-links.json`, switch `"strategies": { "firefox": ... }` from `"temporary"` to `"signed-xpi"` (or omit the `"firefox"` entry under `"strategies"` so `InstallerOps.BrowserStrategyFor("firefox")` automatically selects `SignedXpi` whenever `connector\firefox\*.xpi` is present).

## 4. `update_url` Note

Self-hosted updates via `browser_specific_settings.gecko.update_url` (pointing to an HTTPS `updates.json` manifest) are deferred to a later release. Until `update_url` is configured, ship updated signed `.xpi` builds with each Gannet installer update.

## 5. Temporary Add-on Fallback

When no signed `.xpi` is staged (or `"strategies.firefox"` is `"temporary"`), `InstallerOps.BrowserStrategyFor("firefox")` returns `TemporaryAddon`:

- The installer guides the user to open `about:debugging#/runtime/this-firefox` and load `connector\firefox\manifest.json`.
- **Limitation:** Firefox removes temporary add-ons on browser exit/restart, so users must reload `manifest.json` after restarting Firefox until a signed `.xpi` is bundled.
