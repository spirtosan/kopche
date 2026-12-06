# Kopche — Testing Plan

**Claude Code runs all tests**, including on real phones via adb. The user only judges feel (haptics, sounds, look).

---

## 1. Layers

| Layer | Where | Tool | Runs in CI |
|---|---|---|---|
| Agent unit | `agent/tests/Kopche.Core.Tests`, `Kopche.Plugins.Tests` | xUnit + FluentAssertions | yes |
| Protocol/schema | both sides | JsonSchema.Net (agent), networknt json-schema-validator (Android JVM tests) | yes |
| Agent integration | `agent/tests/Kopche.Integration.Tests` | real Kestrel + test WS client + fake OBS server + fake audio | yes |
| Android unit | `android/app/src/test` | JUnit 4 + kotlinx-coroutines-test | yes |
| Android UI | `android/app/src/androidTest` | Compose UI test (instrumented, via adb) | no (needs device) |
| End-to-end | `tools/e2e.ps1` | adb + agent test endpoint, dry-run | no (local, real phones) |
| Feel | user | checklist at milestone end (max 5 items) | — |

## 2. Agent unit tests (what must be covered)

- **Expression evaluator**: parsing, precedence, comparisons, truthiness, parametrised refs, `unavailable` propagation,
  syntax errors with positions.
- **Recipe engine**: branch choice (`on`/`off`/`actions`/`longPress`), variables (`$x`, `remember`), `if`, nested
  `recipe`, step failure stops + reports step/code, `continueOnError`, timeout, cancel during `wait`, one run per key,
  status sequence `pending → running… → done|error|cancelled`, dry-run produces identical statuses and calls no plugin.
- **Layout builder**: flow placement on 3×5 / 4×6 / 5×3, pins, overflow pages, back key position, per-device
  placements, localization pick by locale, template merge + `$param` substitution.
- **Config loader**: valid examples load; each invalid fixture yields the expected error list; hot reload keeps the
  last good config on error.
- **Audio group logic** (with `FakeAudioService`): group toggle rule, muted = all sessions muted, sticky mute of new
  sessions, vanished session / no device tolerated.
- **Pairing/registry**: secret single-use + 5 min expiry, token hash only, revoke, stale-socket replacement.

## 3. Schema tests (both sides)

- Every file in `docs/schemas/examples/` validates against its schema **and** `message.schema.json`.
- Every message the agent **sends** in any test passes through a validating wrapper (debug/test builds) → a schema
  violation fails the test.
- Android: codec round-trip tests serialize each data class and validate against the schema; every example
  deserializes without loss.
- Negative fixtures (`docs/schemas/invalid/`) must fail validation.
- Config examples in `/config-examples` validate against `docs/schemas/config/`.
- The schemas are the single source of truth; both test suites read them from `docs/schemas/` (no copies).

## 4. Agent integration tests

- Spin up the agent host in-process on a random port with a temp `%APPDATA%` folder and fakes.
- A test WS client performs: hello → auth → layout + snapshot → press → pending/done → state-update.
- Liveness: client stops answering → agent drops the session; reconnect with same device id replaces the old socket (4409).
- Seq gap → `resync` → snapshot.
- **Fake OBS server** (obs-websocket v5 protocol: Hello/Identify/Identified, requests, events) to test scene switch,
  stream state events, OBS going away → `unavailable`, reconnect.

## 5. Agent test endpoint

Enabled only with `--test` or `settings.testEndpoint = true`. Bound to `127.0.0.1:48201` only.

| Endpoint | Purpose |
|---|---|
| `GET /test/health` | agent up, dry-run flag, version |
| `GET /test/sessions` | connected devices, transport, last ping |
| `GET /test/events?since=<n>` | structured event stream: `press-received`, `step-resolved` (with resolved params), `status-sent`, `state-changed`, `layout-sent` |
| `POST /test/state` | force a state value: `{"key":"audio.mic.muted","value":true}`, `{"key":"…","clear":true}`, `{"clearAll":true}` (looks still go through the normal state path) |
| `GET /test/values` | live value of every state key the layout uses + every key's look |
| `POST /test/dry-run` | toggle dry-run |
| `POST /test/reset` | clear event log |
| `POST /test/pairing` | new pairing offer, returns the `kopche://pair?…` URI |
| `GET /test/devices`, `POST /test/revoke?deviceId=` | paired devices / remove one |
| `GET /test/adb` | serials the agent has set up `adb reverse` for |
| `POST /test/quit` | same path as the tray menu Quit |
| `POST /test/restart` | (M17) same path as the tray menu Restart Kopche: `{ok, pid}` or `{ok: false, message}` (settings.json has a mistake) |
| `GET /test/process` | (M17) `pid`, start `args`, `editorPort` — the restart check compares them |

Assertions look like: "agent received press `mic` from device X and would run steps `audio.mute{device:mic,value:true}`".

## 6. End-to-end on real phones

Scripts in `tools/` (PowerShell 5.1 compatible):

| Script | Does |
|---|---|
| `tools/devices.ps1` | list connected phones with serial, model, Android version/SDK, battery, resolution (`getprop`, `wm size`) |
| `tools/wireless.ps1` | help `adb pair` / `adb connect` for wireless debugging, remember serials in `tools/.devices.local.json` (git-ignored) |
| `tools/install.ps1` | build debug APK and install on one (`-Serial`) or all phones |
| `tools/e2e.ps1` | full scenario (below) on one or all phones, prints a pass/fail table |
| `tools/shot.ps1` | screenshot from a phone into `artifacts/` (git-ignored) |

E2E scenario (grows each milestone; see the header of `tools/e2e.ps1` for the current list):

1. Start the agent with `--test` (its own adb reverse), clear the app (`pm clear`), pair by opening the agent's
   `/test/pairing` URI with `am start -a VIEW -d kopche://pair?…` (no camera needed).
2. Restart the app, cut USB (`adb reverse --remove-all` + agent `--no-adb`) to force Wi-Fi, restore USB, Quit, revoke, re-pair.
3. Wait for `Kopche: CONN state=connected` in `logcat -s Kopche`.
4. `uiautomator dump` → find key bounds by content description (`key:<id>`) → `input tap x y`.
5. Assert: logcat `PRESS key=mic` → agent `/test/events` shows `press-received` + resolved steps → `POST /test/state`
   flips `audio.mic.muted` → logcat `RENDER key=mic look=on` → screenshot saved.
6. Kill agent → keys grey within 5 s (`CONN state=disconnected`) → restart → reconnect + snapshot.
7. PC editor (M8): `tools/cdp.ps1` opens the `/test/editor` URL in a hidden Chrome/Edge (DevTools protocol), adds a key
   through the form, drags it, undoes twice; the phone must show / drop the key and the layout file must end unchanged.
   Screenshots `8-pc-editor*.png`.
8. Backups (M16, part `backup`): export → change a key → import → the phone shows the old key and logs
   `NOTICE code=settings-restored`; undo; a restore while the phone is in edit mode; Save restore point on the phone.
9. Private from stream (M16, part `private`, needs OBS running): `tools/obs-test.mjs setup` switches OBS to a separate
   scene collection "Kopche test" (test sources, no hardware), the PC editor makes a test tab with the four keys, the
   phone taps / holds them (`input swipe` on one spot = hold) and `obs-test.mjs state` reads OBS after each step;
   then `obs-test.mjs restore` switches OBS back to the person's own collection.
10. Settings without Notepad (M17, part `settings`): the hidden browser opens the PC editor Settings page and turns
    "Press keys" on and off; the phone's action list (search "send") goes from grey to normal and back with the same
    session (no reconnect, `NOTICE code=actions-changed` twice). Then `/test/restart`: new pid, same start options, the
    phone reconnects, the open editor page still works. A settings.json with a missing comma: no restart, the message
    names the line. settings.json ends byte for byte as it was; the test's restore points are deleted.

Conventions:
- Every key has `contentDescription = "key:<id> look:<look> pending:<bool>"` so tests find it on any grid and read its rendered state from `uiautomator dump`. (TalkBack labels: later.)
- Always target phones by serial (`adb -s`). Automated tests run on the Redmi only.
- Xiaomi needs "USB debugging (Security settings)" (Mi account) for `input tap`; the script detects the failure and
  tells the user exactly what to enable.

## 7. CI (GitHub Actions)

- `agent.yml`: `windows-latest`, setup .NET 10, `dotnet test` with schema validation, publish artifact.
- `android.yml`: `ubuntu-latest`, JDK 17, `./gradlew test assembleDebug lint`, upload APK.
- `schemas.yml` (until both test suites exist): validate schemas + examples + config examples.
- Tagged releases (`v0.x.y`) attach `Kopche-Deck-<ver>.apk` and `Kopche-Agent-<ver>-win-x64.zip`.

## 8. Definition of "tested" for a milestone

- All unit/integration tests green locally and in CI.
- E2E script passes on the Redmi Note 15 5G (the only automated test phone, decided 2026-12-03). Other phones are supported but not part of automated testing.
- Screenshots of the new feature from each phone saved in `artifacts/<milestone>/` (local, not committed).
- A "please try this" checklist (≤ 5 items) handed to the user for feel.

## 9. Test phones

Filled in by `tools/devices.ps1` as each phone gets connected.

| Phone | Role | Manufacturer / model id | Android (SDK) | Screen | Notes |
|---|---|---|---|---|---|
| Xiaomi REDMI Note 15 Pro 5G | main deck, **the test phone** | Xiaomi `25080RABDG`, adb serial in `tools/e2e.local.json` | 16 (36) | 1280×2772 | needs "USB debugging (Security settings)" for taps |
| Motorola Moto G60 ×2 | side decks (not in automated tests) | — | — | — | near-stock; never regress it |
| Huawei P20 Pro | OLED deck (not in automated tests) | — | — | — | no Google services; EMUI app-launch settings |
| Umidigi S5 Pro | spare / status (not in automated tests) | — | — | — | MediaTek DuraSpeed |

## User guide (M14)

- `GuideTests` (agent unit tests): the same pages and pictures in en/bg/ru; every picture, page link and `#heading`
  link exists; pages render with working links.
- `tools/guide-shots.ps1` retakes all guide screenshots from a clean demo setup (agent `--demo`: own settings folder,
  fake song, no OBS, dry run, PC name "My PC"; tiles added through the editor API; phone in full screen; PC editor in a
  hidden browser, the phone's model shown as "Phone"). Look at every picture before committing: nothing personal
  (names, addresses, own keys) may show. The phone is paired with the normal agent again at the end.
