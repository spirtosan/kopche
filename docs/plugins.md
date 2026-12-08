# Kopche — Action Plugins

Every action a key can run is a **plugin**: one C# class + one manifest. Adding a function means adding those two
files — no deck changes, no editor changes (the M7 editor builds its forms from the manifest).

Schema: [`schemas/config/plugin-manifest.schema.json`](schemas/config/plugin-manifest.schema.json).

---

## 1. Manifest

```json
{
  "id": "audio.mute",
  "version": "1.0.0",
  "name": { "en": "Mute audio device", "bg": "Заглуши аудио устройство" },
  "description": { "en": "Mute or unmute the default mic, speakers or a named device.", "bg": "…" },
  "icon": "mic_off",
  "category": "audio",
  "safety": "direct",
  "enabledByDefault": true,
  "milestone": "M3",
  "params": {
    "type": "object",
    "required": ["device", "value"],
    "properties": {
      "device": { "type": "string", "title": { "en": "Device", "bg": "Устройство" }, "default": "mic",
                  "examples": ["mic", "speakers"], "optionsFrom": "audio.devices" },
      "value":  { "title": { "en": "Mute", "bg": "Заглуши" }, "enum": [true, false, "toggle"], "default": "toggle" }
    }
  },
  "state": [
    { "key": "audio.mic.muted", "type": "boolean", "description": { "en": "Default mic is muted" } },
    { "key": "audio.speakers.muted", "type": "boolean" },
    { "key": "audio.device.muted", "arg": "device name", "type": "boolean" }
  ],
  "suggestedState": "audio.$device.muted",
  "errors": ["audio.no-device", "audio.device-not-found"]
}
```

| Field | Meaning |
|---|---|
| `id` | `<category>.<verb>` — used as `do` in steps. Stable forever. |
| `name`, `description` | localized (`en` required, `bg` and `ru` required for built-ins, others optional) |
| `icon` | default key icon (Material Symbols name) |
| `category` | `audio`, `media`, `app`, `web`, `system`, `input`, `obs`, `flow`, `net`, `tile` |
| `safety` | `direct` (API call, never touches the game) · `focused-window` (keystrokes/typing go to the foreground window — anti-cheat warning) · `system` (can run arbitrary commands / power actions) |
| `enabledByDefault` | `focused-window` and `system` plugins are **false**; user opts in via `settings.json` `plugins.enabled` |
| `params` | JSON Schema subset: `type`, `properties`, `required`, `enum`, `default`, `minimum`, `maximum`, `examples`, plus Kopche extras `title` (localized), `optionsFrom` (a dynamic option source, e.g. `audio.devices`, `obs.scenes`, `apps.installed`), `format` (`exe-path`, `url`, `file`, `hotkey`, `duration-ms`) |
| `state` | state keys this plugin provides; `arg` means a parametrised ref like `app.running('x.exe')` |
| `suggestedState` | expression template the editor pre-fills when a key uses this action alone |
| `suggestedDynamic` | `{ field: expression template }` the editor pre-fills too (tiles: `{ "value": "clock.$show" }`) |
| `suggestedLongPress` | parameters that replace the tap's on a long press of the same action (timer: `{ "mode": "reset" }`); such a key stays editable |
| `errors` | stable error codes this action can report (for localized messages) |

## 2. C# contract (agent)

```csharp
public interface IActionPlugin
{
    PluginManifest Manifest { get; }                       // loaded from embedded <id>.manifest.json
    Task<StepResult> ExecuteAsync(StepContext ctx, JsonElement args, CancellationToken ct);
}

public interface IStateProvider
{
    IEnumerable<StateKeyInfo> Keys { get; }
    void Start(IStateSink sink);                           // push changes: sink.Set("audio.mic.muted", true)
    StateValue Read(string key, string? arg);              // on-demand / safety-net poll
}

public interface IOptionsSource { string Id { get; } Task<IReadOnlyList<Option>> GetAsync(CancellationToken ct); }
```

- `StepResult` = `Ok` | `Fail(code, message)`. Exceptions are caught by the engine and become `internal` errors.
- Plugins get platform services (`IAudioService`, …) via DI — never call Win32 directly from a plugin.
- `StepContext` has the dry-run flag, variables, logger, the pressing device id, and a progress callback.
- Plugin startup failure (e.g. OBS not running) must not stop the agent: its state keys become `unavailable`.

## 3. Built-in plugin catalog

M7: each plugin assembly embeds one `manifests.json` (`{ "manifests": [ … ] }`) with the manifests of its actions; a test
checks every registered action has one that follows the schema, with Bulgarian names. The engine still uses the short `PluginInfo`. Audio device names
match exactly first, then by part of the name ("Headset"). `media.art` is null until custom images exist (M6).

★ = explicitly requested. M = milestone it lands in.

### Audio (Core Audio, event-driven live state)

| id | Params | State keys | M |
|---|---|---|---|
| ★ `audio.mute` | `device` (`mic`/`speakers`/name), `value` (true/false/toggle) | `audio.mic.muted`, `audio.speakers.muted`, `audio.device.muted('name')` | M3 |
| `audio.volume` | `device`, `set` 0–100 **or** `step` ±n | `audio.volume.mic`, `audio.volume.speakers` | M3 |
| `audio.device.switch` | `role` (output/input), `device` or `cycle: [names]` | `audio.default.output`, `audio.default.input` | M3 |
| `audio.app.mute` | `app` (process name), `value` | `audio.app.muted('x.exe')` | M3 |
| `audio.app.volume` | `app`, `set`/`step` | `audio.app.volume('x.exe')` | M3 |
| ★ `audio.group.mute` | `group`, `value`, `sticky` (default true) | `audio.group.muted('group')` | M3 |
| ★ `audio.group.muteExcept` | `group` (default `work`), `value`, `sticky` | `audio.group.exceptMuted('group')` | M3 |
| `audio.sound.play` | `file`, `device?`, `volume?` | — | M8+ |

Rules:
- Sessions grouped by **process name** (case-insensitive); no process → "System Sounds". Mute/volume apply to all
  sessions of that app. An app is muted when **all** its sessions are muted.
- **Group toggle:** if *any* app in the group is unmuted → mute all; else → unmute all.
- **Sticky:** a muted group (or "everything except work") is remembered; new sessions of matching apps are muted the
  moment they appear, until the group is unmuted. Survives agent restart (`state.json`).
- Every call tolerates vanished sessions and missing devices (headset unplugged) → state `unavailable`, never a crash.
- Groups live in `audio-groups.json`. App picker sources, in order: **seen before** (`apps-seen.json`, every app that ever
  played sound: name, exe path, icon, last seen), **installed apps** (Start menu, Steam, Epic, with real names/icons),
  **browse for .exe / type a process name**.

### Media

| id | Params | State keys | M |
|---|---|---|---|
| `media.playpause`, `media.next`, `media.previous`, `media.stop` | — | `media.playing`, `media.title`, `media.artist`, `media.art` (image hash), `media.app` | M3 |

Uses Windows media session (GSMTC); falls back to media virtual keys (`safety` stays `direct`: media keys are global).

### Apps, web, files

| id | Params | State keys | M |
|---|---|---|---|
| ★ `app.launch` | `path` (an .exe, a script, a shortcut, or `shell:AppsFolder\<app id>` from the "All apps" list — Store apps such as Calculator too), `args?`, `workDir?`, `window` (`normal`/`minimized`/`hidden`), `noFocus` (default false: the program comes to the front, also when it is already running; recipes that start apps quietly set true), `ifNotRunning` (default true) | `app.running('x.exe')` | M3 |
| `app.close` | `app`, `kill` (default false), `waitMs` (3000): `WM_CLOSE` to all its windows (hidden ones too), kill after `waitMs` only when `kill` | — | M3 |
| `app.focus` | `app`, `mode` (`front`/`minimize`/`maximize`) | `app.foreground` | M6 |
| ★ `url.open` | `url` (`https://` is added when left out: `twitch.tv/name`), `browser?` | — | M3 |
| `file.open` | `path` | — | M3 |
| `run` (system, off by default) | `command`, `shell` (`cmd`/`powershell`/`none` = program + args), `hidden` (true), `wait` (false; with `wait` a non-zero exit code fails with `run.failed`) | — | M5 |
| `http.request` | `method` (GET), `url` (http/https), `headers?`, `body?` (text, or JSON object → application/json), `expectStatus?` (default any 2xx) → else `http.failed` | — | M5 |

★ AutoHotkey scripts = `app.launch` with the `.ahk` file (or `AutoHotkey64.exe script.ahk`) + `app.close`, state
`app.running('AutoHotkey64.exe')`; the `app-toggle` template wraps this. No separate `ahk.*` plugin.

### Keyboard & text (focused-window, off by default)

| id | Params | M |
|---|---|---|
| `keys.send` | `keys` (`"ctrl+shift+m"`; names: ctrl shift alt win, a–z, 0–9, f1–f24, num0–9, enter esc tab space backspace delete insert home end pageup pagedown up down left right printscreen pause capslock, volume/media keys; unknown name → `params.invalid`), `holdMs?` (30) | M5 |
| `text.type` | `text`, `delayMs?` | M5 |
| `clipboard.set` (direct, on by default) | `text` | M5 |
| `game.ptt` (M32, direct, on by default) | `group` (an app group, default `games`), `key` (one key, default `Pause`; no combination, no Ctrl/Shift/Alt/Win → `params.invalid`), `action` toggle (default) / on / off — Game push-to-talk: while on, the agent holds the key down (SendInput, scan code filled in) **only while a program of the group is in front**, so it never reaches another window; lets go when the game leaves the front, presses again when it comes back. Talk (`obs.private.talk`) pauses it and Talk off resumes it (`IGamePushToTalk.SetPaused("talk")`, also when Talk is on from the last run). A low-level keyboard hook (only while a key is held; it never stops a key) notices the person letting go of the same key on the real keyboard (not injected) and presses it again. Not remembered across restarts (starts off); every held key is let go when the agent stops. State (argument `'group|key'`): `game.ptt` (on; unavailable when the group doesn't exist), `game.ptt.look` (`"paused"` while on but not held → the key's `dynamic.look`), `game.ptt.badge` (`"⏸"` then). The editor pre-fills `looks.on` green and `looks.paused` amber. Why: games keep their mic stream open all the time, so Windows can neither mute nor read one game's mic (tested with Fortnite, M30/M32 spikes) | M32 |

Warning shown in the docs and in the editor: keystrokes go to whatever window is focused (usually the game); some
games ignore synthetic input; anti-cheat systems may flag it. Prefer direct-API actions.

### OBS (obs-websocket v5, OBS 28+)

| id | Params | State keys | M |
|---|---|---|---|
| `obs.scene` | `scene` (optionsFrom `obs.scenes`) **or** `role` (`starting`/`main`/`brb`/`ending`, chosen in Edit keys → OBS scenes (`obs-slots.json`; any slot id, also your own); unchosen → step skipped, unless `required: true` → `obs.role-not-set`. A role follows its scene when it is renamed in OBS, even while Kopche was closed: the scene's OBS uuid is remembered in `obs-slots.json`) | `obs.scene`, `obs.role('brb')` (the chosen scene name or null; never unavailable) | M4, roles M5 |
| `obs.golive` (M12) | `start` (slot, or `stay` = the scene on now; default `starting`), `mic` (turn the mic on, default yes), `end` (slot to show before stopping, or `now`; default `ending`), `seconds` (default 10). Works out its steps when pressed: progress and countdown on the key, a long press cancels. An empty slot is skipped. Old `{ "template": "go-live" }` keys open as this action and become it when saved (`replacesTemplate`) | `obs.streaming`, value `obs.stream.time` | M12 |
| `obs.brb` (M12) | `slot` (default `brb`; must be chosen → else `obs.role-not-set`), `mute` (mic off meanwhile, default yes), `back` (`back` = where I was, else a slot; default `back`; unknown → `main`) | `obs.slot.live('<slot>')` | M12 |
| `obs.slot` (M12) | `slot` (optionsFrom `obs.slots`) — shows the scene chosen for that slot; empty → `obs.role-not-set` | `obs.slot.live('<slot>')` (amber while live) | M12 |
| `obs.scene.live` / `obs.scene.warning` (M12b state) | `(<scene>)` | live: that scene is on air; unavailable (grey) when OBS is closed or has no such scene · warning: "!" while OBS has no such scene (scene key badge) | M12b |
| `obs.stream` | `action` start/stop/toggle | `obs.streaming`, `obs.stream.uptime` | M4 |
| `obs.record` | `action` start/stop/toggle/pause/resume | `obs.recording`, `obs.recording.paused` | M4 |
| `obs.replay.save` | — | `obs.replay.active` | M4 |
| `obs.virtualcam` | `action` | `obs.virtualcam` | M4 |
| `obs.source.mute` | `source`, `value` | `obs.source.muted('name')` | M4 |
| `obs.app.mute` | `app` (Discord.exe), `value` | `obs.app.muted('Discord.exe')` (unavailable when OBS has no Application Audio Capture for it) | M23 |
| `obs.private.chat` (M16) | `discord` (also mute the Discord slot, default yes), `overlay` (show the private overlay in the live scene, default yes), `remind` (minutes before the key pulses, default 5, 0 = never) — mutes the mic slot in OBS only; second press undoes exactly what it changed (kept in `private-modes.json`, this PC only); the mode ends by itself when OBS shows everything put back by hand | `obs.private('chat')` (unavailable = OBS closed or the mic slot not chosen), `obs.private.warning('chat')` ("!"), `obs.private.long('chat|5')` (pulse) | M16 |
| `obs.private.call` (M16) | `brb` (switch to the `brb` scene slot, default yes; not chosen → `obs.role-not-set`), `camera` (hide the camera slot's items in every scene, default yes), `remind` — mic muted in OBS; second press: back to the scene before (if still on BRB) | `obs.private('call')`, `…warning`, `…long` | M16 |
| `obs.private.talk` (M30) | `group` (an app group from `audio-groups.json`, default `games`), `remind` — Talk: the mic slot muted in OBS **and** the group muted in Windows, sticky (a program of the group that starts later is muted too); Game push-to-talk (`game.ptt`, M32) is paused meanwhile. A Windows per-app mute also silences OBS's Application Audio Capture of that program (tested), so the game is quiet for you and for the stream. Second press undoes exactly what it changed; ends by itself when the mic and the group are both back by hand. Unknown group → `audio.group-not-found`. Not done: the game's own use of the mic (Windows can't mute one program's microphone: a capture session mute leaves its recording untouched, tested) | `obs.private('talk')`, `…warning`, `…long('talk|5')` | M30 |
| `obs.private.hold` (M16) | — a hold key (layout `hold: true`): press `down` mutes the mic slot in OBS if it was on, `up` unmutes it only if this key muted it; a tap does nothing | `obs.private('hold')` (true while held) | M16 |
| `obs.camera` (M30) | `action` toggle (default) / show / hide — shows or hides every item of the **camera** source slot in **every** scene that has it (toggle: shown anywhere → hide all, else show all). Only OBS changes. No scene has it → `obs.camera-not-in-scene` | `obs.camera.shown` (true when visible in at least one scene; unavailable = OBS closed or the camera slot not chosen), `obs.camera.warning` ("!" = slot not chosen / gone / in no scene) | M30 |
| `obs.stream.hears` (M16 tile) | — shows chips via `dynamic.chips` | `obs.stream.hears`: `"mic:1,sports_esports:0,headset_mic:1,videocam:1"` for the chosen mic / game / Discord / camera slots; audio = not muted and (global audio or a visible item of the live scene), camera = a visible item of the live scene (nested scenes not looked into) | M16 |
| `obs.item.visible` | `scene`, `item`, `value` | `obs.item.visible('scene/item')` | M4 |
| `obs.filter` | `source`, `filter`, `value` | `obs.filter.enabled('source/filter')` | M4 |
| `obs.text` | `source`, `text` | — | M4 |
| `obs.studio` / `obs.transition` | `value` / `transition` | `obs.studioMode` | M4 |

Connection: `obs.host` (127.0.0.1), `obs.port` (4455), password from `settings.json` (stored DPAPI-encrypted after
first load — **not built yet**, see STATUS). When `obs.password` is empty and OBS runs on this PC, the agent reads the
password OBS itself keeps in `%APPDATA%\obs-studio\plugin_config\obs-websocket\config.json`, so nothing needs typing.
A wrong password → snapshot `agent.obs = "auth-failed"`, keys grey, retried every 30 s.
Reconnects every 5 s while OBS is closed; all `obs.*` state is `unavailable` meanwhile; steps fail with
`obs.not-running`. Subscribes to events — never polls, with one exception: OBS sends no event when scenes are dragged into
a new order, so the scene list alone is re-read every 5 s while connected (`ObsSceneCheck`). Toggle-style actions wait (max 3 s) for OBS's confirming event,
so the new look reaches the deck before `done`. Parametrised state (`obs.source.muted('x')` etc.) is fetched once on
first use, then kept fresh by events. Extra state key: `obs.connected` (never unavailable).

### System

| id | Params | M |
|---|---|---|
| `system.lock` | — | M3 |
| `system.sleep`, `system.shutdown`, `system.restart` (system, off by default) | `delaySec` (0–600; a long-press on the running key cancels during the delay) — templates put them on long-press as the confirmation | M5 |
| `system.screenshot` | `mode` (`snip` → Win+Shift+S overlay, `file` → Win+PrintScreen: Windows saves a PNG in PicturesScreenshots) | M5 |
| `system.camera` (M30) | `action` toggle (default) / on / off — Windows' own camera switch for this user (Settings → Privacy → Camera → "Let apps access your camera"): off = no program gets the camera, OBS too. Writing the registry value does nothing (Windows' camera service ignores it), so the agent opens that Settings page off screen, presses the switch through UI Automation and closes it again (< 1 s). State `system.camera` (read from the registry, checked every 2 s; unavailable when the PC can't tell). The PC-wide switch off → `system.camera-pc-off`; not done → `system.camera-failed`. When it goes back on, OBS's video capture sources are refreshed (an empty `SetInputSettings`), or their picture stays frozen | M30 |
| `twitch.stream` (M29) | `category` (a Twitch category's name, e.g. "League of Legends": exact name first via Helix `GET /games?name=`, else the first `search/categories` hit), `title` (≤ 140), `language` (two letters), `tags` (with commas; replace all tags; ≤ 10, letters/digits, ≤ 25 each) — only what is filled in changes (one Helix `PATCH /channels`). Needs a login: PC editor → Settings → Twitch (the person's own Twitch app Client ID, device code flow at twitch.tv/activate, scope `channel:manage:broadcast`). `twitch.json` in the settings folder holds the Client ID and the tokens (DPAPI-encrypted for this Windows user); never in backups. State read from Twitch every minute and right after a change: `twitch.playing('<category>')`, `twitch.category`, `twitch.title` (unavailable while not logged in). Errors `twitch.not-logged-in`, `twitch.no-client-id`, `twitch.category-not-found`, `twitch.failed` | M29 |
| `system.powerplan` | `plan` | M8+ |

### Flow / deck

`wait`, `remember`, `if`, `recipe`, `profile.switch`, `page.switch`, `folder.open`, `folder.back` — built into the
recipe engine (see [recipes §4.1](recipes.md#41-flow-steps-built-in)); they still have manifests so the editor can list them.

### Later (M8+, one at a time from IDEAS.md)

`system.stats` (LibreHardwareMonitor: CPU/GPU temp & load), Spotify (like, shuffle), Home Assistant,
Philips Hue, Discord (hotkeys first), Twitch marker/clip, tiles (clock, timer, counter, stream uptime, phone battery).

## 4. Error codes (stable)

`<category>.<problem>`, e.g. `audio.no-device`, `audio.device-not-found`, `app.not-found`, `app.launch-failed`,
`obs.not-running`, `obs.auth-failed`, `obs.scene-not-found`, `http.status`, `http.timeout`, `step.timeout`,
`plugin.disabled`, `plugin.unknown`, `params.invalid`, `internal`. Messages are localized in the deck's language (en, bg, ru; `ErrorTexts` in Kopche.Core).
