# Ideas parking lot

New ideas go here so the current milestone stays focused. Pick from this list one at a time, after asking the user.

## Planned (order set by the user, 2026-12-04) — details in docs/milestones.md
1. ~~**M10 — Russian translation**~~ — built 2026-12-04
2. ~~**M11 — Live tiles**~~ — built 2026-12-04 (+ CPU temperature helper)
3. ✅ **M12 — OBS scenes setup (done):** scene slots set up in one place (PC editor + phone), own slots, Go live / BRB options
4. ✅ **M13 — Editor extras (done 2026-12-05):** copy and paste keys; edit recipe steps in a form; clear a key's action; tabs/pages on the phone
5. ✅ **M14 — User guide (done)** in English, Bulgarian, Russian with screenshots
6. **M15 (optional) — Span mode:** one layout across two phones side by side — **parked** (user, 2026-12-06): has a second phone but doesn't plan to use it; build only if asked
7. Later, when the user says so: publish under GPL-3.0 (licenses checked, see milestones.md)
8. → **M25** (planned 2026-12-06): full side-by-side check of all app/guide strings in en/bg/ru (user found a Bulgarian mistake, 2026-12-06)
9. **M18–M25** (planned 2026-12-06): broken files, grey turned-off keys, more Settings, import merge, USB without adb, mute on stream + create OBS sources, capture tip, text check — see docs/milestones.md

## Parked for a long time
- **Linux agent — someday** (user, 2026-12-09; not started). Phone app and Kopche.Core need no change; a new
  `Kopche.Platform.Linux` replaces Platform.Windows (~3k lines) plus a few Windows bits in Core (AdbSetup signature
  check, Twitch token storage, `.exe`/Windows program names in TabAppsSection, cmd/powershell in `run`).
  Easy: MPRIS media, autostart `.desktop`, launch apps, stats, CPU temp from `/sys` (no helper needed).
  Medium: PipeWire/PulseAudio audio, tray (AppIndicator), pairing window. Hard: key input on Wayland
  (uinput/ydotool, one-time setup) and "follow the app in front" (not exposed on some Wayland desktops).
  Plan: start with "Linux basic" (audio, media, apps, OBS, stats); keys and follow-app later with clear notes per desktop.
  Can be written and built on Windows; real testing needs a Linux desktop. Also: Linux package/release, guide
  en/bg/ru + Linux screenshots. Rough size: 3–5 milestones.
- Optional hub on the Ubuntu server (relay, protocol `route` field already reserved)

## Dropped (user, 2026-12-04)
- ~~AliExpress 20-key macro pad~~ — obsolete, won't be used
- ~~sending to another app~~ — never planned (an older project was only a reference for keeping the connection alive)

- ~~Windows "Do not disturb" from a key~~ (user, 2026-12-06): Windows has no official switch for Focus / Do not disturb; a guide tip (Game/Window Capture) covers it instead (M24).

## Other ideas
- `audio.sound.play` soundboard with output device choice
- Spotify extras (like, shuffle), Home Assistant, Philips Hue, Discord (hotkeys first), Twitch marker/clip — can wait (user, 2026-12-06)
- ~~**Twitch chat on the deck**~~ → M27 (Twitch only). Parked: YouTube and Kick chat in the same tab ("predefined in
  settings" later, user 2026-12-06)
- External monitor brightness via DDC/CI; power plan switch
- Self-signed TLS with fingerprint pinned in the pairing QR
- Light theme for the deck — **parked** (user, 2026-12-06: ok, but not yet)
- Persisted recipe variables (`persist: true` → `vars.json`)
- Subset the Material Symbols font to the icons actually used (APK is ~11 MB bigger than needed) — since M7 the icon picker offers every icon, so subsetting would need icons downloaded on demand
- Agent: write devices.json so a phone's grid choice survives agent restarts (M2/M6)
- Media keys: skip players whose app audio is muted (Riot Client plays a muted video and takes the Play/Pause key)
- ~~OBS scene keys that follow OBS~~ — built 2026-12-03 (`{ "generate": "obs.scenes" }`).
- Editor (after M7): edit recipe steps and template params on the phone; add/rename pages, profiles and folders;
  move a key to another page or into a folder; drag-and-drop instead of hold + tap; undo last edit (`default.json.bak` exists)
- Editor: icon search in Bulgarian (Material Symbols names are English only)
- PC stats for AMD/Intel GPUs (PDH "GPU Engine" counters for load; temperature has no admin-free API)
- ~~Settings button~~ — built 2026-12-05: a gear whose hole is the connection dot (long-press opens Settings).
- Click-volume slider on the deck itself (user expected it there, 2026-12-05) — the user said Settings is fine; only if asked again.

## From writing the user guide (M14, 2026-12-05)

- → M22 **USB without installing adb**: ship Google's `adb.exe` (Apache-2.0) with the PC app, so USB works out of the box.
- ~~**Which app opens which tab** (`autoSwitch`) editable in the PC editor's tab menu, not only in the layout file.~~ Done 2026-12-10 (M34).
- → M20 **OBS password** set in the PC editor instead of editing settings.json by hand. (Risky actions: done in M17.)

## From the overnight brief (2026-12-06) — add, don't build

- ~~**Windows "Do not disturb" from a key**~~ (dropped, see above) (Focus assist on/off, so Teams and Windows pop-ups stay off the stream).
- → M23 **Kopche creates the OBS audio sources for you** (one button: Application Audio Capture for the game, Discord and
  music; Desktop Audio off) instead of the step-by-step guide.
- → M21 **Import: merge instead of replace** (take only some tabs or keys from a file). User 2026-12-08: a possible feature only.
- **Read temperatures from MSI Afterburner / HWiNFO / GPU-Z shared memory** (no admin helper needed when one of them runs).
- → M18 **e2e m7 is flaky in the full run**: the phone sometimes moves to another tab (auto tab by app in front?) just
  before "add a wait step"; make the test pick the key's tab first.

## From "Settings without Notepad" (M17, 2026-12-06)

- → M18 **Kopche starting with a broken settings.json** (e.g. after a hand edit and a PC restart): today it does not start.
  Better: start with the defaults and show the same "mistake on line N" message in the tray.
- → M19 **Grey keys whose action is turned off** on the deck (today only the action list in the key form is grey; a tap on
  such a key says "turned off").
- → M20 **More settings on the Settings page**: OBS connection, Start with Windows, the deck port.
- **OBS backup inside Kopche restore points** (asked 2026-12-06, not built): copy OBS's scene collections
  (`%APPDATA%\obs-studio\basic\scenes\*.json`) and profiles, plus small images the scenes use (size cap). Never the stream
  key (`profiles\*\service.json`). Restore only while OBS is closed; files in other folders/PCs may not match. Opt-in.

## From the stream setup (2026-12-07)

- **Full screen in one move** (user, 2026-12-07): turning the deck's full screen on/off from Settings each time is too
  hard. Wanted: a quick way on the deck itself (e.g. a gesture, a long-press on the tab bar, or a small button).
  Plan with the user before building. Planned 2026-12-08 → M31 (swipe up/down + ⛶ button).
- **"Full screen" key action** (from the M31 talk, 2026-12-08): a key that switches full screen, also usable as a
  step in a multi-step key (e.g. go live + full screen). Needs a phone-side action (protocol change). **Parked** (user, 2026-12-09: the deck already has full screen).

## From the overnight block M30 → M26 → M29 (2026-12-08)

- **Twitch category picker:** the "Twitch: game and title" form takes the game's name as text. A list filled from
  Twitch's category search (like the app lists) would avoid typos.
- **Game mic for Talk:** Windows can't mute one program's mic (tested). If the user wants it: switch the game's input
  device to an unused one while Talk is on (undocumented Windows API, the game may need a restart to follow).
  2026-12-08: the user picked this way (planned for the next session, see docs/STATUS.md "Next session"). Silent
  device: an unused recording device, e.g. a Voicemeeter output or VB-CABLE.
  2026-12-08 spike result: the per-app input switch works (no admin; a program opening "the default mic" afterwards
  gets the silent device and hears nothing), but Fortnite ignores it: its open mic stays on the real device, and even
  after Voice Chat off/on it reopens the real mic. So this way is dropped for Fortnite.
  Whole-mic mute is not an option (the user takes Teams calls while playing: Chrome or a VM via Windows App).
  **New way (tested 2026-12-08 with Fortnite, push-to-talk on F7):** a deck toggle "Game push-to-talk" where Kopche
  holds the game's push-to-talk key. Findings: Fortnite accepts F7 sent with SendInput (its start sound plays);
  Fortnite keeps its mic stream open all the time, so Windows can't show if it is sending: the deck can only show
  "Kopche holds the key" + "game in front". Alt+Tab: Kopche lets go when the game leaves the front and presses again
  when it comes back (start sound heard on each return). Send the key only while the game is in front (F7 = caret
  browsing in Chrome). Talk would let go of it + mute game sound (already does the sound). Not built yet: plan first.
- **Cut-off text on some keys** (user, 2026-12-08): Gaming "Stream he…", "Discord …", "Discord s…", "Cam on s…",
  "Fortnite …"; Стрийм "Twitch:L…", "Twitch:F…". Next session (docs/STATUS.md). Done in M33 (2026-12-08).
- **Tray tooltip mojibake** (user, 2026-12-08): "Kopche â€“ No decks connected". Fixed 2026-12-08 (the source had the garbled dash baked in; a test now guards all texts).
- **Game push-to-talk on a mouse side button** (M32 follow-up): many players bind push-to-talk to Mouse 4 / Mouse 5.
  The key form takes keyboard keys only; holding a mouse button (SendInput XBUTTON) would need its own check (a held
  mouse button may change clicks in the game). Ask first. User 2026-12-08: good idea, not urgent (their side buttons are used in games).
- **"Put back OBS" from the tray** after a reinstall (today: PC editor → Restore points, or Import → the file). User 2026-12-08: worth it, later.

- ~~(2026-12-09) Warn in the key form / guide when a "send keys" shortcut uses F11: games like Fortnite switch full screen on F11 even with Ctrl/Shift held (seen with a Discord deafen shortcut).~~ Done 2026-12-09 night.

- ~~(2026-12-09 night) **HyperOS rotation lock**: with the phone's rotation lock on, picking Portrait in Kopche moves the
  phone's own lock to portrait, so a later "Auto" stays upright until the person turns the lock (seen in e2e m6). A
  guide note in settings.md ("This screen → Orientation") could say so.~~ Done 2026-12-10 (guide note).

## From M34 (2026-12-10)

- **Test tool `tools/foreground.ps1 -Minimize`**: it means to hand the front to the taskbar with
  `FindWindow("Shell_TrayWnd", $null)`, but PowerShell passes `$null` as "" to Windows, so the taskbar is never found
  (use `[NullString]::Value`). The m6 auto-profile checks pass anyway; fix only together with a full m6 run.
