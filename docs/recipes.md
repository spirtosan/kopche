# Kopche — Layouts, Keys and Recipes

All of this is plain JSON in `%APPDATA%\Kopche\`, hot-reloaded on save. Schemas:
[`schemas/config/layout-file.schema.json`](schemas/config/layout-file.schema.json),
[`schemas/config/recipe-file.schema.json`](schemas/config/recipe-file.schema.json).
Examples: [`/config-examples`](../config-examples).

The agent turns these files into the render-ready `layout` message ([protocol §5](protocol.md#5-messages)) for each
device. The deck never sees recipes, only labels, icons and looks.

---

## 1. Layout file

`layouts/<name>.json` — one or more profiles. Each device uses one layout (chosen in `devices.json`, default `default`).

```json
{
  "name": "default",
  "profiles": [
    {
      "id": "work",
      "name": { "en": "Work", "bg": "Работа" },
      "icon": "work",
      "autoSwitch": { "processes": ["Teams.exe"] },
      "pages": [
        { "id": "p1", "keys": ["mic", "speakers", "mute_both", "work_mode", { "key": "apps", "pos": [2, 4] }] }
      ],
      "folders": [
        { "id": "apps", "name": { "en": "Apps", "bg": "Програми" }, "keys": ["teams", "outlook", "browser"] }
      ]
    }
  ],
  "keys": {
    "mic": { "template": "mic-toggle" },
    "apps": { "label": { "en": "Apps", "bg": "Програми" }, "icon": "apps", "folder": "apps" }
  },
  "placements": {}
}
```

### 1.1 Placing keys on different grids

Each deck picks its own grid (3×5, 4×6, 5×3 …), so the layout does not hard-code positions by default:

1. Keys in a page are **flowed** in order, left→right, top→bottom, into the device's grid.
2. A key may be **pinned** with `"pos": [col, row]`; pinned keys are placed first, flowed keys fill the gaps.
3. If a page has more keys than cells, the overflow continues on an automatic extra page (`p1.2`, `p1.3` …).
4. Folder pages always reserve the **back key** at `backPos` (default `[0, 0]`), on every grid.
5. Per-device overrides go into `placements[deviceId][pageId][keyId] = [col, row]` (hand-written; the M7 editor moves keys by
   swapping their order in the page, so a move shows on every grid).
6. **Scene keys (M12b):** an entry `{ "generate": "obs.scenes" }` in a page's `keys` is a one-time seed: as soon as
   OBS's scenes are known, Kopche replaces it in the layout file with one normal key per scene, in the same squares
   (ids `obs-scene-<uuid>`). From then on they are ordinary keys: move, delete, rename, recolour. A new OBS scene adds no
   key and OBS's order does not move keys; Edit keys → **OBS scenes** has a tick per scene ("key on the deck": on = a
   key in the next free square of the open tab, off = its key goes). A scene renamed in OBS (also while Kopche was
   closed) is followed in the keys; one deleted in OBS turns its key grey with a "!" badge (state
   `obs.scene.live('<scene>')`, badge `obs.scene.warning('<scene>')`), and "OBS scenes" lists it with "Remove". The last
   known scene list is kept in `obs-scenes.json` (slots are in `obs-slots.json`). Optional `"template": "<recipe>"`
   on the entry: the keys are made from that recipe with the param `scene`.

### 1.2 Auto profile switching

`autoSwitch.processes`: when one of these processes comes to the foreground, decks that have
`autoProfile: true` (per device, default false = Off since 0.7.0; the app's settings "Follow the app in front") switch to this profile. Names match with or without `.exe`, in any case; a deck opened while such an app is in front starts on its profile. "Revert" goes back to the deck's first tab. When the process leaves the foreground the deck
stays where it is (no flicker when alt-tabbing) unless the profile sets `"autoSwitch": { …, "revert": true }`. Each deck can override this in its settings ("Follow the app in front": Off / Switch and stay / Switch and go back = `device-settings.autoProfileBack`).
Manual navigation always wins until the next foreground change. The list is edited in the PC editor (tab right-click → "Opens when…", editor section `tabs.apps`, M34).

## 2. Key definition

| Field | Type | Meaning |
|---|---|---|
| `template` | string | start from a named recipe/template in `recipes/*.json`; other fields override it |
| `params` | object | values for `$param` placeholders in the template |
| `label` | string or `{en,bg,…}` | text under the icon |
| `icon` | string | Material Symbols name, or a file in `images/` (`"img:album.png"` → hashed when sent) |
| `looks` | `{on,off,error,unavailable}` | colour/icon/label per look (see [ux §2](ux.md#2-colour-tokens)) |
| `state` | expression | decides `on`/`off` look and which branch runs (see §3) |
| `actions` | steps | stateless key: always runs these |
| `on` / `off` | steps | stateful key: runs `on` when state is currently false, `off` when true |
| `longPress` | steps | alternative recipe on long-press |
| `folder` | id | opens a folder (deck-local, no recipe) |
| `dynamic` | object | live label/icon/image/badge/value from state, e.g. `{ "label": "media.title", "image": "media.art" }`; `value` makes the key a live tile (`{ "value": "clock.time" }`); `look` (M32) picks another look while the key is on or off, e.g. `{ "look": "game.ptt.look('games|Pause')" }` gives `"paused"` (anything other than `on` / `off` / `paused` = the usual look) |

Default looks when a key has `state` but no `looks`: `off` = neutral, `on` = `red` for `*.muted`/`obs.recording`/
`obs.streaming`, `green` for `app.running`, `amber` otherwise. `unavailable` is always grey with a small slash.
`paused` (M32, only through `dynamic.look`) uses the key's `looks.paused`; a deck falls back to the `off` look's colour
when the key has none.

## 3. State expressions

A tiny, side-effect-free language, evaluated by the agent whenever one of its inputs changes.

```
expr    := or
or      := and ( "||" and )*
and     := not ( "&&" not )*
not     := "!" not | cmp
cmp     := value ( ( "==" | "!=" | "<" | "<=" | ">" | ">=" ) value )?
value   := literal | stateRef | "$" name | "(" expr ")"
stateRef:= name ( "." name )* ( "(" literal ")" )?      e.g. audio.mic.muted, app.running('obs64.exe')
literal := 'single-quoted string' | number | true | false | null
```

Examples: `audio.mic.muted`, `audio.mic.muted && audio.speakers.muted`, `obs.scene == 'BRB'`,
`audio.group.muted('work')`, `app.running('AutoHotkey64.exe')`, `audio.volume.speakers >= 50`.

- A bare value is truthy if it is `true`, a non-zero number or a non-empty string.
- If any referenced provider is **unavailable** (OBS not running, no headset), the whole expression is `unavailable`
  → grey key, and a tap still runs the `on` branch (which will usually fail with a clear error).
- Unknown state refs are a config error (reported at load time, key shown as `error` look with "config" badge).

### 3.1 Live tile values (M11)

Used in `dynamic.value` (big text on the key) or as `state`. Texts are made on the PC; the deck only shows them.

| State | Gives | Notes |
|-------|-------|-------|
| `clock.time` / `clock.time12` / `clock.date` | `"14:05"` / `"2:05 PM"` / `"04.12"` | the PC's clock, once a minute |
| `timer.left('name\|min\|sec')`, `timer.running('name')`, `timer.done('name')` | `"4:59"`, bool, bool | started by `timer.toggle` |
| `stopwatch.time('name')`, `stopwatch.running('name')` | `"1:02:03"`, bool | `stopwatch.toggle` |
| `counter.value('name')` | number | `counter.add`; kept in `counters.json` |
| `pc.cpu` / `pc.ram` / `pc.gpu` / `pc.gpu.temp` / `pc.cpu.temp` | number | GPU = NVIDIA only (nvml); CPU temperature = Kopche.Sensors helper (one UAC prompt on first use), else unavailable |
| `pc.show('cpu'\|'ram'\|'gpu'\|'gpu-temp'\|'cpu-temp')`, `pc.hot('…')` | `"12%"` / `"85°"`, bool | hot: cpu/ram > 90, gpu > 95, gpu-temp > 80, cpu-temp > 85 |
| `obs.stream.time`, `obs.record.time` | `"12:34"` or null | null while not live / not recording (pauses not counted) |
| `media.art` | picture hash or null | album art of what plays; use in `dynamic.image` |
| `phone.battery('<deviceId>')`, `phone.charging(…)`, `phone.show(…)`, `phone.low(…)` | number, bool, `"87%"`, bool | from the deck's `device-status`; low = ≤ 20 % and not charging; unavailable while that deck is away |

## 4. Steps

Every step is an object with `do` (the action id) plus that action's parameters (from the plugin manifest).

Common optional fields on any step:

| Field | Default | Meaning |
|---|---|---|
| `name` | — | label used in progress/error text ("Switch to Starting soon") |
| `timeoutMs` | action default (5000) | fail the step if it takes longer |
| `continueOnError` | `false` | log and continue instead of stopping the recipe |

### 4.1 Flow steps (built in)

| Step | Parameters | Meaning |
|---|---|---|
| `wait` | `ms` | pause (cancellable; from 2 s on, the progress text counts down once a second: "Starting soon… 45s") |
| `remember` | `name`, `value` (expression) | store a variable; read later as `$name`. Here `name` is the variable, not a progress label |
| `if` | `cond` (expression), `then` (steps), `else` (steps, optional) | branch |
| `recipe` | `name`, `params` | run another named recipe inline |
| `profile.switch` | `profile`, `devices` (`"this"` default, `"all"`, or ids) | switch the deck(s) to a profile |
| `page.switch` | `page`, `devices` | switch page |
| `folder.open` / `folder.back` | `folder` | open a folder / go back on the pressing deck (`folder.back` from a recipe: not yet, M6) |

### 4.2 Variables

- `$name` inside any string parameter is replaced by the variable's value (`"scene": "$prev"`).
- `$param` inside a template is replaced from the key's `params`.
- Variables are global to the agent, persist in memory until restart (later: optional `persist: true` → `vars.json`).
- `remember` values are expressions: `"value": "obs.scene"` stores the **current** scene name; `"value": "'Main'"` stores the literal.
- Variables are pushed to decks in `vars` (diagnostics, tiles).

## 5. Running a key

1. Deck sends `press` (`tap` or `long`).
2. Agent replies `action-status: pending` immediately.
3. Agent picks the steps:
   - `long` + key is running → cancel the run (`cancelled`).
   - `long` + `longPress` defined → `longPress` steps.
   - `on`/`off` defined → evaluate `state` now: false/unavailable → `on`, true → `off`.
   - otherwise `actions`.
4. A key has **at most one run** at a time. A tap on a running key is ignored (deck gives a soft "busy" tick);
   long-press cancels.
5. Multi-step runs send `running` with `step`/`steps`/`text` at each step; single-step runs may skip it. Steps
   inside `if` / `recipe` report under their top-level step number (the deck shows "2/5" for the whole recipe).
   Nesting deeper than 8 (a recipe calling itself) fails with `recipe.too-deep`.
6. First failing step → `error {step, action, code, message}`, recipe stops (unless `continueOnError`). The key
   shows the `error` look for 3 s, deck double-buzzes and shows the message as a toast.
7. Finish → `done`. Recipes with ≥ 2 steps trigger the "recipe finished" haptic.
8. Key looks change only via `state-update` (truth rule). A stateless key (no `state`) never changes look.

**Dry-run:** steps are resolved (variables substituted, expressions evaluated) and logged as
`DRYRUN step 2/5 obs.stream {action:start}`, plugins are not called, each step "succeeds" after 0 ms (`wait` is
skipped). Status messages are sent exactly as in a real run so the deck behaves identically.

## 6. Recipe/template files

`recipes/<name>.json` — named templates that keys can use with `"template"`.

```json
{
  "recipes": {
    "mic-toggle": {
      "label": { "en": "Mic", "bg": "Микрофон" },
      "icon": "mic",
      "state": "audio.mic.muted",
      "looks": { "on": { "color": "red", "icon": "mic_off", "label": { "en": "Muted", "bg": "Заглушен" } } },
      "on":  [{ "do": "audio.mute", "device": "mic", "value": true }],
      "off": [{ "do": "audio.mute", "device": "mic", "value": false }]
    }
  }
}
```

### 6.1 Ready-made templates shipped in `config-examples/recipes/`

| Template | What it does |
|---|---|
| `mic-toggle`, `speakers-toggle` | mute/unmute default mic / speakers; red when muted |
| `mute-both` | mutes mic + speakers; red when **both** muted; pressing when only one is muted mutes both |
| `work-mode` | mutes every app **not** in the `work` group, sticky for apps that start later; red while active |
| `group-mute` | mute/unmute one named group (`$group`) |
| `launch-work-apps` | launches several apps one after another (300 ms apart), skips those already running |
| `app-toggle` | `$exe` running → close it, else launch; green while running (e.g. an AutoHotkey script) |
| `go-live`, `brb` | streaming with the scene roles from `settings.json` `obs.roles` (starting / main / brb / ending); go live = starting scene → stream → mic on (then switch scenes yourself); stop = ending scene (if chosen, 10 s) → stop |
| `media-playpause` | play/pause with now-playing title on the key |
| `obs-scene` | one OBS scene (param `scene`); for all scenes use `{ "generate": "obs.scenes" }` |
| `shutdown-pc`, `sleep-pc` | HOLD to shut down (10 s, hold again to cancel) / sleep; need `plugins.enabled` |
| `screenshot` | tap: snip; hold: whole screen to PicturesScreenshots |
| `webhook` | `http.request` POST to `$url` |

## 7. Validation and errors

- All files are validated against the schemas at load. Invalid file → last good version stays active, tray shows a
  warning, the log names the file, line and problem.
- Cross-checks after schema validation: unknown template, unknown action id, params not matching the action manifest,
  unknown state ref, duplicate key ids, folder ids that don't exist. All reported together, not one by one.
