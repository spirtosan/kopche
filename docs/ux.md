# Kopche — Deck UX Spec

The deck should feel like a calm, physical button box: big keys, instant feedback, honest state.

---

## 1. Screens

| Screen | Purpose | M |
|---|---|---|
| **Connect** (M1) | enter IP:port manually; later replaced by Pair | M1 |
| **Pair** | scan QR (ZXing), or pick a PC found by mDNS (then scan/enter code), or manual IP | M2 |
| **Deck** | the keys (main screen, full screen) | M1 |
| **Settings** | grid, orientation, profiles shown, haptics, sounds, screen-off, dedicated mode, language | M1 (basic) → M6 |
| **Diagnostics** | transport (Wi-Fi/USB), agent name + version, RTT, state seq, last 20 events, "copy log" | M2 |
| **Make this deck reliable** | OEM battery/autostart guidance with deep links (Huawei, Xiaomi, MediaTek) | M6 |
| **Edit mode** | add/move/edit keys, action picker, forms from the manifests, icon search + pictures (§4a) | M7 |
| **PC editor** | the same editor in the PC's browser: drag and drop, right-click, keyboard, undo (§4b) | M8 |

Settings/Diagnostics are reached by a **long-press on the gear** (top corner), so a stray tap never leaves the deck. The gear's hole is the connection dot (green connected, amber connecting, red offline); one button, not two dots (user, 2026-12-05). Until Settings is opened once on a phone, a small "Hold for Settings" hint sits left of the gear (in the top bar, in place of the USB / Wi-Fi label, never over keys); a quick tap on the gear shakes it (first tester, 2026-12-05).

## 2. Colour tokens

Dark theme by default (light theme optional later). Background `#0E0F12`, key surface `#1C1E24`, key radius 18 dp,
key gap 10 dp, label 13–15 sp (auto-shrink, 2 lines max), icon 40–56% of key height.

| Token | Hex (dark) | Meaning |
|---|---|---|
| `neutral` | `#1C1E24` surface, `#E6E8EE` content | off / normal |
| `red` | `#E5484D` | live, muted, recording |
| `green` | `#30A46C` | healthy, on air, running |
| `amber` | `#F5A524` | active selection (current scene, active profile) |
| `blue` | `#3E63DD` | info, navigation |
| `purple` | `#8E4EC6` | custom |
| `grey` | `#3A3D45` surface, `#7C808A` content | disconnected / unavailable |

A coloured look fills the key with the colour at ~85% and uses white content. Contrast ≥ 4.5:1 for labels.

## 3. Key visual states

| State | Look |
|---|---|
| normal | per `looks[look]` |
| **pending** (tap sent, waiting for agent) | thin animated ring around the key (≈ "sending"); look unchanged |
| pending > 2 s without ack | ring turns amber with a small `!` |
| **running** (multi-step recipe) | progress ring (step/steps) + small step text under label |
| **error** | key flashes red for 3 s + toast with the message ("Step 2: OBS is not running") |
| **unavailable** (provider down) | grey, small slash over icon, still tappable |
| **disconnected** | all keys grey at 40% opacity, banner "Connecting to GAMING-PC…" + transport icon; taps give an error buzz, nothing is sent |
| folder key | dashed 1.5 dp border |
| back key | `arrow_back`, always at `backPos` |

## 4. Navigation

- **Profiles**: tabs at the top (max 3 visible; the rest in an overflow menu). Tab bar can be hidden in dedicated mode.
- **Pages**: horizontal swipe, page dots at the bottom.
- **Folders**: open on tap (local, instant), back key always at the same position. Swipe does not leave a folder.
- **Long-press** (450 ms): the key's second action, or cancel a running recipe. A subtle fill animation shows the
  long-press progress so it is discoverable.
- Agent can navigate the deck (`navigate` message) for `profile.switch` and auto profile switching.

## 4a. Edit mode (M7)

- Opened from Settings → **Edit keys** (so it can't be entered by a stray touch). A blue banner under the tabs says what
  to do and has **Add key** and **Done**. System Back leaves edit mode.
- Keys don't run in edit mode. **Tap** a key → key form. **Hold** a key → it gets an amber frame; tap another key to
  swap places, or an empty cell to move it to the end of the page. Empty cells show **+** (tap → new key on this page).
  The back key of a folder still closes the folder.
- **Key form** (full-screen dialog, all of it scrolls): live preview, Name, Icon (Choose icon), Colour, Colour when on
  (only for keys with an on/off state), What it does. Buttons: Delete (tap twice), Move, Cancel, Save.
  - Simple keys: **Choose an action** lists the PC's actions by category (from the plugin manifests, in the deck's
    language); actions turned off on the PC are greyed. The fields come from the manifest: choices → chips, yes/no →
    switch, numbers → number keyboard, text → text field; fields with `optionsFrom` get **Choose…**, a list read from the
    PC right now (audio devices, apps, running apps, OBS scenes/inputs…), with typing still allowed.
  - Picking an action fills an empty name and icon from it.
  - Keys made from a ready-made recipe, multi-step keys and folder keys: name, icon and colours can be changed; the
    steps are shown as text only. OBS scene keys made by `generate` can't be edited (they follow OBS).
- **Icon picker**: common icons first, search over all Material Symbols names (English), **Use a picture** (Android
  photo picker → shrunk to 256 px on the phone → stored on the PC), **No icon**.
- Nothing changes on the deck by itself: Save sends the change to the PC, the PC writes the layout file and every deck
  gets the new layout. Errors (offline, PC didn't answer, bad value) show in red in the form.


## 4b. PC editor (M8)

- Tray icon → **Edit keys…** (or double-click the icon) opens the editor in the PC's browser. It edits the same layout
  as the phone; every change appears on every deck within about a second, and changes made on a phone appear in the page.
- Top bar: **Screen** (draw the grid like one of the paired phones, or a phone / small tablet / big tablet size) and
  **Undo**. Below: the tabs (profiles), the pages of the tab, then the grid.
- **Click** a key → the form opens on the right. **Click an empty square** → new key there (it goes to the first free
  square of the page, like on the phone). **Drag** a key onto another → they swap; onto an empty square → to the end.
  **Right-click** → Edit / Open folder / Delete. **Double-click** a folder key → its keys; **Back** returns.
- Keyboard: **Delete** removes the selected key (no "are you sure": Undo brings it back), **Ctrl+Z** undoes,
  **Enter / Ctrl+S** saves the form, **Esc** closes it.
- The form has the same fields and rules as the phone's (§4a): name, icon (common icons, search, **Picture** — also by
  dropping or pasting an image, shrunk to 256 px — **None**), colour, colour when on (on/off actions only), what it does
  (search box + list by category; fields from the manifest; lists from the PC as suggestions while typing).
- **Undo** goes back one PC change at a time (up to 50). If a phone or a hand edit changed the keys meanwhile, undo
  stops with a message instead of throwing that change away.
- **Tabs, pages, folders (M9):** **+** after the tabs = new tab (name + icon); **+ Page** after the pages = new page;
  **New folder** (right of the "where" line) = a folder key on this page. Right-click a tab or a page → rename (tabs: name
  and icon), move left / right, delete (asks first; Ctrl+Z brings it back). The last tab / page can't be deleted. Keys
  that did not fit on a page show as "Page 1 (2)": the same page in the file, not editable on its own.
- **Moving keys elsewhere (M9):** drop a key on a tab or a page button → it goes to the end of that page; drop it on a
  folder key → into that folder; right-click → **Move to…** lists every page and folder. A folder key stays in its own
  tab. Renaming a folder key renames the folder; deleting it removes the folder with the keys only it had.
- With more than 3 tabs the page reminds that a phone shows up to 3 (chosen on the phone: Settings → This screen).
- Phone form (M9): a picked entry shows by name ("Calculator") and is locked: tap it for the list again, × empties it
  (typing over it used to save the edited name as plain text, which opened nothing). While typing, matching names show
  under the box; the list icon in the box opens the whole list. A typed program name still works (the PC looks it up).
- If the agent stops, a red bar says so and the page comes back by itself; after an agent restart the page asks to be
  opened again from the tray (its secret changed).

## 5. Haptic language

Configurable: on/off and intensity (low / medium / high). Implemented by driving the `Vibrator` directly:
`VibrationEffect.createPredefined` (API 29+) where a matching effect exists, waveforms otherwise. `View.performHapticFeedback`
is **not** used: HyperOS drops some of those constants for apps (found on the Redmi, 2026-12-03). The constants column
below is kept as a reference for how each event should feel.

| Event | Pattern | API 30+ constant | Fallback (`VibrationEffect`) |
|---|---|---|---|
| press (tap down) | short tick | `CONFIRM`/`KEYBOARD_TAP` (`VIRTUAL_KEY` < 30) | one-shot 12 ms |
| long-press recognised | firm click | `LONG_PRESS` | one-shot 30 ms |
| toggle **on** confirmed (state → on) | two quick ticks rising | `TOGGLE_ON` (API 34) else `CONFIRM` | waveform [0, 15, 60, 25] |
| toggle **off** confirmed (state → off) | one soft tick | `TOGGLE_OFF` (API 34) else `CLOCK_TICK` | one-shot 10 ms, low amplitude |
| error | double buzz | `REJECT` (API 30) | waveform [0, 40, 60, 40] |
| recipe finished (≥ 2 steps) | longer buzz | `GESTURE_END` | one-shot 120 ms |
| busy (tap on running key) / disconnected tap | single dull buzz | `REJECT` | one-shot 40 ms low |

Toggle feedback fires on the **state-update** that confirms the change (truth rule), not on the tap.
State changes caused by something else (headset button) give no haptic — only the visual change.

## 6. Sound feedback

SoundPool, preloaded at start, short OGG files (< 150 ms, < 20 KB) in `res/raw/`, original/CC0 sounds.

| Event | Sound |
|---|---|
| press | soft click (`click.ogg`) |
| toggle on | higher two-note blip (`on.ogg`) |
| toggle off | lower single blip (`off.ogg`) |
| error | short low double tone (`error.ogg`) |
| recipe finished | soft chime (`done.ogg`) — optional, off by default |

Settings: sounds on/off, volume (0–100 %, separate from media volume), "silent when phone is on silent/vibrate"
(default **off**: a deck should click even when the phone is on vibrate). Plays on the media/game stream (`USAGE_GAME`),
not the system stream, because Android mutes the system stream in vibrate/silent mode.

## 7. Screen behaviour

- `FLAG_KEEP_SCREEN_ON` while the Deck screen is visible.
- **Fake screen-off** after N minutes without touches (setting: off / 1 / 2 / 5 / 10 / 30 min, default 5):
  full black overlay, `window.attributes.screenBrightness = 0.0` (min), optional dim clock (moves every minute,
  burn-in care) or dim key outlines.
  - **The first touch only wakes** (restores brightness, removes overlay) and is consumed — it never reaches a key.
  - Optional **wake on events**: OBS recording/stream starts, a key turns red, a recipe error (setting per event type).
  - On OLED (P20 Pro) this is effectively off. Real screen-off is not used (touch stops working).
- **Burn-in care (OLED)**: in normal mode the whole grid shifts by up to 2 px every 3 minutes (setting, default on for
  OLED-detected devices, off otherwise).

## 8. Dedicated-device mode

Optional, per phone:
- Start on boot (`BOOT_COMPLETED` receiver → launch deck activity; documented as best-effort on Huawei/Xiaomi).
- Immersive full screen (hide system bars, swipe to reveal).
- Screen-pinning guidance (how to pin the app in Android settings).
- "Make this deck reliable" screen per vendor (`VendorProfile` by `Build.MANUFACTURER` + package probes):
  - **Huawei (EMUI)**: App launch → Kopche → manage manually: Auto-launch, Secondary launch, Run in background;
    battery optimisation off. Deep links tried in order (each in try/catch, text fallback).
  - **Xiaomi (HyperOS/MIUI)**: Autostart permission in Security app + battery "No restrictions".
  - **MediaTek budget (Umidigi)**: DuraSpeed off (`com.mediatek.duraspeed`), background management.
  - **Standard (Moto G60)**: battery optimisation exemption only. The G60 is the reference device: OEM fixes must
    never regress it.

## 9. Language

English, Bulgarian and Russian (M10): `values/strings.xml` + `values-bg/` + `values-ru/`, no hardcoded UI strings
(lint rule `HardcodedText` as error; `StringsTest` checks every language has every text with the same placeholders).
App language follows the system; on Android 13+ it can be changed for Kopche alone in Android Settings → Apps →
Kopche → Language (`res/xml/locales_config.xml`). Leaving for Android settings disconnects the deck, so it comes
back with the new `auth.locale`. Key labels, action names and PC error texts come from the agent, already localized
using `auth.locale` (unknown languages → English).

PC side: tray (`Strings*.resx`) and the PC editor page follow Windows / the browser, or settings.json `"language"`
(`auto`, `en`, `bg`, `ru`; read at agent start, reaches the editor page as `?lang=`). Localized config texts are
`{ "en": …, "bg": …, "ru": … }`; the shipped examples have all three. Adding a language: `values-xx`, `locales_config.xml`,
`Strings.xx.resx`, the `Lang` class and its text tables (Kopche.Core), the manifests, the editor page's `TEXT`, the
examples, and the language tests (`LanguageTests`, `StringsTest`).

## 10. Logging

Everything noteworthy goes to logcat tag **`Kopche`** in a greppable format, e.g.:

```
Kopche: CONN state=connected transport=usb agent=GAMING-PC rtt=4ms
Kopche: PRESS id=p-81f2 key=mic kind=tap
Kopche: STATUS press=p-81f2 status=pending
Kopche: STATE seq=42 keys=mic:on
Kopche: RENDER key=mic look=on pending=false
```

E2E tests rely on these lines ([testing §6](testing.md#6-end-to-end-on-real-phones)). The last 20 events are also shown on the
Diagnostics screen.
