# Kopche — Architecture

Kopche ("копче", little button) turns old Android phones into touch control decks for a Windows PC.
This document is the top-level design. Details live in the sibling docs:
[protocol](protocol.md) · [plugins](plugins.md) · [recipes](recipes.md) · [ux](ux.md) · [testing](testing.md) · [milestones](milestones.md).

The specs in `/docs` are the source of truth for every decision.

---

## 1. Big picture

```
 ┌───────────── Windows PC ──────────────────────────────┐        ┌──── Android phone ────┐
 │                                                       │        │                       │
 │  Kopche Agent (tray app, .NET 10)                     │  WS    │  Kopche Deck          │
 │  ┌──────────────┐  ┌──────────────┐  ┌─────────────┐  │◄──────►│  (Kotlin + Compose)   │
 │  │ Deck server  │  │ Recipe engine│  │ State store │  │ JSON   │  dumb renderer:       │
 │  │ (WebSocket)  │─►│ + plugins    │─►│ (truth)     │  │        │  layout + state in,   │
 │  └──────┬───────┘  └──────┬───────┘  └──────▲──────┘  │        │  taps out             │
 │         │                 │                 │         │        └───────────────────────┘
 │   mDNS, QR pairing,       ▼                 │ events  │          Wi-Fi (LAN) or
 │   adb reverse       Core Audio, OBS WS, media session,│          USB (adb reverse → localhost)
 │                     process launcher, input …         │
 └───────────────────────────────────────────────────────┘
```

- **Agent** = the brain. Owns config, layouts, recipes, device registry, state. Runs actions. Reads real state.
- **Deck** = the screen. Draws what it receives, reports taps, gives haptic/sound feedback. Never decides state.
- **No hub in v1.** The protocol is device↔agent and session-scoped, so a relay hub can be inserted later
  (see [protocol §9](protocol.md#9-future-hub)).

## 2. Core principles

1. **The truth rule.** A key's look changes only when the agent reports a new state. The agent reads state
   from the real source (Core Audio, OBS events, process list…), never from "what I last did". A tap shows a
   *pending* ring until the agent confirms. If the agent is unreachable, keys are grey — stale state is never
   shown as live.
2. **Dumb deck.** Everything visible (labels, icons, colours per state, grid, pages, folders) comes from the
   agent. Changing keys/recipes/icons never needs an APK rebuild. The deck only knows: how to render, how to
   navigate pages locally, how to give feedback, how to connect.
3. **Game-friendly.** Agent has no windows (tray only), near-zero idle CPU (event-driven, no busy polling), and
   prefers direct APIs over synthetic keystrokes so the focused game is never touched.
4. **Plugins, not features.** Every action is a plugin with a manifest (params schema + state providers).
   A new function = one plugin class + manifest. The future editor generates its forms from manifests.
5. **Portable core.** All OS-specific code sits behind interfaces, so a Linux agent can be added later.
6. **Testable by Claude.** Dry-run mode, a localhost test endpoint, `Kopche` logcat tag, and adb scripts make
   every milestone verifiable without a human, except for "how does it feel".

## 3. Agent (Windows)

**Tech:** C# / .NET 10 (LTS), WinForms `NotifyIcon` for the tray (lightest option, no visible window),
`Microsoft.Extensions.Hosting` for DI/lifetime, ASP.NET Core Kestrel for the WebSocket server and the
localhost test endpoint, Serilog for structured logs (rolling files), NAudio's CoreAudioApi (or direct COM
interop) for audio, `Makaretu.Dns.Multicast` (or equivalent) for mDNS, QRCoder for the pairing QR.
Single-file self-contained publish, per-user install, no admin rights needed.

**Only exception — CPU temperature (optional, M11):** reading CPU sensors needs admin + a kernel driver, so a separate
small helper `Kopche.Sensors` (LibreHardwareMonitorLib + the signed PawnIO driver) runs elevated; the agent never does.
- Shipped in `sensors\` next to the agent. Set up only after the person approves one UAC prompt (first use of a
  CPU temperature tile, or tray → "Turn on CPU temperature…"; a "no" is remembered in `sensors-declined`).
- Setup copies the helper to `%ProgramFiles%\Kopche\Sensors` (admin-only folder, so no user process can swap the
  file the elevated task runs), installs PawnIO from its official release pinned by SHA-256 if missing, and adds the
  logon task `Kopche\Sensors` (highest privileges, interactive user only). It logs only inside that folder.
- The helper only answers a read-only named pipe `KopcheSensors` with one JSON line
  (`{"v":1,"version":"0.1.0","cpuTemp":54.3}`); it takes no input. `Kopche.Sensors.exe --remove` (elevated) undoes it.

### 3.1 Solution layout

```
/agent
  Kopche.sln
  src/
    Kopche.Core/              # platform-neutral: protocol, state store, recipe engine, expression evaluator,
                              #   plugin host, config loader, device registry, pairing, deck server logic
    Kopche.Plugins.Builtin/   # audio.*, media.*, app.*, url.*, run, http.request, keys.*, text.*, flow.*
    Kopche.Plugins.Obs/       # obs.* (obs-websocket v5 client)
    Kopche.Platform.Windows/  # IAudioService (Core Audio), IInputService (SendInput), IForegroundWatcher
                              #   (SetWinEventHook), ITrayHost (NotifyIcon), IStartupEntry (HKCU Run key),
                              #   IProcessLauncher, IMediaService (GlobalSystemMediaTransportControls)
    Kopche.Agent/             # entry point (WinExe), composition root, tray menu, QR window
  tests/
    Kopche.Core.Tests/        # xUnit: recipe engine, expressions, protocol + schema validation, registry
    Kopche.Plugins.Tests/     # plugins against fakes (FakeAudioService, FakeObsServer …)
    Kopche.Integration.Tests/ # real Kestrel server + test WebSocket client + fake OBS server
```

`Kopche.Core` references no Windows APIs (net10.0, not net10.0-windows). That is the Linux-agent seam.

### 3.2 Platform interfaces

| Interface | Responsibility | Windows impl |
|---|---|---|
| `IAudioService` | Devices (default mic/speakers, by name), mute/volume get/set, default-device switch, per-app sessions grouped by process name, change events | Core Audio (`IMMDeviceEnumerator`, `IAudioEndpointVolume`, `IAudioSessionManager2` + notifications) |
| `IMediaService` | Play/pause/next/prev, now playing (title, artist, album art) | `GlobalSystemMediaTransportControlsSessionManager`; fallback: media virtual keys |
| `IInputService` | Send key combos, type text, set clipboard | `SendInput`, clipboard API |
| `IForegroundWatcher` | Event when foreground process changes | `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` |
| `ITrayHost` | Tray icon, menu, balloon, QR window | WinForms `NotifyIcon` |
| `IStartupEntry` | Start at login on/off; logic in `Core/Config/StartAtLogin` (settings.json `startAtLogin`: on by default, the person's off is kept, Task Manager's off counts as off) | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `Kopche` = `"<exe>" --autostart` |
| `IProcessLauncher` | Launch (minimized / no focus steal / only-if-not-running), close, kill, is-running, process start/exit events | `CreateProcess` + `STARTUPINFO.wShowWindow`, WMI or ETW-free polling of process list on demand |
| `IAppCatalog` | "Seen before" audio apps, installed apps (Start menu, Steam, Epic) with names + icons | Shell links + library manifests |
| `IAdbBridge` | Detect adb, list devices, run `adb reverse` | `adb.exe` from PATH or `%LOCALAPPDATA%\Android\Sdk\platform-tools` |

### 3.3 Main components (in Core)

- **DeckServer** — WebSocket endpoint `ws://<host>:<port>/deck` (default port **48200**). One session per device id;
  a reconnect with the same device id terminates the older socket (stale-socket rule). Sends `hello`, handles
  auth/pairing, pushes `layout` + `state-snapshot` on connect, then `state-update`s.
- **DeviceRegistry** — `devices.json`: device id, name, token hash (never the raw token), model, last seen, chosen
  grid/orientation, revoked flag.
- **PairingService** — one-time pairing secret (random 128-bit, valid 5 min, single use), QR payload, token issue.
- **ConfigStore** — loads JSON from `%APPDATA%\Kopche\`, validates, hot-reloads on file change (debounced 300 ms).
  An invalid file keeps the last good version and logs + tray-notifies the error.
- **ConfigRescue** (M18, `Config/ConfigRescue`) — every good read of settings.json, the layout or a recipe file keeps a
  quiet copy in `last-good\`. At start-up a file that can't be used (not JSON, wrong types, a layout without
  profiles…) is moved aside as `<name>.broken-yyyy-MM-dd-HHmm.json` and its last good copy (or the built-in one) is
  put in its place; the tray shows a warning with the line and keeps a "⚠ A settings file was broken" menu item until
  the next start. Loaders and backups skip `*.broken-*` files.
- **StateStore** — flat map of state keys (`audio.mic.muted` → `true`) fed by plugin state providers via events.
  Each change bumps a global `stateSeq`. Key looks are derived by evaluating each key's `state` expression
  ([recipes §3](recipes.md#3-state-expressions)) whenever one of its inputs changes; only changed keys are sent.
- **RecipeEngine** — runs recipes step by step, one run per key at a time, cancellable, reports `action-status`.
- **PluginHost** — discovers plugins (built-in assemblies; later a `plugins/` folder), exposes manifests.
- **ProfileSwitcher** — auto profile by foreground process, per device.
- **AdbWatcher** — follows `adb track-devices` (one long-lived process, no polling) and runs `adb reverse tcp:48200 tcp:48200`
  for every Android device that appears (apps cannot learn their adb serial, so this cannot be limited to paired phones).
- **Discovery** — mDNS/DNS-SD service `_kopche._tcp.local`, TXT: `id=<agentId>`, `v=1`, `name=<PC name>`.
- **EditorWeb** (M8) — the PC editor page on a loopback-only port, opened from the tray ("Edit keys…" or a double-click
  on the icon). Same editor requests as the phone, plus undo ([protocol §5.5](protocol.md#55-pc-editor-m8--local-http-not-part-of-the-deck-protocol)).
- **GuideWeb** (M14) — the user guide on the same loopback port: `/guide/<lang>/<page>` renders the Markdown of
  `docs/guide` (shipped in `guide\` next to the exe) with Markdig; read-only, no secret. Tray → "User guide".
- **Restart** (M17, `Config/Restart`) — tray → Restart Kopche starts the same .exe with the same options plus
  `--restarted-from <pid>` (it waits for the single-instance lock instead of quitting) and hands over the editor port +
  secret in an environment variable that is read once and cleared. Refused when settings.json can't be read.
- **TestEndpoint** — `http://127.0.0.1:48201/test/…`, enabled only with `--test` or `settings.testEndpoint=true`
  (see [testing §5](testing.md#5-agent-test-endpoint)).

### 3.4 Threading and performance budget

- Everything async; plugin calls run off the WebSocket receive loop.
- Idle: no timers faster than the heartbeat. Core Audio and OBS are event-driven; a slow safety-net poll
  (every 30 s) re-reads state to catch missed events.
- Targets: idle CPU < 0.1 %, RAM < 80 MB, press → `action-status: pending` < 20 ms on the agent,
  state change → `state-update` sent < 50 ms.

### 3.5 Files on disk (`%APPDATA%\Kopche\`)

| File | Content | Hot reload |
|---|---|---|
| `settings.json` | port, language, dry-run, test endpoint, PC editor, keystroke plugins enabled, adb path. M17: the PC editor's Settings page writes risky actions and the language (one value at a time, the rest of the file kept byte for byte); tray → Restart Kopche applies hand edits | yes |
| `devices.json` | paired devices (agent-owned, written by agent) | no (agent writes it) |
| `agent.json` | this agent's stable id (sent in hello, QR, mDNS) | no |
| `layouts/<name>.json` | profiles → pages → keys (see [recipes §1](recipes.md#1-layout-file)) | yes |
| `recipes/<name>.json` | reusable named recipes | yes |
| `audio-groups.json` | named app groups (`work`, `games`, `music`) | yes |
| `apps-seen.json` | apps that ever played sound (agent-owned) | no |
| `obs-slots.json` | OBS scene slots (M12) | read again after a restore |
| `obs-sources.json` | OBS source slots (M16: mic, desktop, game, discord, music, camera, overlay), followed by uuid | read again after a restore |
| `auto-copy.json` | M16: the weekly automatic backup copy (folder, last copy; this PC only, not in backups) | — |
| `private-modes.json` | M16: which private mode is on and exactly what it changed in OBS (this PC only, not in backups) | — |
| `backups/<id>.zip` + `<id>.json` | restore points (zip of the settings files + its manifest: date, reason, name, version, "from other PC") | — |
| `last-good/…` | M18: quiet copies of settings.json, layouts and recipes as they last read fine (this PC only, not in backups) | — |
| `*.broken-yyyy-MM-dd-HHmm.json` | M18: a file that was broken at start-up, moved aside (never deleted; skipped by loaders and backups) | — |
| `logs/agent-YYYYMMDD.log` | structured logs, 7 files kept, 10 MB each | — |

**Restore points, Export, Import** (`Core/Backup`): a settings zip = `kopche-backup.json` (format 1) + `settings/…`
(+ `images/…` and `backups/…` in exports). Carried: settings.json (without secrets and this-PC-only values: port, OBS
connection, start with Windows…), layouts, recipes, audio-groups.json, obs-slots.json, obs-sources.json, key pictures.
Never: devices.json, agent.json, logs, apps-seen.json, state.json, obs-scenes.json (a cache of OBS), passwords. A zip
without a manifest (a settings folder zipped by hand) is converted; a newer format is refused. Putting a zip back is
all-or-nothing (write next to the folder, move the old files aside, move the new ones in, roll back on any error),
under the same lock as the editors; then layouts reload and decks get `notice` `settings-restored`.

Example files live in [`/config-examples`](../config-examples). On first run, the agent copies them in if the folder is empty.

## 4. Deck (Android)

**Tech:** Kotlin, Jetpack Compose (Material 3), minSdk 26, compile/target SDK 36 (the Redmi runs Android 16 / SDK 36), single-activity app,
OkHttp WebSocket, kotlinx.serialization, coroutines + `StateFlow`, ZXing (`zxing-android-embedded`) for QR
(no Google Play Services needed — Huawei P20 Pro has none), the device token encrypted with an Android Keystore AES-GCM key (androidx.security-crypto is deprecated),
SoundPool for sounds, `Vibrator`/`VibrationEffect` + `HapticFeedbackConstants` for haptics.
No foreground service: the deck is a visible activity with the screen kept on, so Doze/OEM killers do not
apply. In the background it disconnects cleanly and reconnects on resume.

### 4.1 Module layout

```
/android
  app/src/main/java/dev/kopche/deck/
    net/        ConnectionManager (OkHttp WS, heartbeat, backoff, NetworkCallback, connect guard), Discovery (NSD),
                TransportSelector (USB localhost first, then Wi-Fi)
    protocol/   message data classes, codec, schema version
    state/      DeckStore: reducer(layout, snapshot, updates, pending presses, connection) → UiState
    ui/         DeckScreen, KeyView, Tabs, Pager, FolderView, PairScreen, SettingsScreen, DiagnosticsScreen,
                ReliabilityScreen (OEM guidance), FakeScreenOff overlay
    feedback/   Haptics, Sounds
    oem/        VendorProfile (HUAWEI / XIAOMI / MEDIATEK_BUDGET / STANDARD) + deep links
    log/        KLog → logcat tag "Kopche" + in-memory ring for diagnostics
  app/src/main/res/values/strings.xml, values-bg/, values-ru/ (+ xml/locales_config.xml)
  app/src/test/            JUnit: protocol parsing + schema validation, reducer, layout logic
  app/src/androidTest/     Compose UI tests
```

Package/application id: `dev.kopche.deck`.

### 4.2 State flow

```
WS message ─► codec ─► DeckStore.reduce() ─► StateFlow<UiState> ─► Compose
tap ─► feedback (instant tick) ─► mark key pending ─► send press ─► wait for action-status / state-update
```

The reducer is a pure function → fully unit-testable. Pending marks expire after 10 s without an
`action-status` (key shows a small warning, nothing flips).

## 5. Security model

- LAN-only, `ws://` (cleartext) in v1; `network_security_config.xml` allows cleartext only for private ranges and
  `localhost`. Optional self-signed TLS with QR-pinned fingerprint can be added later (field reserved in QR).
- Pairing: QR shows `kopche://pair?…&s=<one-time secret>`; secret valid 5 min, single use.
- Each device gets a random 256-bit token; the agent stores only its SHA-256 hash. Phone stores it in
  an Android Keystore-encrypted preference.
- Unpaired or revoked devices are rejected with `auth-error` and the socket is closed.
- The agent binds to all interfaces (needed for Wi-Fi); Windows Firewall rule for private networks only is created
  by the installer/first run (asks UAC once) — or the user allows the prompt.
- The PC editor listens on 127.0.0.1 only, on its own port, and every API call needs a secret that is new on each
  start (only the tray knows it). Other machines on the LAN cannot reach it; other web pages cannot call it.
- Dangerous plugins (`keys.send`, `text.type`, `run`, `system.sleep/shutdown/restart`) are off by default and need an
  opt-in on the PC: the PC editor's Settings page (M17) or `settings.json`. A deck can't turn them on.
- M1 exception: manual-IP connection without pairing (`settings.allowUnpaired=true`, M1 only, removed in M2).

## 6. Cross-platform outlook

- Linux agent: new `Kopche.Platform.Linux` (PulseAudio/PipeWire, D-Bus MPRIS, XDG autostart, tray via
  AppIndicator). Core and plugins stay the same.
- Hub on the Ubuntu server: see [protocol §9](protocol.md#9-future-hub).
