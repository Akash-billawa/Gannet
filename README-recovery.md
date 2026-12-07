# Gannet integration recovery guide

Installed files (per-user, no admin):
- app: `C:\Users\Akash\AppData\Local\Programs\Gannet\app\Gannet.Shell.exe` (main app, capture pipe `Gannet.Capture.<UserSID>`, config `%LOCALAPPDATA%\Gannet`)
- host: `C:\Users\Akash\AppData\Local\Programs\Gannet\host\Gannet.Host.exe` (native launcher -> `host\Gannet.Host.dll`, registered as `com.gannet.host`)
- runtime: `runtime\` (ONE private .NET 10 Desktop Runtime shared by app and host; launchers set `DOTNET_ROOT` and start `runtime\dotnet.exe`)
- browser manifest: `C:\Users\Akash\AppData\Local\Gannet\com.gannet.host.json` - HKCU keys point here:
  - `Software\Google\Chrome\NativeMessagingHosts\com.gannet.host`
  - `Software\Microsoft\Edge\NativeMessagingHosts\com.gannet.host`
- extension ids: `C:\Users\Akash\AppData\Local\Gannet\extension-ids.json` (add `chrome-extension://<STORE_ID>/` entries without rebuilding)
- browser connector: `connector\chromium` and `connector\firefox`
  - Chrome/Edge/Opera/Brave/Vivaldi: load `connector\chromium` once via the browser extensions page -> Developer mode -> Load unpacked -> select that folder.
  - Firefox: load `connector\firefox\manifest.json` via `about:debugging#/runtime/this-firefox` -> Load Temporary Add-on (unsigned, temporary until restart).
  - Store listings: when `connector\links.json` has a real HTTPS store URL, the installer shows a one-click store button.

If clicking the browser action does nothing:
1. Start Gannet once (the capture listener runs inside the app).
2. Check the registry default value above points at this manifest, and the manifest `path` at the host exe.
3. Reinstall repairs all of the above in one pass (upgrade-style overwrite).

Uninstall: Start Menu > Gannet > Uninstall Gannet (or Windows Settings > Apps > Gannet).
Your downloads/journal/settings under `%LOCALAPPDATA%\Gannet` are kept.
