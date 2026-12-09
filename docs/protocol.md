# Kopche — Deck Protocol (v1)

JSON messages over WebSocket between the **agent** (server) and a **deck** (client).
Machine-readable definitions: [`schemas/`](schemas/) (JSON Schema 2020-12). Tests on both sides validate every
sent and received message against these schemas.

> **Rule:** any new message type or field must be added to this document **and** to `schemas/` in the same commit.
> Tasks that change both sides are tagged `[PROTOCOL CHANGE]` in commits and milestones.

---

## 1. Transport

| | |
|---|---|
| Endpoint | `ws://<host>:48200/deck` (port configurable in `settings.json`) |
| Wi-Fi | `<host>` = agent LAN IP (from QR, mDNS or manual entry) |
| USB | agent runs `adb reverse tcp:48200 tcp:48200`; deck connects to `ws://127.0.0.1:48200/deck` |
| Discovery | mDNS/DNS-SD `_kopche._tcp.local`, TXT `id=<agentId>`, `v=1`, `name=<pc name>` |
| Encoding | UTF-8 JSON text frames, one message per frame, max 1 MiB |
| Transport ping | OkHttp `pingInterval(20s)` + Kestrel keep-alive (second layer only) |

**Transport preference on the deck:** every connection attempt probes all candidates in parallel with
`GET http://<host>:<port>/info` (800 ms timeout) and uses the best one whose `agentId` matches the paired PC, in this
order: USB (`127.0.0.1`), the last Wi-Fi address that worked, the QR addresses, then mDNS results. While on Wi-Fi it
re-probes USB every 10 s and switches when the cable route appears. A network change (`NetworkCallback`) or the PC
showing up in mDNS skips the reconnect backoff.

**`GET /info`** (deck port, plain HTTP, no auth): `{"agentId","name","version","protocols":[1]}`. Lets a deck check
"is this my PC and is it reachable" before opening a WebSocket. Contains no secrets.

**USB:** the agent watches `adb track-devices` and runs `adb reverse` for **every** Android device that appears (an app
cannot learn its own adb serial, so the agent cannot limit this to paired phones; the rule is harmless because the
deck still has to authenticate). Disabled with `settings.autoAdbReverse = false` or `--no-adb`.

## 2. Envelope

Every message is a JSON object with:

| Field | Type | Required | Meaning |
|---|---|---|---|
| `type` | string | always | message type (kebab-case) |
| `v` | integer | always | protocol version, currently `1` |
| `id` | string | when a reply/correlation is needed | sender-generated unique id (UUID or short random) |

Forward compatibility:
- Receivers **ignore unknown fields**.
- Receivers **ignore unknown message types** (log at debug level), except during the handshake.
- A breaking change bumps `v`. The agent may support several versions; the deck says which it speaks in `auth`.

## 3. Connection lifecycle

```
deck                                   agent
 │──── WebSocket connect ───────────────►│
 │◄──────────────────────────── hello ───│  agentId, agentName, agentVersion, protocol versions
 │                                        │
 │  (paired)                              │
 │──── auth ────────────────────────────►│  deviceId, token, appVersion, screen, transport
 │◄──────────────────────────── auth-ok ─│  deviceName, sessionId, heartbeat settings
 │◄───────────────────────────── layout ─│
 │◄───────────────────── state-snapshot ─│
 │       … presses, updates, pings …      │
 │                                        │
 │  (not paired yet — from QR)            │
 │──── pair-request ────────────────────►│  pairingSecret, model, screen
 │◄──────────────────────────── pair-ok ─│  deviceId, token   (then deck sends auth as above)
 │                                        │
 │  (failure)                             │
 │◄───────────────────────── auth-error ─│  code, then agent closes socket (code 4401)
```

- The deck must send `auth` or `pair-request` within **5 s** of `hello`, or the agent closes the socket.
- Any other message before `auth-ok` → `auth-error` `not-authenticated` + close.
- **Stale sessions:** if a device authenticates while an older socket with the same `deviceId` is open, the agent
  closes the older one (close code 4409 "replaced").
- On every (re)connect the agent sends the full `layout` and a full `state-snapshot`. The deck discards all pending
  marks and any previous state on disconnect.

### WebSocket close codes

| Code | Meaning | Deck reaction |
|---|---|---|
| 1000 | normal | reconnect only if still in foreground |
| 1001 | agent shutting down | reconnect with backoff |
| 4401 | auth failed (see `auth-error.code`) | stop; show pairing screen if `revoked`/`unknown-device` |
| 4408 | handshake timeout | reconnect with backoff |
| 4409 | replaced by a newer session of the same device | do not reconnect automatically (another instance won) |
| 4426 | unsupported protocol version | stop; show "update the app/agent" |

## 4. Liveness and resync

Values for LAN/USB (decided 2026-12-03, replaces the 30 s / 10 s of the original prompt):

| Setting | Value |
|---|---|
| App-level `ping` interval | **3 s** |
| Pong timeout | **2 s** → connection considered dead |
| Hard fallback | after pong timeout: `ws.cancel()`; 5 s later, if still flagged connected, force disconnected + reconnect |
| Reconnect backoff | 0.5 s, 1 s, 2 s, 4 s, then every 5 s (cap) — reset after a successful `auth-ok` |
| Connect guard | an `isConnecting` flag older than 15 s is reset so a hung attempt can't block reconnects |
| Watchdog | every 60 s: reconnect if disconnected or last pong > 10 s old |
| Network change | `NetworkCallback` → reconnect (ignore callbacks during the first 3 s after registration; de-duplicate by network handle) |

The agent sends its heartbeat settings in `auth-ok` so they can be tuned without an app update.

**State sequence:** every state change bumps a global `stateSeq` on the agent. `state-snapshot` and
`state-update` carry `seq`. The deck applies an update only if `update.seq == lastSeq + 1`; otherwise it sends
`resync`. It also puts `stateSeq` in every `ping`; the agent replies with a fresh `state-snapshot` if the deck is behind
(no extra message needed when everything is fine).

## 5. Messages

Direction: **D→A** deck to agent, **A→D** agent to deck.

| Type | Dir | Purpose | Key fields |
|---|---|---|---|
| `hello` | A→D | first message after connect | `agentId`, `agentName`, `agentVersion`, `protocols[]`, `serverTime` |
| `auth` | D→A | authenticate a paired device | `deviceId`, `token`, `appVersion`, `protocol`, `device`, `screen`, `transport`, `locale` |
| `auth-ok` | A→D | accepted | `deviceName`, `sessionId`, `heartbeat{intervalMs,timeoutMs}`, `dryRun` |
| `auth-error` | A→D | rejected, socket closes | `code` (`bad-token`, `unknown-device`, `revoked`, `not-authenticated`, `unsupported-protocol`, `pairing-invalid`, `pairing-expired`, `handshake-timeout`), `message` |
| `pair-request` | D→A | first pairing via QR secret | `pairingSecret`, `appVersion`, `protocol`, `device`, `screen`, `suggestedName` |
| `pair-ok` | A→D | pairing accepted | `deviceId`, `token`, `deviceName` |
| `layout` | A→D | full render-ready layout for this device | `rev`, `grid`, `orientation` (the device's choice: `portrait`/`landscape`/`auto`), `profiles[]` (all), `profilesShown[]?` (ids shown as tabs, ≤ 6 — M27: the deck draws as many as fit its width, 3 on an upright phone, up to 6 sideways or on a tablet; absent = the first ones that fit), `active{profileId,pageId}` |
| `navigate` | A→D | agent-driven navigation (`profile.switch`, auto profile, `page.switch`) | `profileId`, `pageId?`, `folderId?` |
| `state-snapshot` | A→D | full state | `seq`, `keys{}`, `vars{}`, `agent{}` |
| `state-update` | A→D | changed keys/vars only | `seq`, `keys{}`, `vars{}` (value `null` = removed) |
| `resync` | D→A | deck missed an update, wants a snapshot | `haveSeq` |
| `press` | D→A | key pressed | `id`, `keyId`, `profileId`, `pageId`, `kind` (`tap`/`long`; M16 `down`/`up` for `hold` keys), `ts` |
| `action-status` | A→D | progress of the run started by a press | `pressId`, `keyId`, `status`, `step?`, `steps?`, `text?`, `error?` |
| `ping` | D→A | heartbeat | `id`, `ts`, `stateSeq` |
| `pong` | A→D | heartbeat reply | `id`, `ts` (echo), `serverTime`, `stateSeq` |
| `device-settings` | D→A | user changed grid/orientation/profiles shown (all optional; the agent stores them per device and answers with `layout`). With `orientation: auto` the deck sends the grid with cols/rows swapped when it is rotated | `grid`, `orientation`, `profilesShown[]`, `autoProfile`, `autoProfileBack` |
| `device-status` | D→A | the deck's battery (M11), after `auth-ok` and on every change; shown on battery tiles | `battery` (0–100), `charging` |
| `editor` | D→A | edit mode request (§5.4) | `id`, `op`, `source?`, `keyId?`, `toKeyId?`, `profileId?`, `pageId?`, `folderId?`, `key?`, `data?` |
| `editor-result` | A→D | answer to one `editor` request | `id`, `ok`, `data?`, `error?` |
| `notice` | A→D | (backups) something to show on the deck: `settings-restored` = a restore point or an import was put back on the PC — the deck shows the text and leaves edit mode (the new `layout` follows as usual) · M17 `actions-changed` = a risky action was turned on or off on the PC (Settings page): the deck shows the text and asks for the `catalog` again, so an open key form greys or un-greys that action without reconnecting (also done after `settings-restored`) | `code`, `text` (deck's language, e.g. "Turned on on the PC: Press keys") |
| `chat` | A→D | (M27) the chat tab's status and lines (§5.6) | `status`, `channel?`, `lines[]?{id, ts, platform, user, color?, kind?, parts[]{text, emote?}}`, `replace?`, `remove[]?` |
| `error` | A→D / D→A | generic protocol error (malformed message, unknown key …) | `code`, `message`, `refId?` |

### 5.1 Shared objects

**`device`** — `{ "manufacturer": "Xiaomi", "model": "Redmi Note 15 5G", "sdk": 35, "release": "15" }`

**`screen`** — `{ "widthPx": 1080, "heightPx": 2400, "densityDpi": 440, "orientation": "portrait" }`

**`grid`** — `{ "cols": 3, "rows": 5 }` (1–10 each)

**Key (in `layout`)**

```json
{
  "id": "mic",
  "pos": { "col": 0, "row": 0 },
  "label": "Mic",
  "icon": "mic",
  "looks": {
    "off": { "color": "neutral", "icon": "mic", "label": "Mic" },
    "on":  { "color": "red", "icon": "mic_off", "label": "Muted" }
  },
  "hasLongPress": false,
  "folder": null
}
```

- `icon`: Material Symbols name (bundled font), or `img:<sha256>` for a custom image (fetched once over HTTP
  `GET /img/<sha256>` on the same port, cached by hash), or `null`.
- `looks`: optional per-look overrides. Look names: `off`, `on`, `error`, `unavailable`, `paused` (M32
  `[PROTOCOL CHANGE]`: on, but waiting — Game push-to-talk while the game is not in front or Talk is on; the agent
  sends it from the key's `dynamic.look`; a deck that has no `looks.paused` for the key draws the `off` colour). Colours are tokens
  (`neutral`, `red`, `green`, `amber`, `blue`, `purple`, `grey`) or `#RRGGBB` — see [ux §2](ux.md#2-colour-tokens).
- `folder`: if set, tapping opens that folder locally (no `press` sent). Folder pages have a back key at a fixed position.
- `hold` (M16, `[PROTOCOL CHANGE]`): the key works while held ("Hold to mute"). The deck sends `press` with
  `kind: "down"` when the finger touches the key and `kind: "up"` when it lets go — also when the touch is cancelled
  (finger slides off, app goes to the background, connection drops and comes back: the deck sends `up` then). No tap,
  no long press, no editing gesture on a normal tap. Each gets its own `action-status` (`pending` → `done`/`error`).
  An older deck that does not know `hold` sends a tap, which changes nothing.

**Key state (in `state-snapshot` / `state-update`)**

```json
"mic": { "look": "on", "label": null, "icon": null, "image": null, "badge": null, "value": null, "running": false }
```

- `look`: which `looks` entry to use (agent evaluated the key's state expression).
- `label` / `icon` / `image` / `badge`: dynamic overrides (now playing title, album art hash, counter value…); `null` = use layout.
- `value` (M11, ≤ 16 chars): a live tile value ("14:05", "62°", "4:59"). When set the deck draws it big, the icon small
  in a corner and the label below. Comes from the key's `dynamic.value` expression ([recipes §1](recipes.md)).
- `running`: a recipe for this key is in progress (deck shows progress ring; long-press cancels).
- `pulse` (M16): the key pulses gently — a reminder that a private mode ("Private chat", "Work call") has been on
  for a while. From the key's `dynamic.pulse` expression (truthy = pulse).
- `chips` (M16, ≤ 120 chars): small icons drawn on the key, `"mic:0,sports_esports:1,videocam:1"` — Material Symbols
  names, `:1` = on the stream, `:0` = crossed out. Used by the "What the stream hears" tile (`dynamic.chips`).

**`vars`** — variables and selected state values the deck may show (diagnostics, tiles):
`{ "obs.scene": "Main", "prev": "Main" }`.

**`agent`** (in snapshot) — `{ "dryRun": false, "obs": "connected" | "not-running" | "disabled", "profileAuto": true, "profileAutoBack": false }`. Both are per device: `profileAuto` = whether this deck follows the app in front (auto profile, [recipes §1.2](recipes.md#12-auto-profile-switching)); `profileAutoBack` = whether it goes back to its first tab when that app leaves the front. The deck changes them with `device-settings.autoProfile` / `.autoProfileBack`.

### 5.2 `action-status` sequence

```
press ─► pending (agent received, < 20 ms) ─► running (step 1/5 …) ─► done
                                                    └─► error { step: 3, action: "obs.stream", code, message }
                                                    └─► cancelled (long-press on a running key)
```

- `pending` is the **ack** of the press. If no `pending` arrives within 2 s the deck shows a warning tick on the key.
- `done` / `error` / `cancelled` are final. The key's look is still driven only by `state-update` (truth rule).
- `error.message` is in the deck's locale (from `auth.locale`) when available, English otherwise; `error.code` is stable.
- Single-step stateless actions may go `pending` → `done` directly.

### 5.3 Long press semantics (agent decides)

`kind: "long"` on a key that is `running` → cancel that run. Otherwise → the key's `longPress` recipe, or treated as a
tap if the key has none (the deck only sends `long` when `hasLongPress` is true or the key is running).

### 5.4 Editor (M7)

The deck's edit mode talks to the agent with one request type and one answer type. Every `editor` request carries an
`id`; the agent answers with exactly one `editor-result` with the same `id` (`ok`, `data` or `error{code,message}` —
the message is in the deck's language). Layout changes are written to `layouts/default.json` (the previous version is
kept as `default.json.bak`); the agent's config watcher reloads it and **every** deck gets the new `layout` (~0.5 s).

| `op` | Request fields | `data` in the answer |
|---|---|---|
| `catalog` | — | `actions[]`: `id`, `name`, `description`, `icon`, `category`, `categoryName`, `enabled` (false = turned off on the PC: Settings page or settings.json `plugins.enabled`; M17: `notice` `actions-changed` says when it changes), `safety`, `stateful`, `params[]` (`name`, `title`, `kind` string/integer/boolean/choice, `required`, `default`, `optionsFrom`, `search` (true = the `optionsFrom` list is searched on the PC as you type, see `options` `query`), `format`, `min`, `max`, `hint`, `choices[]{value,label}`) — all texts in the deck's language |
| `options` | `source` (an `optionsFrom` id: `audio.devices`, `audio.apps`, `audio.groups`, `apps.installed`, `apps.running`, `obs.scenes`, `obs.inputs`, `obs.slots`, `twitch.categories`); `query` (optional: what the person typed; only lists with `search: true` use it — `twitch.categories`: Twitch's category search; without it the channel's own category and the most watched ones) | `source`, `options[]{value,label}` — editors show `label`, the key keeps `value` (e.g. `apps.installed` on Windows: label `Calculator`, value `shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App`) |
| `key` | `keyId` | `keyId`, `kind`, `label`, M33 `shortLabel`, `icon`, `color`, `onColor`, `stateful`, `action?` (one step, `kind: simple` only), `template?`, `folder?`, M13 `steps?` (the step list as it runs, ready-made keys expanded; only when a form may change it: not on/off keys, folders, Go live/BRB action keys) |
| `add` | `profileId`, `pageId` or `folderId`, `key{label, icon, color, onColor, action}` | `keyId` (new, `k-xxxxxx`) — added at the end of the page, so it fills the first free cell |
| `update` | `keyId`, `key{…}` (absent = unchanged; `""` clears label/icon; `neutral` clears a colour). M33 `key.shortLabel`: a short name shown on the key instead of `label` (`""` clears it); the layout sends it as the key's `label`, the full name stays in `op: key` | `keyId` |
| `update` (M13) | `key.clearAction: true` — the key keeps its name, icon and colours and does nothing (a label-only key; a ready-made key becomes the key's own) · `key.steps[]` — the whole step list: actions from the catalog (cleaned like `action`, plus `name`, `timeoutMs`, `continueOnError`), `{do: wait, ms}` (0–3600000), and the key's other own steps (`if`, `remember`, `recipe`…) only unchanged — a form keeps, moves or removes them, never makes new ones (`edit.read-only`). One action = an ordinary one-action key (its suggested state, tile, long press); none = `clearAction`. A ready-made key becomes the key's own (name, icon, looks, state, long press copied in) | `keyId` |
| `delete` | `profileId`, `pageId` or `folderId`, `keyId` | `keyId` — the definition goes too when no other page uses the key |
| `move` | `profileId`, `pageId` or `folderId`, `keyId`, `toKeyId?` | `keyId` — swaps the two keys; no `toKeyId` (an empty cell) = move to the end |
| `image` | `data` (base64 PNG/JPEG ≤ 512 KB; the deck sends 256 px) | `icon` = `img:<sha256>`; the picture is served at `GET /img/<sha256>` |
| `move` (M9) | as above + `toProfileId` and `toPageId` or `toFolderId` (instead of `toKeyId`) | `keyId` — the key goes to the end of that page/folder, any tab; a folder key stays in its own tab and can't go inside itself |
| `profile-add` (M9) | `name`, `icon?` | `profileId` (new, `t-xxxxxx`) with one empty page `p1` |
| `profile-add` (M27) | + `kind: "chat"` — the chat tab (only one: else `edit.chat-exists`; `name: ""` = "Chat" in every language, icon `chat`). Keys and pages can't go on it (`edit.chat-tab`) | `profileId` |
| `profile-update` (M9) | `profileId`, `name?`, `icon?` (`""` = none), `index?` (new place) | — |
| `profile-delete` (M9) | `profileId` | — its pages, folders and keys nothing else uses go too; the last tab can't go (`edit.last-one`) |
| `page-add` (M9) | `profileId`, `name?` | `pageId` (`p2`, `p3`…) |
| `page-update` (M9) | `profileId`, `pageId`, `name?` (`""` = no name), `index?` | — |
| `page-delete` (M9) | `profileId`, `pageId` | — keys nothing else uses go too; the last page can't go (`edit.last-one`) |
| `folder-add` (M9) | `profileId`, `pageId` or `folderId` (where its key goes), `name`, `icon?` (default `folder`) | `folderId` (`f-xxxxxx`), `keyId` (the key that opens it) |
| `paste` (M13) | `keyId` (the key to copy, any tab), `profileId`, `pageId` or `folderId` (where the copy goes) | `keyId` (new) — a full copy at the end of that page or folder; changing one never changes the other. A folder key gets its own copy of the folder (keys inside copied too) in the target tab |
| `section` (M12) | `source` (a settings section a plugin adds: `obs.scenes`; M16 `obs.sources`; M23 `obs.appaudio`; M34 `tabs.apps`, always there) | `tabs.apps` (M34, [PROTOCOL CHANGE]): `tabs[]{id, name, apps[]}` (each tab's programs = layout `autoSwitch.processes`), `running[]{exe, name}` (programs with a window now; window titles are never read) · `obs.appaudio` (M23, [PROTOCOL CHANGE]): `connected`, `apps[]{exe, name, icon, running, ready, source?}` (programs with a window now, the ready list, programs that have a source; `source` = their OBS Application Audio Capture), `desktop[]{name, muted}`, `undo?{at, sources[]}` (the last create, until undone) · `obs.sources` (M16): `connected`, `sources[]{name, kind}` (OBS sources now), `slots[]{id, name, icon, audio, source?, found}` (mic, desktop, game, discord, music, camera, overlay) · `obs.scenes`: `connected`, `needsSetup` (M12b: OBS connected, no slot chosen → dot on the button), `scenes[]` (OBS scenes now), `slots[]{id, name, scene, builtIn, found}` — names in the deck's language; M12b `keys{scene: [keyId]}` (scene keys on the deck), `missing[]{keyId, scene}` (scene gone from OBS) |
| `section-change` (M12) | `source`, `change` — M34 `tabs.apps`: `{action: set, profileId, apps: ["RocketLeague.exe", …]}` (the tab's whole list; paths become file names, ".exe" is added, at most 20; empty = no program opens the tab; a program leaves any other tab's list; undoable from the PC editor) answer `apps[]` (as saved) · M23 `obs.appaudio`: `{action: create, apps: ["Discord.exe", …], muteDesktop: true}` (one Application Audio Capture per program, matched by its .exe, in every scene; then Desktop Audio muted, not deleted; Discord / Spotify fill empty source slots) answer `created[]` · `{action: undo}` (removes them, Desktop Audio and slots as before; `edit.nothing-to-undo`); OBS closed → `edit.unavailable` · M16 `obs.sources`: `{action: set, slot, source}` (source `null` = none) · `obs.scenes`: `{action: set, slot, scene}` (scene `null` = empty) · `{action: add, name}` · `{action: rename, slot, name}` · `{action: delete, slot}` (not `starting`/`main`/`brb`/`ending`) · M12b `{action: key-on, scene, profileId, pageId?}` (a normal key in the next free square) · `{action: key-off, scene}` · `{action: remove-key, keyId}` (scene keys only) | `add`: `slot` (new id `s-xxxxxx`); `key-on`: `keyId` |

| `restore-point` (backups) | `name?` (none = an automatic label) | `id`, `label` — a restore point of all settings now (Settings → Save restore point); the list, restore, rename and delete are on the PC (Edit keys → Restore points) |

Renaming a folder key renames its folder; deleting it removes the folder and the keys only that folder had.
The M9 requests are sent by the PC editor (§5.5); a deck may send them too (same rules).

Key kinds: `simple` (one plain action: everything editable) · `template` / `recipe` / `folder` (label, icon and colours;
M13: a plain step list comes in `steps` and can be changed, on/off branches stay in the file) · `generated` (made from OBS scenes: read-only, change it in OBS). A key with a stateful
action gets the manifest's `suggestedState` (e.g. `audio.device.muted('mic')`), so its colour follows the real state.

`GET /img/<sha256>` (deck port) needs the header `Authorization: Kopche <deviceId> <token>`; unknown hash → 404, no or a
wrong token → 401. Pictures live in `%APPDATA%\Kopche\images\`.

### 5.5 PC editor (M8) — local HTTP, not part of the deck protocol

The tray's "Edit keys…" opens `http://127.0.0.1:<editor port>/edit#<secret>` in the PC's browser. The editor port
listens on loopback only (settings.json `editor.port`, 0 = any free port), separate from the deck port; the secret is
new on every agent start. Nothing changes for decks: the page sends the **same `editor` messages** (§5.4) and every
deck gets the new `layout` the same way.

| Request | Answer |
|---|---|
| `GET /edit`, `/edit/app.js`, `/edit/app.css`, `/edit/symbols.ttf`, `/edit/symbols.txt` | the page, the deck's icon font and its icon names |
| `GET /edit/api/state?grid=<cols>x<rows>&locale=<en\|bg>&since=<rev>` | `rev`, `undo` (changes that can be undone), and — unless `since` is the current `rev` — `grid`, `devices[]{deviceId,name,model,grid,online}`, `layout` (a `layout` message built for that grid) |
| `POST /edit/api/editor?locale=` with an `editor` message as the body | its `editor-result` |
| `POST /edit/api/undo?locale=` | an `editor-result`: `data{undone: <op>, undoLeft}`; errors `edit.nothing-to-undo`, `edit.changed-elsewhere` (the layout file changed since — a phone, a hand edit — so the history is dropped rather than lose that change) |
| `GET /edit/img/<sha256>?k=<secret>` | a key picture (for `<img>`, which can't send headers) |
| `GET /edit/api/backups?locale=` | (backups) `points[]{id, created, label, reason, named, kept, fromOtherPc, pc, version}` (newest first), `last{at, kind, what, undo}` (the last restore or import of this run: `undo` = the point made just before it) |
| `POST /edit/api/backups/save` `{name?}` · `/rename` `{id, name}` · `/delete` `{id}` · `/restore` `{id}` | `{ok, …}` or `{ok: false, code, message}` (`backup.not-found`, `backup.locked`, `backup.write-failed`); restore answers `undo` |
| `POST /edit/api/backups/export?points=true|false` | the Export zip (`Kopche-settings-YYYY-MM-DD.zip`) |
| `GET /edit/api/settings?locale=` | (M17) the Settings page: `risky[]{id, name, icon, warning, on}` (the actions that ship turned off, as the agent runs them now; names and warnings in `locale`), `language` (saved in settings.json: `auto`/`en`/`bg`/`ru`), `languageInUse` (the one this run started with), `restartNeeded` (language or port differ), `pid` (changes after a restart). M20: `obs{enabled, host, port, passwordSet, status}` (the password itself is never sent; `status` = connected / not-running / auth-failed / disabled), `startWithWindows` (bool, or null when this copy doesn't manage it), `port` (saved deck port), `portInUse`, `portDefault` (48200) |
| `POST /edit/api/settings` `{twitchApi: {clientId}}` · `{twitchApi: {login: true}}` · `{twitchApi: {logout: true}}` | (M29) the Twitch login for the stream info keys: the Client ID of the person's own Twitch app (letters/digits; a new one logs out), log in (device code: the answer's `twitchApi.code` is typed at `twitchApi.uri`; the page asks again every 3 s until `login` is set), log out. `GET /edit/api/settings` gets `twitchApi{clientId, login, code, uri, error, category, title}` (`login` = the Twitch name when logged in; `category`/`title` = the channel now). Errors `twitch.bad-client-id`, `twitch.no-client-id`, `twitch.failed`. Nothing of it is in backups (`twitch.json`, tokens encrypted for this Windows user) |
| `POST /edit/api/settings?locale=` `{risky: {id, on}}`, `{language}`, M20: `{obs: {enabled?, host?, port?, password?, passwordAuto?}}` (only changed fields are written; Kopche connects to OBS again at once; `passwordAuto: true` removes the saved password so OBS's own setting on this PC is read), `{startWithWindows}` (same setting as the tray tick), `{port}` (1024–65535, used from the next start; `settings.port-busy` when another program listens there; `settings.invalid`, `settings.unavailable`) | the new state as above (`ok: true`), or `{ok: false, code, message}` (`settings.broken` = settings.json can't be read, nothing changed — the message names the line; `settings.unknown`; `settings.write-failed`). Writes only that one value into settings.json (the rest of the file stays as it is); a risky switch works at once (decks get `notice` `actions-changed`), the language after a restart. The PC only: a deck can't turn a risky action on |
| `POST /edit/api/restart?locale=` | (M17) "Restart Kopche", the same as the tray item: `{ok: true}` (the agent quits ~0.2 s later and a new copy with the same start options takes over; this page's address and secret stay the same), or `{ok: false, code: settings.broken, message}` (settings.json has a mistake on line N: nothing restarts) |
| `POST /edit/api/backups/open` (body: a zip) → `POST /edit/api/backups/import?token=&points=` | open checks the file and says what is inside (`token`, `text`, `points`, `converted`; refused: `backup.broken`, `backup.newer`); import puts it back (a "Before import" point first). M21: open also returns `tabs[]{id, name, icon, keys[]{id, label, icon, folderKeys}}` (OBS scene keys are not offered) |
| `POST /edit/api/settings` `{usb: "setup"}` | (M22) downloads Google's adb (the page asked first) and starts the USB cable route; the settings state has `usb{status: off/installed/kopche/downloading/missing, path, version, terms}`; refused: `adb.download`, `adb.unsigned`, `adb.broken`, `adb.write`, `adb.off` |
| `POST /edit/api/settings` `{chat: {twitch}}` | (M27) the Twitch channel the chat tab reads (`""` = none; "MyName", "@myname" and a twitch.tv link all work; `settings.invalid` otherwise). Works at once. The settings state has `chat{twitch, status}` (status as in the `chat` message) |
| `POST /edit/api/backups/obs` `{include, streamFolder?}` · `/restore-obs` `{id}` · `/import-obs?token=` | (M26) "Include OBS scenes and settings" (this PC only, `obs-backup.json`; `backup.no-folder`); the list's points get `obs` (true = it has an OBS part) and `GET /edit/api/backups` gets `obs{include, streamFolder, running, found}`; open answers `obs` too. Putting OBS back answers `config`, `files`, `stream` (counts) and `safetyCopy` (the folder the replaced OBS files went to); refused `backup.obs-running` (OBS must be closed), `backup.no-obs`. Zips: OBS lives under `obs/` (`config/`, `files/<drive>/…`, `stream/`), manifest `obs{streamFolder, files, skipped?}`; never `service.json` (the stream key) or `plugin_config/` |
| `GET /edit/api/backups/pending?token=` | (M21) the file the tray opened for "Add to mine" (same answer as open) |
| `POST /edit/api/backups/merge?token=` `{tabs: {"<tab id>": ["<key id>", …]}}` | (M21) "Add to mine": adds the ticked tabs with their ticked keys (a "Before import" point first; nothing of this PC's layout changes; a taken tab name → "Name (2)", taken ids → new ones, the recipes they use come along in `recipes/imported-<time>.json`, a same-named different recipe → "name-2"); answer `undo`, `tabs[]` (added names), `keys` (count); `backup.nothing` when no tab is ticked. Decks get `notice` `settings-restored` with "Keys were added from a settings file" |

Every `/edit/api/*` call needs the header `X-Kopche-Editor: <secret>` (401 otherwise); a custom header also keeps
other web pages in the browser from calling it. Only changes made in the page can be undone (last 50).

### 5.6 Chat tab (M27)

A profile with `kind: "chat"` is a chat tab: its one page stays empty and the deck draws the chat there instead of
keys. Read only: the deck never writes to the chat. The PC reads the Twitch channel set on the Settings page
(settings.json `chat.twitch`) anonymously (no account, no token) — **only while the layout has a chat tab**.

- After `layout` + `state-snapshot`, a deck whose layout has a chat tab gets `chat` with `replace: true`, the
  `status` and the last 100 lines. New lines follow in batches (at most ~5 a second). A layout without a chat tab gets
  no `chat` messages.
- `status`: `live` · `connecting` · `error` (the PC can't reach Twitch; it tries again after 2, 5, 10, 30, 60 s) ·
  `no-channel` (the deck says where to set it) · `off`.
- A deleted message, a timeout or a ban: `remove: [ids]`. "Clear chat" and a new channel: `replace: true`.
- Emotes: a part with `emote: <id>` is a Twitch emote; the deck fetches `GET /emote/<id>` on the deck port (same
  `Authorization: Kopche <deviceId> <token>` as `/img`). The PC fetches it once from Twitch and keeps it in
  `cache\emotes` (so a phone on a USB cable without internet still sees it); on failure the deck shows `text`.

## 6. Pairing QR payload

```
kopche://pair?v=1&a=<agentId>&n=<url-encoded agent name>&h=192.168.1.20,10.0.0.5&p=48200&s=<pairing secret>
```

| Param | Meaning |
|---|---|
| `v` | QR format version |
| `a` | agent id (UUID) |
| `n` | agent display name (PC name) |
| `h` | comma-separated LAN IPv4 addresses (deck tries each, plus `127.0.0.1` for USB) |
| `p` | port |
| `s` | one-time pairing secret, base64url, 128 bit, valid 5 min, single use |
| `fp` | reserved: TLS certificate SHA-256 fingerprint (future) |

## 7. Examples

```json
{"type":"hello","v":1,"agentId":"6f1c…","agentName":"GAMING-PC","agentVersion":"0.1.0","protocols":[1],"serverTime":1764756000000}
{"type":"auth","v":1,"deviceId":"d-3k9x…","token":"…","appVersion":"0.1.0","protocol":1,"device":{"manufacturer":"motorola","model":"moto g60","sdk":31,"release":"12"},"screen":{"widthPx":1080,"heightPx":2460,"densityDpi":400,"orientation":"portrait"},"transport":"wifi","locale":"bg"}
{"type":"press","v":1,"id":"p-81f2","keyId":"mic","profileId":"work","pageId":"p1","kind":"tap","ts":1764756001234}
{"type":"action-status","v":1,"pressId":"p-81f2","keyId":"mic","status":"pending"}
{"type":"state-update","v":1,"seq":42,"keys":{"mic":{"look":"on"}},"vars":{}}
{"type":"action-status","v":1,"pressId":"p-81f2","keyId":"mic","status":"done"}
```

Full examples per message type: [`schemas/examples/`](schemas/examples/).

## 8. M1 simplification (removed in M2)

Milestone 1 had no pairing: the agent accepted `auth` with any `deviceId` and an empty token. Since M2 every deck must
pair first; `settings.allowUnpaired` is ignored.

## 9. Future hub

The protocol is session-scoped (one deck ↔ one agent) so a hub on the Ubuntu server can sit in the middle as a relay:
deck ↔ hub ↔ agent, each leg speaking this same protocol. The hub would add an optional top-level `route`
field (`{ "agentId": "…", "deviceId": "…" }`) on its agent-facing leg. `route` is **reserved** now: agents and decks must
ignore it. Nothing else changes for the deck.
