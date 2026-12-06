# Liquid Glass — Visual Evidence

Captured from the running `Gannet.Shell` (Debug, 1280×1100 capture) with `PrintWindow(PW_RENDERFULLCONTENT)`.

| File | Surface | Theme |
| --- | --- | --- |
| `01-main-dark.png` | Main window — header, command deck, rail, stage, download rows, footer | Dark |
| `02-main-light.png` | Same main window after the live theme switch | Light |
| `03-settings-dark.png` | Settings dialog | Dark |
| `04-appearance-light.png` | Appearance & Typography dialog (neutral complete preview pill) | Light |
| `05-grabber-dark.png` | Site Grabber wizard | Dark |

Notes:

- DWM acrylic blur and native rounded corners are compositor effects and are not reproduced by `PrintWindow`; captures show the in-app glass layers, specular edges and elevation.
- The light-theme captures (02, 04) were taken after switching through the in-app Appearance dialog; the app was restored to Dark afterwards.
- The full verification log and remaining fixture-dependent UIA checks are recorded in `docs/engineering/LIQUID-GLASS-CHECKLIST.md`.
