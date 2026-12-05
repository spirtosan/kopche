# Kopche — where we are (resume here)

_Last updated: 2026-12-05. M0–M13 done. Now: going public (GPL-3.0, GitHub Releases for the PC app and the phone app),
then **M14 user guide** (en/bg/ru, shipped with the PC app as web pages). While working run
`tools/e2e.ps1 -SkipBuild -Only <part>`; the full e2e at the end of every milestone._

## Done

| Milestone | Result |
|---|---|
| M0 | Specs, protocol v1 + JSON Schemas, example configs |
| M1 | Tray agent + Android deck: grid of keys, tap → PC → ack, haptics + sounds, keep screen on |
| M2 | QR pairing with tokens, automatic USB (adb reverse), Wi-Fi fallback + switch back, mDNS, diagnostics, remove phones from the tray |
| M3 | Real actions with live state: mic/speakers mute + volume, device switch, per-app + group mute, media keys + now playing, app launch/close/running, URL/file open, lock |
| M4 | OBS: scene keys, REC / Go live state, all `obs.*` actions, grey keys while OBS is closed, auto-reconnect |
| M5 | Recipes: remember / if / nested recipe / $variables / navigation, progress ring, countdown, long-press cancel, step errors |
| M6 | Per-screen grid / orientation / tabs, auto profile by the app in front, pages + folders, fake screen-off, dedicated deck, full screen, click volume |
| M7 | Edit keys on the phone: add, edit, move, delete; action forms from plugin manifests, icons, pictures |
| M8 | PC editor in the browser (tray "Edit keys…"): grid, drag and drop, right-click, keyboard, pictures, undo |
| M9 | Tabs, pages and folders in the PC editor; move keys between them |
| M10 | Russian (phone, tray, PC editor, actions, messages) next to English and Bulgarian |
| M11 | Live tiles: clock, timer, stopwatch, counter, PC load/temperature, phone battery, album art |
| M12 | OBS scenes setup: scene slots (Starting, Main, BRB, Ending + own), Go live / BRB / slot actions with options |
| M12b | Scene keys are normal keys; ticks per OBS scene; missing scenes shown |
| M13 | Copy/paste keys, steps of multi-step keys in a form, clear a key's action, tabs and pages from the phone |

After M13: the settings button on the phone is a gear whose hole is the connection dot (long-press opens Settings).

## Next

1. Public repo: GPL-3.0, third-party notices, GitHub Releases (PC zip + signed APK + guide).
2. M14 user guide (docs/guide/, en/bg/ru, screenshots from a clean demo setup, shipped with the PC app and opened
   from the tray). From then on every visible change updates the guide (CLAUDE.md).
3. M15 span mode (optional). Ideas: IDEAS.md.

Waiting on hands-on checks: "Make this deck reliable" with a real phone restart; Russian wording by a native speaker.

## How to run

```powershell
# Agent (tray icon). Built output:
agent\src\Kopche.Agent\bin\Debug\net10.0-windows10.0.19041.0\Kopche.Agent.exe   # --pair opens the QR window, --config <dir> uses another settings folder
# Full automated phone test (builds, installs, pairs, tests, leaves the phone paired):
powershell -ExecutionPolicy Bypass -File tools\e2e.ps1                          # the phone's adb serial: -Serial or tools\e2e.local.json
```

Config + logs live in `%APPDATA%\Kopche\` (layouts, recipes, settings.json, devices.json, agent.json, logs\).

## Environment notes

- .NET 10 SDK; Android builds use Android Studio's JBR as `JAVA_HOME`.
- Automated phone tests run on one phone only, chosen by its adb serial (`tools/e2e.local.json`, not in git).
- Schema checks need Node (`tools/schema-check`); they run in CI.
