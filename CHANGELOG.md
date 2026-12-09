# Changelog

All notable changes to this project are documented here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

## [0.7.1] - 2026-12-09

### Changed
- **More useful keys on a new Kopche.** *Work* gets *Camera* (Windows' camera switch for all apps: green on, red
  off). *Gaming* gets *Party* (game push-to-talk on `Pause`) and *Screenshot*. *Stream* gets *Mute all*, *Talk*,
  *Cough* (hold to mute on stream), *Cam on stream* and *Stream hears*. Your own keys don't change.

## [0.7.0] - 2026-12-09

### Added
- **Choose which programs open a tab**, in the PC editor: right-click a tab → **Opens when…**. Pick a program that is
  running now, type its name or browse for its .exe. One program opens one tab: Kopche asks before moving it from
  another tab. Undo works. No more editing the layout file in Notepad.

### Changed
- **"Follow the app in front on the PC" is Off at first.** The phone switches tabs by itself only after you pick
  *Switch and stay* or *Switch and go back* in its Settings. Phones that never picked one are Off too.

### Fixed
- The PC sometimes missed a switch to another program (Windows does not report every one), so the deck stayed on the
  old tab. Kopche now also checks once a second.

### Docs
- Guide note: on some phones (for example Xiaomi with HyperOS) the phone's own rotation lock follows Kopche's
  *Portrait* choice, so a later *Auto* stays upright until the lock is turned off.

## [0.6.0] - 2026-12-10

### Added
- **Full screen in one move**: swipe up on the keys for full screen, swipe down to get the phone's bars back (the key
  under your finger is not pressed), or tap the small full screen button next to the gear. Both can be turned off in
  the phone's Settings; the old Full screen switch stays.
- **Put back OBS from the tray** (Backups → Put back OBS…): after reinstalling OBS, Kopche finds your newest backup
  with OBS in it (a restore point or the weekly copy) and puts it back; or choose an exported file. If OBS is still
  open, it asks you to close it and try again.
- **Twitch category list**: in the "Twitch: game and title" key form, start typing the game and pick Twitch's own
  name from the list (on the phone and in the PC editor), so there are no typos.
- The key form warns (orange note) when a shortcut uses **F11**: many games take F11 for full screen, even with Ctrl
  or Shift held.

### Fixed
- **Game push-to-talk** no longer goes quiet after a game menu: games such as Fortnite forget a held key when a menu
  opens or closes, so Kopche presses it again right after (it notices Esc and the mouse pointer appearing or
  disappearing). You may hear the game's push-to-talk sound once when you leave a menu.
- Keys sent by Kopche now carry the keyboard's scan code, like a real keyboard (some games read only that).

## [0.5.0] - 2026-12-08

### Added
- **Stream keys**: **Camera on stream** (shows / hides the camera source in every scene that has it), **Camera for all
  apps** (Windows' own camera switch: the camera light really goes off for every program, OBS too) and **Talk**
  (game sound off for you, mic off on stream; tap again = back)
- **Game push-to-talk** key: Kopche holds the game's push-to-talk key (default Pause) only while the game is in front,
  so your party hears you; amber with ⏸ while paused (game not in front, or Talk on), let go when Kopche quits
- **Twitch: game and title** key: sets the stream's category, title, language and tags on Twitch (one key per game).
  Log in once on the PC Settings page with your own Twitch app's Client ID; the login is never in backups or exports
- **OBS in restore points**: tick "Include OBS scenes and settings" (Restore points): points saved by hand, exports
  and the weekly copy also keep OBS's scenes, profiles, their pictures and a stream folder you pick (never the stream
  key). **Put back OBS** while OBS is closed; the old files are copied aside first
- **Key names that fit**: a name that needs two lines gets room (smaller icon, then smaller letters); keys with a
  number or a row of small icons get two lines too. New optional **Short name on the key** (phone and PC): the key
  shows it, the form keeps the full name. The phone's key form shows the key at its real size and says in orange when
  a name will be cut

### Fixed
- Tray tooltip read "Kopche â€” …" (broken dash) and sometimes "No decks connected" while a deck was connected

## [0.4.0] - 2026-12-07

### Added
- **Swipe between tabs**: keep swiping past a tab's last page and the next tab at the top opens (back from the first
  page goes to the tab before), with a soft tick. Phone Settings → *This screen* → *Swipe left/right past the pages to
  change tabs* turns it off

## [0.3.0] - 2026-12-07

### Added
- **Twitch chat on the deck**: a chat tab shows your channel's chat (read only, no Twitch login): name colours,
  emotes as pictures, subs and raids, deleted messages go away, a "New messages" button when you scroll up. Set the
  channel on the PC Settings page (**Chat tab**); add the tab on the phone (Tabs → **Add chat tab**) or with the chat
  button in the PC editor. The PC only reads the chat while a chat tab exists
- More tabs at the top on wide screens (a phone on its side, tablets): up to 6; an upright phone keeps 3

### Fixed
- PC Settings page: a stray "null" under **USB cable** when adb is already installed

## [0.2.0] - 2026-12-06

### Changed
- Bulgarian uses the polite "вие" form everywhere (phone, PC, messages, guide)

### Added
- **Mute on stream** key for one program (Discord, Spotify, a browser…): the stream stops hearing it, you still hear
  it; the key shows OBS's real state. **Create OBS audio sources for me** (OBS scenes, on the PC and the phone): tick
  programs (running now, often used, or type/browse an .exe; it need not be running), Kopche says what it will do,
  then adds one Application Audio Capture per program in every scene and mutes Desktop Audio (never deletes it).
  **Undo** takes it all back
- Guide tip in "Keep things off stream": use Game Capture or Window Capture instead of Display Capture, so Teams,
  Discord and Windows pop-ups stay off the stream while you still see them
- USB cable without installing anything by hand: Settings → **USB cable** → "Get Google's adb" downloads Google's
  adb (checked for Google's signature) and keeps it for this PC only. The phone shows a small "Connected over Wi-Fi.
  Want the cable?" note (How? / Don't show again). New guide page "USB cable" with the Xiaomi / REDMI (HyperOS) steps
- Import: choose **Replace everything** or **Add to mine**. "Add to mine" lists the file's tabs and keys to tick;
  nothing of yours changes, a tab with a name you have comes in as "Name (2)", the steps the keys use come along. A
  restore point is saved first, so the Undo bar takes it back
- More on the PC Settings page: **OBS connection** (on/off, address, port, password as dots; works at once, shows
  whether OBS is reached; the password is never in exports or restore points), **Start with Windows** (same as the
  tray tick) and the **deck port** with *Reset to default* and a warning that paired phones must be paired again
- A key whose action is turned off on the PC (risky actions) is grey with a ⊘ mark on the deck; a tap runs nothing at
  all and says "Turned off in the PC settings". Turning the action on in Settings makes the key normal at once
- A broken settings.json, layout or recipe file no longer stops Kopche: it is moved aside
  (`settings.broken-2026-12-06-1430.json`, nothing deleted), Kopche starts with the last good copy (kept quietly in
  `last-good\` every time a file reads fine) or the built-in one, and the tray says which file and which line
- Settings on the PC (tray → **Settings…**, or **Settings** in the PC editor): turn risky actions (Press keys, Run a
  command, Shut down…) on or off without editing settings.json; it works at once and phones follow without
  reconnecting. Choose the language there too. `[PROTOCOL CHANGE]` `notice` code `actions-changed`
- Tray → **Restart Kopche**: starts Kopche again with the same options; phones reconnect by themselves. A
  settings.json with a mistake is named by line and Kopche keeps running instead
- Private from stream (OBS only, Windows audio untouched): keys **Private chat** (mic + Discord muted in OBS, a
  "Private" picture shown), **Work call** (mic muted, BRB scene, camera hidden), **Hold to mute** (cough key, works
  while held) and the tile **What the stream hears**. Pick which OBS source is the mic, game, Discord, camera… once in
  the OBS scenes screen (phone and PC). A second tap puts back exactly what the key changed; a gentle pulse reminds you
  after 5 minutes; grey with "!" when a source is not chosen. [PROTOCOL CHANGE] press down/up, key hold, pulse, chips
- Guide page "Keep things off stream" (en/bg/ru)
- Automatic backup copy (tray → Backups): once a week an export goes to a folder you choose (OneDrive / Google Drive
  suggested when found); the last 8 copies stay; a missing folder is tried again every hour, a tray message after 2
  weeks without a copy
- PC app starts with Windows (on by default; tray → **Start with Windows** turns it off and on). A second copy quits quietly
  instead of showing a message; started by hand, the running copy shows a tray balloon
- Phone: a small "Hold for Settings" hint next to the gear until Settings is opened once on that phone; a quick tap
  on the gear shakes it
- Restore points: Kopche saves your keys and settings by itself before you change them (any way: phone, PC editor, a
  file), at most every 20 minutes while you edit, and 30 minutes after the last change. Save one by hand from the tray,
  the PC editor or the phone (Settings → Save restore point). List, restore, rename, delete in the PC editor
  (tray → Backups → Restore points…); every restore saves the state before it, so it can be undone. Clean-up keeps the
  last 50 automatic points and one per day for 30 days; named points stay
- Export / Import (tray → Backups, or the PC editor): one zip with keys, steps, pictures and settings (no passwords,
  no paired phones), optionally with the restore points; import checks the file, shows what is inside, saves a restore
  point first and updates the phones at once. `[PROTOCOL CHANGE]` new message `notice` (settings restored: the
  phone leaves edit mode and says so) and editor op `restore-point`

### Fixed
- e2e: the import part waits for the PC editor page to load

## [0.1.0] - 2026-12-05 — first public release

### Fixed
- PC editor: the "Wait" step shows seconds in the page's language
- OBS: when Kopche started while OBS was already open, the scene keys could stay missing until OBS's scenes changed
- Saving keys no longer fails when another program (antivirus, cloud sync) reads the layout file at that moment
- OBS: scenes picked in "OBS scenes" were lost when OBS's scene list changed (two features shared one file); slots
  now live in obs-slots.json
- PC editor: Ctrl+Z / Ctrl+S work on any keyboard layout (Ctrl+З on Bulgarian/Russian layouts did nothing)

### Added
- M14: user guide in English, Bulgarian and Russian (docs/guide), with pictures; shipped with the PC app and opened
  from the tray (**User guide**)
- Releases on GitHub: the PC app as one program in a zip (no .NET install needed) and the signed phone app
- PC app `--demo` (for the guide pictures: fake song, no OBS, nothing really runs)
- Phone: the settings button is a gear; its hole is the connection dot (green / amber / red). Hold it to open Settings
- GPL-3.0-or-later license and third-party notices
- M13: edit the steps of a multi-step key in a form, on the PC and the phone: add actions or a wait, remove,
  reorder, change a step's settings ("Start work" and other ready-made keys become your own when changed)
- M13: take a key's action away (PC "Nothing", phone "Remove the action"): a key with only a name and icon
- M13: tabs and pages from the phone: edit mode → Tabs (add, rename, move, delete)
- M13: copy and paste keys — PC editor: Ctrl+C / Ctrl+V or right-click Copy / Paste; phone: Copy in the key window,
  then Paste in the bar on any page or tab. The copy is a key of its own; a copied folder brings its own copy of the
  keys inside
- M12b: scene keys are your own keys — move, delete, rename them like any key; new or reordered OBS scenes no
  longer move anything. Edit keys → OBS scenes has a tick per scene to put its key on the deck (or take it off). A
  scene renamed in OBS is followed; one deleted in OBS turns its key grey with "!" and is listed with "Remove". The
  "OBS scenes" button shows a dot until a scene job is chosen. Existing automatic scene keys were turned into normal
  keys in the same squares
- M12: OBS scenes setup — Edit keys → "OBS scenes" (PC page and phone Settings): pick which OBS scene is Starting,
  Main, BRB and Ending, add your own slots (Gameplay, Just chatting…), rename or delete them; a scene renamed in OBS is
  followed. New actions with their own options: "OBS: go live" (start on a slot or stay where you are, mic on or not,
  show an ending slot for N seconds or stop at once), "OBS: be right back" (which slot, mute the mic, back to where
  you were or to a slot), "OBS: show a scene slot". Existing Go live / BRB keys open as these actions in the editors
- M11: live tiles — keys that show a live value in big text: clock (24 h, 12 h, date), timer (tap start/pause, hold
  reset, red at 0), stopwatch, counter (kept across restarts), PC load (CPU, RAM, NVIDIA GPU load and temperature; amber
  when high), the running time on Go live and REC while OBS is live or recording, the album art of what is playing on the
  Play/Pause key, and any paired phone's or tablet's battery (red at 20 % or less when not charging). Make them in the
  editor under "Live tiles"
- CPU temperature on the PC load tile: a small helper (Kopche.Sensors, LibreHardwareMonitor + the signed PawnIO
  driver) set up once with one Windows admin prompt when a CPU temperature tile is first used (or tray → "Turn on
  CPU temperature…"); it runs from Program Files and starts with Windows; Kopche itself still runs without admin
- M10: Russian — phone app, tray, PC editor page, action names, key names of the ready-made keys and recipes, error
  messages. The phone follows its language or Android Settings → Apps → Kopche → Language (Android 13+); the PC follows
  Windows / the browser or settings.json `"language"` (`auto`, `en`, `bg`, `ru`)
- M9: editor extras — tabs (add, rename, icon, reorder, delete), pages (add, rename, reorder, delete), folders (new
  folder key; rename/delete with the key); move keys to another page, tab or folder (drag onto a tab, page or folder, or
  right-click → Move to…); the phone form shows names ("Calculator") instead of raw values
- Open a program: a typed name ("calculator") opens the "All apps" entry with that name (exact, else the only one
  starting so)
- M8: PC editor — tray "Edit keys…" opens the key editor in the browser (loopback only, per-start secret): grid like any
  paired phone, click to edit, drag and drop to swap, right-click menu, keyboard shortcuts, pictures by file / drop / paste,
  undo (Ctrl+Z) that never throws away a phone's change; changes reach every deck in about a second
- M7: edit keys on the phone (Settings → Edit keys): add, edit, move (hold + tap), delete; action picker and forms built from
  the plugin manifests, choice lists read from the PC (audio devices, apps, OBS scenes…), icon search over all Material
  Symbols, custom pictures from the phone; changes saved to the PC layout file and pushed to every deck
- Auto profile per deck: Off / Switch and stay / Switch and go back

### Fixed
- Program list (Open a program) is now the Start menu's "All apps" list with plain names, so Store apps such as Calculator
  are there; the PC editor shows names instead of full paths
- "Open a web page" with an address without https:// (e.g. twitch.tv/name) now opens
- "Open a program" opens the program in front (it often opened behind other windows); if it is already open, the key
  brings it to the front (Store apps such as Calculator too, also when minimized) instead of opening a second one.
  Recipes that start apps quietly (`noFocus: true`) are unchanged
- Click volume slider always visible in Settings (greyed while Sounds is off), also in full screen

### Added (M2)
- M2: QR pairing with one-time codes, device tokens (hashed on the PC, Keystore-encrypted on the phone), remove phones from the tray
- M2: automatic USB (agent runs adb reverse), Wi-Fi fallback, switch back to USB, mDNS discovery, diagnostics screen
- M2: vibration strength setting; phone pairs under its real name

### Fixed
- Program list (Open a program) is now the Start menu's "All apps" list with plain names, so Store apps such as Calculator
  are there; the PC editor shows names instead of full paths
- "Open a web page" with an address without https:// (e.g. twitch.tv/name) now opens
- "Open a program" opens the program in front (it often opened behind other windows); if it is already open, the key
  brings it to the front (Store apps such as Calculator too, also when minimized) instead of opening a second one.
  Recipes that start apps quietly (`noFocus: true`) are unchanged
- Haptics on HyperOS (drive the vibrator directly), sounds muted in vibrate mode, Quit taking 30 s

### Added (earlier)
- M1: Windows tray agent (.NET 10) with WebSocket deck server, layout builder, localhost test endpoint, en/bg tray menu
- M1: Android deck app (Compose): manual IP connect, key grid with profiles/pages/folders, pending ring, grey when offline, haptics + sounds, keep screen on
- M1: `tools/e2e.ps1` real-phone test over USB (13 checks), CI for agent and Android
- M0: specification documents (architecture, protocol, plugins, recipes, UX, testing, milestones)
- Protocol v1 JSON Schemas with examples and negative fixtures; config schemas (layout, recipes, settings, audio groups, plugin manifest)
- Example configs: Work / Gaming / Stream profiles, ready-made recipe templates (mic, speakers, mute both, work mode, launch work apps, AHK toggle, go live, BRB)
- `tools/schema-check` validator and `tools/devices.ps1`
- CI workflow for schema validation
