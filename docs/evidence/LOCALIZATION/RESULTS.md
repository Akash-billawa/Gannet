# Gannet Shell localization sweep — evidence

Status: implemented and verified; no self-acceptance. Owner acceptance pending.

## Scope (owner-directed: all Shell UI strings)

Localize every hardcoded user-facing string in `Gannet.Shell` (XAML + C#) in place, using the existing catalog system: `local/{en,de,es,fr,ru}.json`, `Gannet.Core.Localization.StringCatalog`, and the `Gannet.Shell.Strings` bridge (`Strings.Get` / `Strings.Format` / `GetOr`; XAML `{DynamicResource loc.<key>}`). No new localization framework was introduced.

## What changed

- **XAML** (58 files): literal `Text` / `Content` / `Header` / `ToolTip` / `Title` / `PlaceholderText` attribute values replaced with `{DynamicResource loc.<key>}`. Keys are stable kebab-case slugs. No `AutomationId`, `x:Name`, binding, style resource or navigation Tag was changed.
- **C#** (12 dialog/window files): literal MessageBox message and title strings replaced with `Strings.Get("key")`; interpolated/concatenated strings converted to `Strings.Format("key", args)` with `%1`/`%2` placeholders. Dynamic content (`ex.Message`, joined problem lists, runtime variables) remains as arguments, not literals.
- **Catalogs**: all five locales carry an identical 1,409-key set (smoke reads 1,370 non-empty keys). English is the reference; the other four were translated by four independent passes plus a completion pass over the newly-added keys. Residual values identical to English: es 123 / de 149 / fr 117 / ru 92 — all legitimate technical tokens, keyboard keys, product/feature names, numbers with units, or strings already identical in that language. Product names, technical tokens (magnet/torrent/DHT/RPC/HLS/DASH/etc.), keyboard keys, font names, file extensions, emoji and version strings are intentionally preserved verbatim per locale.
- **Frozen TASK 0.98 surface untouched**: `SoakPanel.xaml` was excluded from localization; `SoakFacts.HonestLimitsDisclosure` and all 0.98 evidence strings are byte-unchanged (spec SHA `57457958…B32` verified).

## Pinned strings preserved literally

Six frozen pins require literal XAML text and were left as literals (or given non-conflicting resource keys): `GrabberUiPanel.xaml` "Respect robots.txt" and "Nothing happens on load."; `ToolbarResponsivePanel.xaml` "Customize toolbar..." uses key `toolbar-customize-entry-label` (the pinned assertion forbids the substring `customize-toolbar` in that panel); `MainWindow.xaml` `Tag="customize-toolbar"` retained. These are disclosed rather than hidden.

## Verification

- `dotnet build Gannet.sln -c Release` → 0 errors.
- Core test suite: **2976 / 2976 PASS**; Installer **4 / 4 PASS**; TASK 0.98 filter **49 / 49 PASS**.
- Runtime localization smoke (`--smoke-localization`, shipped `Gannet.Shell.exe`, disposable `--test-mode --test-profile`): `CATALOG_COUNT=5`, `KEY_COUNT=1370`, `COVERAGE_*=0` for all five locales, `COVERAGE_COMPLETE=True`, `FALLBACK_HUMAN=True`, `ES_LABEL=Configuración`, `DE_LABEL=Einstellungen`, `SWITCH_ES/SWITCH_DE/RESTORE_EN=True`, `PICKER_OPTIONS=5`, `LITERALS=0`, `ZERO_LITERALS=True`, **`RESULT=pass`** → `smoke-final.json`. Visual witness `localization-de.png` shows the shipped main window rendered in German. No mojibake/replacement characters in any catalog or XAML file.

Standing rules held: no Git operations used for changes; production profile untouched (all smoke runs used disposable profiles); no fabricated state; no self-acceptance; owner acceptance pending.
