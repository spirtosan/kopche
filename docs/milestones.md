# Kopche — Milestones

Each milestone ends with **something visible on a phone**, all automated tests green, and a ≤ 5-item
"please try this" list for the user. New ideas during work go to [`IDEAS.md`](../IDEAS.md), not into the current milestone.

Legend: ☐ todo · ☑ done · `[PROTOCOL CHANGE]` touches agent and deck.

---

## M0 — Specs and repo ☑

- ☑ Private GitHub repo `kopche`, monorepo layout, MIT license, `.gitignore`, README, IDEAS, CHANGELOG
- ☑ Docs: architecture, protocol, schemas (+ examples, invalid fixtures, config schemas), plugins, recipes, ux, testing, milestones
- ☑ Example configs (layout, recipe templates, settings, audio groups) validating against schemas
- ☑ CI: schema validation workflow

**Done when:** docs reviewed and approved by the user.

## M1 — First touch ☑

- ☑ Install .NET 10 SDK; agent solution skeleton (Core, Agent, tests — Platform.Windows arrives with audio in M3); tray icon with Quit + "Open logs"
- ☑ WebSocket server `/deck` on 48200, `hello`/`auth` (allowUnpaired), sends static `layout` + `state-snapshot` from `config-examples`
- ☑ `press` → log + `action-status: pending` → `done` (no real actions yet)
- ☑ Test endpoint (`/test/health`, `/test/events`) + dry-run flag
- ☑ Android project (Compose, minSdk 26, en/bg strings), Connect screen (manual IP, remembered), Deck screen renders the grid from `layout`
- ☑ Tap → haptic tick + click sound → `press` → pending ring → cleared on `done`
- ☑ Keep screen on; ping/pong 3 s / 2 s; grey keys when disconnected; simple backoff reconnect
- ☑ Schema validation in both test suites; CI builds agent + APK
- ☑ `tools/devices.ps1`, `tools/e2e.ps1` (builds + installs too) (tap → agent saw it → ack → re-render)

**Visible:** phone shows a 3×5 grid of keys; tapping one clicks, buzzes, shows a ring, and the PC tray log shows the press.
**Done when:** E2E passes on the Redmi; user confirms the tap feels OK.

## M2 — Connection done right ☑ `[PROTOCOL CHANGE]`

- ☑ Pairing: tray "Pair a phone" QR window, one-time secret, `pair-request`/`pair-ok`, token encrypted with an Android Keystore key; `allowUnpaired` removed
- ☑ Device registry (`devices.json`, token hashes, grid per device) + remove from tray; stale-socket replacement (4409)
- ☑ mDNS advertise (agent) + NSD discovery (deck) with "found on this network" list. Manual IP was dropped: pairing needs the QR secret, and the PC is found by QR addresses, last address, mDNS or USB
- ☑ USB: agent runs `adb reverse` automatically (adb track-devices); deck prefers USB, falls back to Wi-Fi and switches back within ~10 s
- ☑ Liveness: pong-timeout hard fallback, handshake deadline as connect guard, NetworkCallback + mDNS kick the reconnect; seq + `resync` (separate 60 s watchdog not needed: the single event loop has deadlines for everything)
- ☑ Diagnostics screen (connection, transport, address, ping, PC, device id, state #, mDNS results, last 20 events)
- ☑ Pairing also works from a `kopche://pair?…` link (phone camera app or tests)
- ☑ E2E (25 checks): pair, tap, restart, Wi-Fi only, USB back, Quit, revoke, re-pair

**Visible:** scan QR once, phone connects by itself every time (USB or Wi-Fi), shows how it's connected.

## M3 — Real actions + truth ☑

- ☑ `IAudioService` (Core Audio, event-driven): `audio.mute`, `audio.volume`, `audio.device.switch`, `audio.app.*`, `audio.group.*` (sticky), apps-seen catalog
- ☑ Expression evaluator + state store + key looks from state (config errors show as an `error` key with a `config` badge)
- ☑ `media.*` with now-playing (album art waits for custom images, M6), `app.launch` / `app.close` / `app.running`, `url.open`, `file.open`, `system.lock`
- ☑ Pending → confirmed flow end-to-end (state-update is sent before `done`); toggle haptics/sounds fire on confirmed state
- ☑ Dry-run mode in tray; E2E uses it
- ☑ Ready-made keys: mic, speakers, mute both, work mode, launch work apps, AHK toggle
- ☑ E2E (33 checks): real mic mute from the phone, mute from outside Kopche (`tools/mic.ps1`) → red < 1 s, dry-run lock / start work

**Visible:** mic key turns red when muted from the phone **and** when muted with the headset button.

## M4 — OBS

- ☑ obs-websocket v5 client (auth, events, reconnect), all `obs.*` actions and live state
- ☑ "OBS not running" → keys grey/unavailable, clear errors
- ☑ Fake OBS server integration tests

**Visible:** scene keys show the current scene in amber; record key goes red when OBS records (even if started in OBS).

## M5 — Recipes

- ☑ Multi-step engine: `on`/`off`, `actions`, `longPress`, `$variables`, `remember`, `if`, nested `recipe`, timeouts
- ☑ Progress (`running` step/steps), error with failing step, cancel by long-press
- ☑ `run`, `http.request`, `keys.send`, `text.type`, `clipboard.set`, `system.*` (opt-in for risky ones)
- ☑ Templates: go-live, brb, launch-work-apps

**Visible:** "Go live" key shows step 2/5 progress; a failing step flashes red with the reason.

## M6 — Layouts and comfort

- ☑ Per-device grid/orientation/profiles in app settings (`device-settings`), flow placement on any grid
- ☑ Profiles (tabs), pages (swipe), folders (back key fixed)
- ☑ Auto profile switching by foreground app (per device opt-out)
- ☑ Fake screen-off with wake-only first touch, wake on events, OLED shift
- ☑ Dedicated-device mode + "Make this deck reliable" OEM screen
- ☑ Haptic intensity + sound settings; en/bg complete (no missing strings check in CI)

**Visible:** each phone has its own grid; Fortnite in front → Gaming profile on the main deck.

## M7 — Editor `[PROTOCOL CHANGE]`

- ☑ Edit mode on the deck: add/move/delete keys, edit label/icon/colour
- ☑ Plugin picker + forms generated from manifests (incl. `optionsFrom` choice lists from the PC)
- ☑ Icon picker (Material Symbols search) + custom image upload (`img:<sha256>`, served by the agent with the device token)
- ☑ Saved to agent config files (hot-reload pushes to all decks; previous file kept as `default.json.bak`)
- ☑ Auto profile per deck: Off / Switch and stay / Switch and go back (`device-settings.autoProfileBack`)

Not in M7: editing recipe steps or template params on the phone (shown read-only), adding pages/profiles/folders,
moving keys between pages. See IDEAS.md.

**Visible:** create a new working key on the phone without touching the PC.

## M8 — PC editor

- ☑ Editor page served by the agent on a loopback-only port with a per-start secret; tray "Edit keys…" + double-click
- ☑ Grid drawn like any paired phone (or phone / small / big tablet sizes), tabs, pages, folders
- ☑ Click to edit, click an empty square to add, drag and drop to swap, right-click menu, Delete key, Esc / Enter / Ctrl+S
- ☑ Same form as the phone: actions from the manifests, lists from the PC, icon search, pictures (file, drop, paste)
- ☑ Undo (Ctrl+Z, last 50 PC changes; never overwrites a change made on a phone meanwhile)
- ☑ Live: changes reach every deck in ~1 s; phone edits show up in the page

Not in M8: adding/renaming pages, profiles and folders; moving keys between pages; editing recipe steps (IDEAS.md).

**Visible:** make and arrange keys from the PC with mouse and keyboard; the phone follows at once.

## M9 — Editor extras `[PROTOCOL CHANGE]`

- ☑ Tabs: add (name + icon), rename, change icon, reorder, delete (keys only there go too; the last tab stays)
- ☑ Pages: add, rename, reorder, delete (the last page stays)
- ☑ Folders: new folder key on any page; renaming the key renames the folder; deleting it removes the folder
- ☑ Move keys to another page, tab or folder: drop on a tab / page / folder key, or right-click → Move to…
- ☑ Phone form shows chosen names ("Calculator") instead of raw values
- ☑ New `editor` ops `profile-*`, `page-*`, `folder-add`, `move` with `toProfileId`/`toPageId`/`toFolderId`;
  extra protocol examples may be named `<type>--<what>.json`

Not in M9: managing tabs/pages on the phone itself (the PC does it; phones follow at once); editing recipe steps.

**Visible:** make a new tab with its own pages and folders on the PC; the phone shows it right away.

## M10 — Russian translation

- ☑ Phone: `values-ru` (every text), `locales_config.xml` so Kopche alone can be switched in Android Settings → Apps →
  Kopche → Language; the deck reconnects with the new `auth.locale` when it comes back
- ☑ PC: tray (`Strings.ru.resx`), PC editor page, action catalog (manifests), categories/choices, error and editor
  messages; settings.json `"language"` (`auto`/`en`/`bg`/`ru`) now really switches the tray and the editor page
- ☑ Shipped example layout/recipes/audio groups carry `ru` names
- ☑ Tests: `StringsTest` (every language), `LanguageTests` (tables, tray, editor page, examples), manifests need `ru`

**Visible:** set Kopche's language to Russian on the phone — tabs, keys, settings, editor form and errors are Russian.

## M11 — Live tiles (+ PC stats)

A tile is a key that shows a live value big (the icon gets small). Values come from the PC like every key state
(truth rule), so every deck shows the same thing.

1. ☑ `[PROTOCOL CHANGE]` key state `value` (short text drawn big) + key `dynamic.value`; deck draws it; manifests may
   suggest `dynamic` (+ long press) so a tile made in the phone/PC editor works at once. **Clock** tile (time / date).
2. ☑ **Timer** (tap start/pause, hold reset; red + wakes the deck at 0), **stopwatch**, **counter** (tap +1, hold reset;
   kept in `counters.json`).
3. ☑ **PC stats**: CPU load, RAM, GPU load + GPU temperature (NVIDIA via nvml, no admin). CPU temperature needs an
   admin driver → ask the user.
4. ☑ **Stream / recording time** from OBS (h:mm:ss while live).
5. ☑ **Now playing with album art** (key state `image`, served like custom pictures).
6. ☑ `[PROTOCOL CHANGE]` **Phone battery**: decks report battery + charging; a tile shows a chosen phone's battery.
7. ☑ e2e checks, docs, STATUS, try list.

**Visible:** a clock, a timer counting down, CPU/GPU numbers and the album art of the playing song on the phone.

## Next milestones (order set by the user, 2026-12-04, second talk)

**M12 OBS scenes setup → M13 editor extras → M14 user guide (en/bg/ru, screenshots) → M15 span mode (optional).**
Done 2026-12-05: published under **GPL-3.0-or-later** (licenses checked 2026-12-04: everything shipped is MIT,
Apache-2.0 or MPL-2.0 → compatible; PawnIO is downloaded at setup, not shipped). Needs LICENSE, file headers,
third-party notices (About screen). Linux agent and hub parked; macro pad and sending to another app dropped (see IDEAS.md).

## M12 — OBS scenes setup `[PROTOCOL CHANGE]`

Today the stream keys use 4 fixed roles typed by hand in settings.json (`obs.roles`). Other people must be able to set
this up without files, add their own scenes, and decide what Go live / BRB do. Chosen by the user: one settings place
(no guessing from scene names). More setup at the start, less effort later.

1. ☑ **Scene slots** live in their own agent file (`obs-slots.json`; `obs-scenes.json` is the older scene-key cache): a list of slots (id, name per language, OBS scene
   kept by uuid so a rename in OBS is followed). Defaults: Starting, Main, BRB, Ending (empty until chosen). Users add,
   rename, delete slots. settings.json `obs.roles` keeps working (imported once).
2. ☑ **"OBS scenes" section in the PC editor**: each slot with a list of the live OBS scenes, + add slot, rename, delete.
3. ☑ **Same section on the phone** (Settings → OBS scenes).
4. ☑ **Key options** in the key form: Go live — start on the current scene or a chosen slot; stop at once or show a slot
   for N seconds first. BRB — which slot, mute mic yes/no, tap again: back to where I was or to a chosen slot.
   "Switch to slot" key (like a scene key, follows the slot).
5. ☑ The shipped Go live / BRB keys open in the editors as the new actions (with their options) and become them when saved; until then they work as before.
6. ☑ Tests, e2e, docs (plugins.md, protocol.md, CHANGELOG), STATUS, try list.

**Visible:** set up your BRB scene once in the editor, add your own "Gameplay" slot, BRB goes there and back.

## M12b — Scene keys you own

The automatic scene keys (`{ "generate": "obs.scenes" }`) can't be moved, removed or arranged, and a new OBS scene
shifts every other key on the page. Users must manage their scenes alone. Decided with the user 2026-12-04:

1. ☑ **Scene keys are normal keys** (`obs.scene`; OBS renames followed through the scene list cache, no uuid in the key): move, delete,
   rename, recolour like any key. A rename in OBS is followed (also while Kopche was closed); a scene deleted and added
   again with the same name is found again.
2. ☑ **Tick boxes in "OBS scenes"** (PC and phone): each OBS scene with "key on the deck" on/off. On = a key in the
   next free square of the chosen tab (nothing else moves); off = its key is removed.
3. ☑ **Missing scene is visible**: a key whose scene is gone from OBS turns grey with a warning mark; "OBS scenes" lists
   such keys in red with "remove" (or pick another scene in the key form).
4. ☑ **Existing layouts**: the `generate` entry is turned into normal keys in the same squares (same key ids, so the
   phone shows the same thing). The shipped layout keeps the entry as a one-time seed (first OBS connection → keys).
5. ☑ **First setup hint**: while OBS is connected and no slot is chosen, the "OBS scenes" button shows a dot (PC page and
   phone Settings).
6. ☑ Tests, e2e, docs, STATUS, try list (e2e 86/87 on the Redmi; the one miss was a track change mid-check, now retried).

## M13 — Editor extras

1. ☑ Copy and paste keys (PC editor: Ctrl+C / Ctrl+V and right-click Copy / Paste; phone: Copy in the key window, Paste in the bar on top). Editor op `paste`; a folder key gets its own copy of the folder.
2. ☑ Edit the steps of a multi-step key in a form (PC and phone): add actions or a wait, remove, reorder, change a step's settings. Built-in steps (if, remember…) can be kept, moved or removed only. On/off keys (Mic, Sound…) keep their steps in the file. A ready-made key whose steps change becomes the key's own. `key.steps`.
3. ☑ Clear a key's action: PC "Nothing", phone "Remove the action" → a name-only key. `key.clearAction`.
4. ☑ Tabs and pages from the phone: edit mode → Tabs (add, rename with icon, reorder, delete tabs; add, rename, reorder, delete pages).
5. ☑ Tests, e2e, docs, STATUS, try list (full e2e all passed on the Redmi, 2026-12-05).

## M14 — User guide (English, Bulgarian, Russian)

1. ☑ Guide pages in `docs/guide/<lang>/` (Markdown, readable on GitHub): install + pair, using the deck, phone editor, PC
   editor, what a key can do (sound, media, apps, steps, live tiles), OBS, phone settings + "make this deck reliable",
   problems and fixes. Shipped next to the PC app (`guide`) and shown by it at `/guide/<lang>/` (tray → **User guide**).
2. ☑ Screenshots taken automatically (`tools/guide-shots.ps1`): the agent runs with `--demo` (own settings folder, fake
   song, no OBS, dry run, PC name "My PC"), the phone in full screen, the PC editor in a hidden browser; per language.
3. ☑ Bulgarian and Russian versions. ☑ Russian checked by the user's native speaker together with the app.
4. ☑ `GuideTests`: same pages and pictures in all three languages; every picture, page link and heading link exists.
5. ☑ Public repo, GPL-3.0-or-later, GitHub Releases (`tools/release.ps1`, `.github/workflows/release.yml`): one-file PC
   app (no .NET install) + guide in a zip, signed phone app.

**From now on** every change people can see updates the guide pages (all three languages) and their screenshots
(rerun `tools/guide-shots.ps1`) in the same piece of work.

## M16 — Backups and stream privacy (overnight job, 2026-12-06)

Part 1 — restore points, Export, Import (PC side; phones update by themselves):
1. ☑ Automatic restore points (`%APPDATA%Kopcheackups`, zip + manifest): before the first change after 30 quiet
   minutes, at most one every 20 minutes while editing, the finished state 30 minutes after the last change; before
   every import and restore. Any source counts (PC editor, phone, a file by hand).
2. ☑ "Save restore point": tray, PC editor, phone Settings (`[PROTOCOL CHANGE]` editor op `restore-point`). Rename,
   delete; clean-up keeps the last 50 automatic + one per day for 30 days; named points stay.
3. ☑ Restore points list in the PC editor (tray → Backups → Restore points…); restore saves the state before, so it can
   be undone (Undo bar in the editor).
4. ☑ Export / Import (tray and PC editor): no secrets, no paired phones; optional restore points ("from other PC");
   checked before anything changes (newer format refused, broken zip refused, older converted); all-or-nothing swap.
5. ☑ Phone in edit mode / PC editor open during a restore: both reload and say "Settings were restored"
   (`[PROTOCOL CHANGE]` message `notice`).
6. ☑ Tests (unit with a fake clock + e2e part `backup`), guide page "Move to another PC and backups" (en/bg/ru).

Part 2 — "Private from stream" (mute in OBS only, Windows audio untouched):
1. ☑ OBS source slots (Mic, Desktop audio, Game, Discord, Music, Camera, Private overlay), picked once, followed by uuid.
2. ☑ Keys: Private chat, Work call, Hold to mute (`[PROTOCOL CHANGE]` press down/up); reminder pulse after 5 min;
   grey with a reason when OBS is closed or a slot is not chosen.
3. ☑ "What the stream hears" tile (state only from OBS).
4. ☑ Tests (unit + e2e part `private` with the real OBS), guide page "Keep things off stream" (en/bg/ru).

Part 3 (bonus) — weekly automatic export:
1. ☑ Tray item "Automatic backup copy" (off / weekly, a folder; Google Drive / OneDrive suggested), the
   last 8 copies kept, missed weeks retried, a tray notice after 2 missed weeks.

**Definition of done:** every ☐ above ticked; unit tests and the full e2e pass on the Redmi; guide pages and pictures
in en/bg/ru; docs (protocol, schemas, architecture, CHANGELOG, STATUS) updated; nothing pushed.

**Visible:** tray → Backups; the Restore points list in the PC editor; Save restore point on the phone; "Settings were
restored" on the phone after a restore.

## M17 — Settings without Notepad (2026-12-06)

People turn the risky actions on/off and change the language without editing settings.json; whoever edits the file
by hand applies it with one click.

1. ☑ Tray **Restart Kopche** (above Quit): a new copy from the same .exe with the same start options; it waits for the
   old copy's single-instance lock (`--restarted-from <pid>`) instead of quitting quietly. The PC editor's port and
   secret are handed over, so an open editor page keeps working. Phones reconnect by themselves (~1.5 s on the Redmi).
   A settings.json with a mistake: no restart, a message with the line, Kopche keeps running.
2. ☑ PC editor **Settings** page (button next to Restore points; tray **Settings…**): a switch per risky action
   (manifest name + one-line warning, "Allow …?" when turning on), the language (Restart button when it changed),
   Restart Kopche. Writes only that one value into settings.json (the rest byte for byte), then reads the file back
   with the restore code: switches show what the agent runs with and work at once. Restore points as for other
   settings changes ("Before editing · Settings"). `[PROTOCOL CHANGE]` `notice` code `actions-changed`: the phone asks
   for the action list again, so a greyed action follows without reconnecting.
3. ☑ Tests: unit (start options, lock hand-over, broken file, byte-for-byte writes, live switch + notice, restart
   refused) and e2e part `settings` on the Redmi.
4. ☑ Guide (en/bg/ru): "Things that are off at first" via the Settings page (settings.json as the short "for people
   who like editing the file" part, ending with Restart Kopche); "Settings on the PC" and "Restart Kopche"; pictures
   of the Settings page and the tray menu.

**Visible:** tray → Settings… → flip "Press keys": on the phone the action is no longer grey, at once. Tray →
Restart Kopche: the phone is back in a second or two.

## Work block 2026-12-06 (M18–M25, order set by the user)

Each one ends with: tests (unit + full e2e on the Redmi), guide pages en/bg/ru + pictures, STATUS.md, a try list (max 5).
Commit only; no push, tags or releases until the user says so.

## M18 — Broken files never stop Kopche

1. ☑ Every good read of settings.json or a layout file keeps a quiet "last good copy".
2. ☑ A broken file at start-up is moved aside (`settings.broken-yyyy-MM-dd-HHmm.json`), Kopche starts with the last
   good copy (or built-in defaults) and the tray shows the "mistake on line N" message. Nothing is deleted.
3. ☑ e2e m7 opens the key's tab first (the full run was flaky); a failed step may retry once and the report says
   "passed on the second try".
4. ☑ Tests, guide (en/bg/ru), STATUS, try list.

## M19 — Grey keys whose action is turned off

1. ☑ A key whose action is a risky action that is off is grey on the deck; a tap says "turned off" in the phone's
   language. Follows the Settings page at once.
2. ☑ Tests, guide, STATUS, try list.

## M20 — More on the PC editor Settings page

1. ☑ OBS connection: on/off, host, port, password (dots; never in backups/exports).
2. ☑ Start with Windows (kept in step with the tray tick).
3. ☑ Deck port with "Reset to default" and a warning (phones may need to find the PC again or pair again).
4. ☑ Tests, guide, STATUS, try list.

## M21 — Import: replace or add

1. ☑ Import asks "Replace everything" or "Add to mine"; "Add to mine" lets you tick tabs/keys to take; a tab with
   the same name comes in as "Name (2)". A restore point before any import.
2. ☑ Tests, guide, STATUS, try list.

## M22 — USB without installing adb

1. ☑ Google's adb used when no adb is installed — changed to *downloaded on request from Google* (Settings → USB
   cable), signature-checked; not shipped: Google's ready-made platform-tools are under the Android SDK licence
   (see STATUS, Decisions). Notice added.
2. ☑ Phone note when connected over Wi-Fi: "Connected over Wi-Fi. Want the cable? Turn on USB debugging" with
   "How?" and "Don't show again". No nagging.
3. ☑ Guide page: turning on USB debugging (incl. Xiaomi/REDMI HyperOS), en/bg/ru.
4. ☑ Tests, STATUS, try list.

## M23 — Mute on stream per app + create OBS audio sources

1. ☑ Check M4/M16 for an existing OBS source mute; key type "Mute on stream" for a chosen app (OBS source only;
   state from OBS).
2. ☑ Verify that OBS Application Audio Capture can be made for an app that is not running (match by .exe) via
   obs-websocket; if not, ask the user first.
3. ☑ "Create OBS audio sources for me" (phone + PC): running apps, a ready list, Browse for .exe; confirm first;
   Desktop Audio muted, not deleted; undo. Tested with the "Kopche test" collection.
4. ☑ Tests, guide, STATUS, try list.

## M24 — Guide tip: Game/Window Capture keeps pop-ups off stream

1. ☑ "Keep things off stream": Game Capture or Window Capture instead of Display Capture keeps Windows/Teams pop-ups
   off the stream. (Do Not Disturb key dropped: no official Windows switch.)

## M25 — Side-by-side text check en/bg/ru

1. ☑ One .xlsx (outside git) of every user-visible string + guide pages: place, en, bg, ru, Claude's notes, user's
   notes. Wrong/missing marked; "батерия" checked.
2. ☑ Bulgarian in the polite "вие" form everywhere (app + guide + pictures). Other fixes only if the user reports wrong texts.

## M27 — Twitch chat on the deck (user, 2026-12-06)

Decided with the user: one mixed chat tab (Twitch only for now; YouTube / Kick parked), read only, no keys on the
chat tab, the channel name on the PC Settings page (all phones get it). The chat tab is added, hidden and deleted
like any tab.

1. ☑ More tabs at the top when the screen is wide enough (phone sideways, tablets); an upright phone keeps 3.
   `[PROTOCOL CHANGE]` `profilesShown` up to 6.
2. ☑ PC Settings page → Chat: Twitch channel name (settings.json `chat.twitch`).
3. ☑ The PC reads the channel's chat (anonymous, no login) only while a chat tab exists and a channel is set, and
   sends it to the decks with the last messages first. Twitch emotes as pictures (the PC fetches and keeps them).
   Deleted messages / timeouts disappear. `[PROTOCOL CHANGE]` new message `chat`, profile `kind: "chat"`.
4. ☑ Chat tab on the phone: big readable lines, name colours, emotes, "new messages" button when scrolled up, a clear
   line when no channel is set or the PC can't reach Twitch. Add it from Tabs and pages (phone) or + (PC editor).
5. ☑ Tests (unit + e2e part `chat` with test messages), guide en/bg/ru + pictures, STATUS, try list.

## M28 — Swipe between tabs (user, 2026-12-07)

Asked by the user: swipe left/right to change tabs. Decided: chained with pages (past a tab's last page = the next
tab at the top, back from its first page = the previous tab's last page); only the tabs shown at the top; a soft
tick when the tab changes; a phone setting to turn it off (on by default). Phone only, no protocol change.

1. ☑ One pager through the pages of the tabs at the top (`SwipeTabs`), the chat tab as one page; setting
   *Swipe left/right past the pages to change tabs* (This screen).
2. ☑ Tests (unit + e2e part `swipe`), guide en/bg/ru (deck, settings, chat), CHANGELOG, STATUS, release.

## Next work block (planned with the user 2026-12-07): M30 → M26 → M29, later M31

Asked while setting up the user's own stream (details of that setup: private notes, not in git). Each part: build →
tests (unit + e2e on the test phone) → guide en/bg/ru + pictures → commit → try list (max 5). Commit only (no push,
tags, releases) until the user says so. Nothing starts before the user says "start".

## M30 — Stream keys

Status 2026-12-08 (overnight): M30 done except the game-mic part of Talk (see 3); M26 and M29 done. Waiting for the
user's try.

1. ☑ **Camera on stream** key (new OBS option): show / hide the camera job's source in *every* scene that has it
   (like Work call), lit while shown. Today's "show / hide in a scene" works on one scene only.
2. ☑ **Camera for all apps** key (new action, Windows): Windows' own camera switch for this user (Privacy → Camera →
   "Let apps access your camera"), so the camera is really off (light off) for every program, OBS too. State read
   from Windows (truth rule). Check first what a running call / OBS does when it flips. `[PROTOCOL CHANGE]` only if a
   new state key needs it (manifest + docs/protocol.md + schemas + example).
3. ☑ (game mic: M32) **Talk** key (template from existing actions): game sound off for the person (Windows per-app / group mute), mic
   off on stream (OBS), and the game's own use of the mic muted in Windows (new: per-program **mic** mute = the
   program's capture session; games have no toggle-mute key, and this works even when the game is not in front and
   can be read back); tap again = back. Check first that a Windows per-app mute also silences OBS's app sound
   source, and that Windows really mutes a program's capture session.
   Found: the per-app sound mute does silence OBS's app sound source (built). A capture session mute does **not**
   stop a program's mic (tested: the recording kept the voice), so the game-mic part is not built; options for the
   user: mute the whole mic in Windows, switch the game's input device, or the game's own push-to-talk.
4. ☑ Guide en/bg/ru for the new keys + pictures; e2e parts for them; then the user's deck set up with them.

## M29 — Twitch stream info keys (done 2026-12-08)

Keys that set the stream's category, title, language and tags on Twitch (e.g. one per game). The stream key in OBS
can't change these, so this needs a one-time Twitch login (device code flow, scope `channel:manage:broadcast`, a
Twitch app Client ID set on this PC, not in git). The login token is a secret: never in exports or restore points
(log in again after a reinstall). Twitch keeps one stream language per channel; more languages go in as tags.
State = the channel's current category (read from Twitch). After M26.
Built as one action "Twitch: game and title" (only the filled-in boxes change); login in PC editor Settings; each
person registers their own Twitch app (Public client) and pastes its Client ID: nothing Twitch-specific ships.

## M32 — Game push-to-talk key (done 2026-12-08)

Finishes the game-mic part of Talk (M30 point 3). Spike: games keep their mic open, so Windows can't silence one
game's mic; Fortnite does accept its push-to-talk key sent by Kopche (also across Alt+Tab). Decisions (user):

1. New action **"Game push-to-talk"** (toggle): while on, Kopche holds the game's push-to-talk key down (default
   `Pause`), but only while a program of an **app group** (default `games`) is in front; it lets go when the game
   leaves the front and presses again when it comes back. Works right away (not a risky action): it never sends to
   another window. The key form carries a short anti-cheat note.
2. **Look:** off = plain; on + game in front = lit (green); on but paused (game not in front, or Talk on) = amber
   with a ⏸ badge. The deck can't tell if the game really sends the voice: the key shows only that Kopche holds it.
3. **Talk** pauses it (the party stops hearing you) and Talk off resumes it. Automatic, no new setting.
4. **Hand press** of the same key while on: when the person lets go, Kopche holds it again (mic stays open).
5. Not remembered after a Kopche restart (starts off); Kopche lets go when it quits.
6. Guide page en/bg/ru + pictures "Talk to your party with a deck key"; e2e part; try list.

Built as action `game.ptt` (Keyboard and clipboard → Game push-to-talk) + new look `paused` from `dynamic.look`
`[PROTOCOL CHANGE]` (the phone needed no change: it draws any look the layout names). e2e part `gameptt` uses Windows'
Character Map as a stand-in game and reads Windows' own key state. Real test with Fortnite (user, 2026-12-08): off
after start, turned on by hand, amber on Alt+Tab and green again, hand presses of Pause re-held (log).

## M33 — Key names that fit (done 2026-12-08)

Names like "Twitch: LoL" or "Stream hears" were cut after one line ("Twitch: L…"): on a phone-sized key the icon left
no room for the second line; keys with small icons in a row or a number allowed one line only. Decisions (user):

1. **Auto-fit on the deck** (every phone and tablet): a name that needs two lines gets room by a smaller icon; if it
   still does not fit, the letters get one step smaller (never below a readable size). Short names look as before.
   Keys with a row of small icons or a number get two lines too.
2. **Short name on the key** (optional, new key field `shortLabel` `[PROTOCOL CHANGE]`): shown on the key instead of
   the name. The full name stays in the key form (phone and PC) so people see it before choosing a short one.
3. **Text only:** a key without an icon uses the whole key for its name (check the form makes "no icon" easy).
4. Guide en/bg/ru + pictures, tests on the Redmi, try list.

Built: `ui/KeyFit.kt` measures the name and picks the icon/letter size; the PC sends `shortLabel` as the key's
`label` (no change to the layout message); `op: key` returns both. Looks and live labels (on/off texts, tiles) still
win over the short name. e2e part `labels`.

## M31 — Full screen in one move (planned with the user and built 2026-12-08)

Turning the deck's full screen on/off in Settings each time is too hard (user, 2026-12-07). Decided 2026-12-08 (after
comparing gestures; hold-based gestures press real keys, double tap slows every key, two-finger is hidden):

1. ☑ **Vertical swipe:** swipe up on the keys = full screen on, swipe down = off. Must start in the middle part of the
   screen (not near the top/bottom edge, where Android takes the swipe), needs a clear minimum distance, and never
   presses the key under the finger (like the tab swipe). Not on the Chat tab (it scrolls up/down there).
2. ☑ **Small ⛶ button** next to the gear in the top bar (stays visible in full screen): one tap switches, the icon
   shows the state. Works on every tab, the Chat tab included.
3. ☑ Settings: a switch for each (swipe, button), both on by default. The old "Full screen" switch stays as a backup.
4. ☑ Short feedback when it switches (small haptic, a short note the first time that the swipe also works).
5. ☑ Tests (unit + e2e part), guide en/bg/ru + pictures, status.

Later / maybe: a "Full screen" key action (also as a step in multi-step keys) — IDEAS.md.

## M26 — OBS backup inside restore points (done 2026-12-08)

1. ☑ Opt-in tick "Include OBS scenes and settings": OBS scene collections + profiles + small images the scenes use
   (size cap). Never the stream key. Restore only while OBS is closed. Ask the user before building.
   User (2026-12-07): easy restore after a reinstall; build it before M29. Also a "stream folder" the person picks in
   Settings (pictures, scripts the scenes use). Never the stream key or a Twitch login.
   Built: the tick and the stream folder are in the Restore points panel (this PC only, `obs-backup.json`). Points
   saved by hand, exports and the weekly copy carry OBS; automatic points don't. Files > 20 MB are left out (150 MB
   in all). "Put back OBS" (a point or an opened file) refuses while OBS runs and copies the old files aside first.

## M34 — Which app opens which tab (planned with the user and built 2026-12-10) `[PROTOCOL CHANGE]`

- ☑ PC editor: tab right-click → **Opens when…**: the tab's programs (layout `autoSwitch.processes`), add from
  "running now" (no window titles), type a name or Browse for the .exe; ✕ removes; Save = one undoable change
- ☑ One program opens one tab: adding one that opens another tab asks, then moves it there
- ☑ Editor section `tabs.apps` (protocol §5.4, schema + examples); the phone keeps only its Off / stay / go back setting
- ☑ "Follow the app in front" is **Off** by default (user, 2026-12-10)
- ☑ PC sees every program switch: a once-a-second look backs up Windows' foreground notices (some were missed)
- ☑ Guide en/bg/ru (settings.md, edit-pc.md) + picture `pc-tab-apps.png`; e2e part `tabapps`; unit tests

## M15 (optional, parked) — Span mode

Parked (user, 2026-12-06): the user has a second phone but doesn't plan to use it; build only if asked.


One layout across two phones side by side (each shows its half; tab/page changes on both).
