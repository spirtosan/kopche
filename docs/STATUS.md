# Kopche — where we are (resume here)

_Last updated: 2026-12-10 (block "M34 + small fixes" done, release v0.7.0, see below). M0–M14, M16 and M17 done; the repo is public (GPL-3.0-or-later) with GitHub Releases. From now on every
visible change updates the user guide (docs/guide, en/bg/ru) and its pictures (`tools/guide-shots.ps1`). While working
run `tools/e2e.ps1 -SkipBuild -Only <part>`; the full e2e at the end of every milestone._

## 2026-12-09 evening: better starting keys — released v0.7.1 — RESUME HERE

- A new Kopche now starts with more keys (`config-examples/layouts/default.json`): *Camera* (all apps) on Work;
  *Party* (game push-to-talk, `Pause`) and *Screenshot* on Gaming; *Mute all*, *Talk*, *Cough*, *Cam on stream*,
  *Stream hears* on Stream. Existing layouts are not touched. Guide en/bg/ru (game-ptt, keep-off-stream) + pictures
  retaken (OBS closed: the "Private" OBS pictures stayed). CHANGELOG under [Unreleased].
- e2e fix: the run used the person's own layout, so it failed once the user's own keys differed from the starting
  ones (Lock PC, Start work, Apps). Now `tools/e2e.ps1` puts the shipped layout in place for the run and the
  person's own layout back at the end (also on a stop). Full e2e: 188 checks, all passed (m12 on the 2nd try).
  Unit tests 380/380, schema check ALL GOOD.
- After an e2e run the REDMI app is reset: set its grid again if it was changed (the user's REDMI: 6x3).
- Released v0.7.1 (user asked). Next session: pick the next step with the user (IDEAS.md).

## Block 2026-12-10: small fixes + M34 "Which app opens which tab"

Planned with the user 2026-12-10. **The user does no manual tests this time.** When all is done and the tests pass:
commit, push and release (v0.7.0) without asking. If something fails: do not release; write what is wrong right here
(the user may miss the chat message). Everything is allowed for tests (OBS, streaming, opening/closing apps).
Back up `%APPDATA%\Kopche` → `%APPDATA%\Kopche-backup-1210` before e2e; put settings/keys back at the end; start
the normal agent with --autostart at the end.

1. [x] Status file tidy-up (old "Next" list)
2. [x] Guide note: HyperOS rotation lock (settings.md, en/bg/ru)
3. [x] "Follow the app in front" default = **Off** (new phones and phones that never chose; user's request)
4. [x] M34: PC editor tab menu → "Opens when…" (list of programs per tab: running now / type / Browse; warn when a
   program already opens another tab; undo); guide en/bg/ru + pictures; tests — built, unit + e2e `tabapps` pass; picture pc-tab-apps.png comes with the guide pictures (GuideTests fail until then). Found + fixed: the PC missed some program switches (Windows does not announce every one): now also looks once a second.
5. [x] m6 long-run miss: passed first try in the full run of 2026-12-10 (nothing to fix this time; the pictures it
   saves on a miss stay in place). Found: tools/foreground.ps1 -Minimize never hands the front to the taskbar (IDEAS).
6. [x] Full e2e, unit tests, schema check, guide pictures — full e2e 2026-12-10: all parts passed first try (m6 and
   the new tabapps too) except m7 "Copy / Paste": the user's Work tab is full now, so the copy went to a 2nd page the
   test did not look at; the test now swipes there (`-Only m7` passes). Layout file unchanged. Schema check ALL GOOD.
   Guide pictures retaken (en/bg/ru, new pc-tab-apps.png; OBS was closed, so the "Private" OBS pictures stayed as
   they were). PC unit tests 380/380. The phone app did not change in this block.
7. [x] CHANGELOG + README, push, tag v0.7.0, check the GitHub release — **released v0.7.0** (2026-12-10): all GitHub
   builds green, release has Kopche-PC-0.7.0-win-x64.zip + Kopche-Phone-0.7.0.apk.

**Block done.** Put back after the tests: keys, settings, audio groups, OBS slots, Twitch login unchanged; the
user's restore points are back as before (the tests' points are in `%APPDATA%\Kopche-1210-testpoints`, safe to
delete; backup `%APPDATA%\Kopche-backup-1210` kept). devices.json keeps the new pairing (the tests pair the phone
again), so the phone's own app settings start fresh: "Hold for Settings" shows once, and **Follow the app in front is
Off** (the new default). Normal agent running (--autostart).

**Please try (when you like):**
1. PC editor: right-click *Gaming* → **Opens when…**: start a game first, click it under *Running now*, Save.
2. Phone: Settings → Follow the app in front on the PC → *Switch and stay*; bring the game to the front → Gaming opens.
3. Add a program that already opens another tab: Kopche asks before moving it.
4. Guide (tray → User guide) → Phone settings → "Follow the app in front": new text and picture.

Next: pick the next step with the user (IDEAS.md).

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
| M14 | User guide en/bg/ru with automatic pictures from a demo setup, shown by the PC app (tray → User guide); public repo, releases |
| M16 | Backups and stream privacy (overnight): restore points + Export/Import; Private chat / Work call / Hold to mute / "What the stream hears" (OBS only); weekly automatic backup copy |
| M17 | Settings without Notepad: PC editor Settings page (risky actions on/off at once, phones follow; language) and tray Restart Kopche (refused with the line number when settings.json is broken) |

After M13: the settings button on the phone is a gear whose hole is the connection dot (long-press opens Settings).
After M14: the PC app starts with Windows (on by default, tray tick "Start with Windows"; a second copy quits quietly).
Also after M14: "Hold for Settings" hint by the gear on the phone until Settings opens once (e2e part `hint`).

## Overnight job (2026-12-06) — done, waiting for the user's try

The user's brief (kept in the private notes; summary): Part 0 (done before: start with Windows, settings hint) →
**Part 1** restore points + export/import (PC side, phones update by themselves) → **Part 2** "Private from stream"
(OBS source slots, Private chat / Work call / Hold-to-mute keys, reminder pulse, "What the stream hears" tile,
guide page "Keep things off stream") → **Part 3** (bonus) weekly automatic export. Add milestone "Backups and stream
privacy" to docs/milestones.md. Commit only: no push, tags, releases. Finish each part fully (code, tests, guide
en/bg/ru + screenshots, docs, commit) before the next. End: full e2e, this file updated, try list (max 5).

Start-up check (2026-12-06): phone visible by serial, awake on USB; .NET + Android builds OK; OBS 33.0.1 with
websocket (password read from OBS's config); PC never sleeps (screen off after 5 h). Node.js was missing: the user
installed it, a PC restart was needed — after the restart check `node --version` and run `tools/schema-check`.

User's answers (no more questions tonight; unsure → simplest safe option, write it under "Decisions made overnight"):
- OBS: free to start/close it and change anything (test sources, scene collections, screenshots). The camera is
  covered; the headset works. Recording is fine. (Going live was allowed, but not needed: stay with recordings.)
- Pictures/files on drive C may be used. **Don't use drive D or network drives** (personal data).
- Web searches allowed (e.g. Fortnite voice chat output device).
- Back up `%APPDATA%\Kopche` to `%APPDATA%\Kopche-backup-overnight` before the first test that writes there; put it
  back at the end. Restore-points list = a page in the PC editor (tray opens it). Part 3 tested with a local folder only.

Found in the code: the editor writes `default.json.bak` (one previous copy) and has page-only undo; `press` has only
`tap`/`long` → "Hold to mute" needs press down/up = [PROTOCOL CHANGE]; OBS scene slots (obs-slots.json) are the model
for source slots.

### Decisions made overnight

- Milestone "Backups and stream privacy" is **M16** in docs/milestones.md (M15 span mode keeps its number).
- Restore points list = a panel in the PC editor (button "Restore points" at the top); tray → Backups → Restore points…
  opens the editor with it. Export / Import are in the tray (Windows dialogs) and in that panel too.
- Restore points don't carry key pictures (pictures are stored by content and never change or get deleted); exports do.
- `obs-scenes.json` (a cache of OBS's scene list) is not carried; `state.json` (what is muted right now) neither.
- settings.json in every zip has no secrets (anything named password/token/secret/apiKey) and no this-PC-only values
  (port, test endpoint, Start with Windows, adb, editor port, backup folder, OBS host/port/password/enabled). When a zip
  is put back, these are kept from this PC — so restoring an old point never turns Start with Windows back on, and an
  import never loses this PC's OBS password.
- Changing only this-PC-only settings (e.g. the Start with Windows tick) makes no restore point.
- After a restore, settings that can change while running are read again (risky actions on/off, speaker/mic devices);
  language and port take effect at the next start.
- Labels are stored as a reason + detail and shown in the reader's language; a name the person typed is shown as is.
- On quit, an open editing session gets its finished ("Auto") point at once (the 30-minute timer would be lost).
- "Undo the restore" = restore the "Before restore" point; the PC editor shows an Undo bar for it after a restore.
- Older format: a zip without a manifest (an older Kopche, or the settings folder zipped by hand) is converted.
- Part 2: source slots are fixed jobs (mic, desktop audio, game, Discord, music, camera, private overlay; no own slots)
  and are chosen at the end of the existing "OBS scenes" screen (phone) / panel (PC) under "Sources", not a new screen.
- What a private key changed is kept in `private-modes.json` (this PC only, not in backups), so a Kopche restart in the
  middle of a private chat still undoes it correctly. If you put everything back in OBS by hand, the key goes off.
- "Work call" hides the camera in every scene that shows it (not only the live one), so switching scenes during
  the call can't show it; the second press only switches back if you are still on the BRB scene.
- "Private chat" shows the private overlay only in the scene that is live when you press it.
- Reminder minutes are a setting of each key ("Remind me after", default 5, 0 = never), not a global setting.
- "Grey with a reason": grey + "!" badge when a needed source is not chosen / gone; grey without "!" = OBS closed; a
  tap says the reason in the phone's language.
- "What the stream hears" tile: mic, game, Discord, camera (only chosen ones). Nested scenes are not looked into.
- Hold to mute: the phone sends press down / up; if the connection drops while held, the phone sends "up" when it is
  back. An old phone app sends a tap, which does nothing.
- Fortnite: party voice comes from the game itself, so Application Audio Capture of Fortnite includes it; its
  "Voice Chat Output Device" setting reportedly doesn't work with Proximity Chat. Guide advice: party in Discord, or
  mute the Game source for a private moment.
- Tests with the real OBS use a separate scene collection "Kopche test" (tools/obs-test.mjs); OBS is switched back to
  your own collection afterwards. The "Kopche test" collection stays in OBS (OBS can't delete it from outside).
- Part 3: the automatic copy setting lives in `auto-copy.json` (this PC only), not in settings.json, so a restore or
  import never changes where this PC copies to. The weekly copy has no restore points (keeps it small). File name
  `Kopche backup yyyy-MM-dd HHmm.zip`; only those files count for "keep 8". First check 2 minutes after start,
  then hourly (start-up is never slowed). Google Drive is found by its usual folders or a drive labelled "Google…"
  (drives C and D are not scanned for it).
- Guide pictures for this page: a new `--demo-obs` start option (demo setup, but OBS connected and keys really run).

- End of the night: `%APPDATA%Kopche` was put back from `Kopche-backup-overnight` **except `devices.json`**: the
  tests re-paired the phone, so the old pairing no longer works; the new one (same phone) is kept and the phone is
  connected. The backup folder is left in place: delete it when you are happy.
- Full e2e: first run found 2 test problems caused by tonight's changes (the phone's own tab choice hid the private
  test tab; Settings got a "Save restore point" row so the test had to scroll further) — both fixed and passed.
  Second full run: all passed except 2 checks in "edit a key on the phone" (the phone switched tabs by itself in the
  middle); that part passes when run alone (`-Only m7`), so it is noted in IDEAS.md as a flaky test, not a bug.

### Needs you in the morning

- Try the list in the final message (max 5). Nothing was pushed: `git log` shows the night's commits on `main`.
- Tray dialogs (Export, Import, Automatic backup copy) were built and the code behind them tested, but the Windows
  dialogs themselves were not clicked by Claude: please open each once and say if the wording reads well.
- OBS pictures for the guide page "Keep things off stream" (Claude can't screenshot OBS's own windows): optional
  pictures of (1) adding *Application Audio Capture*, (2) *Settings → Audio → Desktop Audio: Disabled*,
  (3) the camera's *Deactivate when not showing* tick. The page reads fine without them.
- OBS now has an extra scene collection **"Kopche test"** (used by the tests). OBS is back on your own collection; you
  may delete "Kopche test" in OBS (Scene Collection → Remove) or keep it for testing.
- Feel: does the reminder pulse look calm enough? Is the "Hold to mute" release quick enough?
- The Fortnite note in the guide is based on player reports (Voice Chat Output Device vs Proximity Chat); check it
  in the game if you use Fortnite party voice.

## M17 (2026-12-06) — waiting for the user's try

Tray → Settings… / Restart Kopche; e2e part `settings`; guide pages and pictures in en/bg/ru. The guide-shots
script now takes the Settings page and the tray menu too (`-SkipObs` leaves a running OBS alone). Ideas found on the
way (start with a broken settings.json, grey keys whose action is off): IDEAS.md.

## Work block M18–M25 (started 2026-12-06) — RESUME HERE

The user's brief (planned in chat 2026-12-06; the list is in docs/milestones.md "Work block"): M18 broken files never
stop Kopche (+ e2e m7 fix + retry-once safety net) → M19 grey turned-off keys → M20 more Settings page (OBS, Start with
Windows, deck port) → M21 import replace/add → M22 USB without adb (ship adb.exe, Wi-Fi note, guide page) → M23 mute on
stream per app + create OBS audio sources (verify not-running app capture first; ask if impossible) → M24 guide tip
Game/Window Capture → M25 en/bg/ru text sheet (.xlsx outside git, user marks it, then fix all).

Rules for this block: small steps, commit after each, update this section after each step (done / next / resume).
**Commit only — no push, tags or releases until the user says so.** Each milestone ends with tests, full e2e, guide
en/bg/ru + pictures, a try list (max 5). Back up `%APPDATA%\Kopche` to `%APPDATA%\Kopche-backup-m18` before tests that
write there; put it back at the end (keep a fresh pairing if tests re-paired the phone). New ideas → IDEAS.md.
Unsure → simplest safe option, noted under "Decisions made" below.

Start-up check (2026-12-06): local main = origin/main (all pushed), last release v0.1.0 (no release for overnight + M17);
phone visible by serial; .NET build OK (264 unit tests), Android build OK; Node v26.14.0; schema-check 100 OK.
Note: the user's own Kopche runs from the Debug build folder, so it must be stopped before building (the e2e does that);
start it again at the end of a session.

### Progress

- [x] Housekeeping: IDEAS.md M12/M14 ticked, M15 parked, M18–M25 added to milestones.md.
- M18 ✅ code + tests + e2e (`rescue`, m7 tab fix, retry-once net) + guide — commits 9d62dc6, ea226c6
- M19 ✅ grey ⊘ keys, a tap runs nothing — commit cd39701 (e2e `offkeys` passed)
- M20 ✅ code + tests + e2e `pcsettings` + guide + pictures — commits 699ef7d, cd06541
- M21 ✅ Import: Replace everything / Add to mine (tick tabs+keys, "Name (2)", restore point first, Undo) + e2e
  `import` + guide + pictures. Also fixed an old bug: the editor's restore-point calls (open/import/restore/rename/
  delete) answered with an empty "task" object, so Import from the PC editor did nothing.
- M22 ✅ USB helper (Google's adb downloaded on request, signature-checked), Settings "USB cable", tray item,
  phone "Connected over Wi-Fi" note, guide usb.md (incl. HyperOS), e2e checks in part `network`, pictures
- M24 ✅ guide tip Game/Window Capture (keep-off-stream.md, en/bg/ru)
- M23 ✅ "Mute on stream" key (obs.app.mute, state obs.app.muted) + "Create OBS audio sources for me" (section
  obs.appaudio, PC editor + phone dialog, confirm, Desktop Audio muted not deleted, Undo) + e2e part `appaudio` with
  the real OBS test collection + guide (keep-off-stream, actions) + pictures pc-obs-apps / phone-app-sounds
- full e2e ✅ ALL PASSED (166 checks; m11, m12, rescue needed their one retry)
- M25 step 1 ✅ the sheet is in the private notes folder (not in git): `Kopche-texts-en-bg-ru.xlsx`, 895 rows (app
  texts + guide sections), 57 with Claude's notes; the scripts that made it are next to it (`m25-tools\`).
  "батерия" is right everywhere. Open question for the user: Bulgarian "ти" or "вие" everywhere.
- M25 decision (user, 2026-12-06): Bulgarian uses the polite "вие" form everywhere (Натиснете, not Натисни): app
  texts (phone, PC editor, tray, messages) and all bg guide pages + pictures. To do as M25 step 2.
- M25 step 2 ✅ (2026-12-06) polite "вие" form everywhere in Bulgarian: phone, tray, PC editor, actions, messages, all
  bg guide pages + pictures (commits 1952276, 77e8e8c). Buttons too (Запазете, Изтрийте, Отменете). Windows/Android
  button names in the guide match those systems (Разрешаване на достъп, Инсталиране). Other fixes only if the user
  reports wrong texts from the sheet. E2e: the full run stopped at `import` (editor page not loaded yet: the
  test now waits up to 30 s); the parts from `settings` on were run again: all passed (`rescue` on its second try).
- M26 (parked): OBS backup inside restore points: only if the user decides (see milestones.md, IDEAS.md).
- Release **v0.2.0** (2026-12-06) with everything above.
- User (2026-12-06): Russian counts as checked (M14 done); the open try lists count as OK unless the user says
  otherwise (an Export was already made by hand). M15, M26, light theme: parked. Home Assistant etc.: can wait.
- Settings check at the end: %APPDATA%\Kopche keys and settings are the same as %APPDATA%\Kopche-backup-m18 (the
  tests put their changes back), so nothing was restored. Both backup folders can be deleted by the user.

## M27 Twitch chat on the deck (2026-12-06) — RESUME HERE

User's decisions: more tabs on wide screens (b); one mixed chat tab, Twitch only for now (YouTube / Kick parked);
no keys on the chat tab; channel name on the PC Settings page; the chat tab is removable like any tab.

- Step 1 ✅ tabs by screen width (3 upright, up to 6 wide; `TabLimit` on the phone, `profilesShown` ≤ 6).
- Steps 2–3 ✅ PC: settings.json `chat.twitch` (Settings page, a name / @name / twitch.tv link), anonymous Twitch
  reading only while a chat tab exists, message `chat`, profile `kind: "chat"`, `/emote/<id>` (pictures kept in
  `cache\emotes`). Checked once against a real live channel (`KOPCHE_LIVE_TWITCH=<channel>` runs that test).
- Step 4 ✅ phone chat tab + "Add chat tab"; PC editor chat button, Settings → Chat tab, a note instead of keys.
- Step 5 ✅ e2e part `chat` (adds the tab with the phone's button); guide page `chat.md` (en/bg/ru) + pictures
  (`phone-chat.png`, `pc-chat-settings.png`; guide-shots section 6 with made-up chat). The guide now also says how
  many tabs fit (step 1 had missed it).
- "Add chat tab" on the phone also puts the tab at the top when the phone's tabs were picked by hand (if there is room).
- Found on the way: PC Settings pictures showed this PC's adb folder (with the Windows user name) and a stray "null"
  under USB cable; both fixed, pictures retaken (the old picture is still in git history and in v0.2.0).
- Full e2e, two runs (2026-12-07): run 1 failed m6 (4 checks) + chat (the tab was not at the top after m6: fixed);
  run 2: only m7 "add a wait step…" failed twice. m6, m7, chat and hint+keys+m6 all pass when run again
  (alone or together): timing in the long run, not the chat. `rescue` passes on its 2nd try, as before.
- Release **v0.3.0** (2026-12-07): pushed, GitHub release with the PC zip + APK. Release notes now come from this
  version's CHANGELOG section (workflow); v0.2.0's notes were filled in the same way.
- User (2026-12-07): the Windows user name / adb folder in pictures is not a secret (no history rewrite).

## M28 Swipe between tabs (2026-12-07, overnight) — done

- Swiping past a tab's last page opens the next tab at the top; back from the first page = the tab before (its last
  page). Only tabs at the top; the chat tab is one page; a soft tick (no sound) on a tab change. Phone Settings →
  This screen → "Swipe left/right past the pages to change tabs" (on by default). Phone only, no protocol change.
- Tests: unit `SwipeTabsTest`, e2e part `swipe`. Full e2e passed (`rescue` on its 2nd try, as always).
- Also fixed: a flaky PC test (read the layout file while Kopche wrote it); guide-shots scrolls lists both ways.
- Guide en/bg/ru: deck (with an example), settings (also "up to 6 tabs", missed in M27), chat. Release **v0.4.0**.
- Waiting for the user's try in the morning.

## Work block M30 → M26 → M29 (overnight 2026-12-08) — done, waiting for the user's try — RESUME HERE

Done (commit only, nothing pushed): M30 stream keys (Camera on stream, Camera for all apps, Talk), M26 OBS backup in
restore points, M29 "Twitch: game and title" key. Unit tests 356/356, schema check ALL GOOD, e2e part `stream`
(real OBS + real Windows camera switch) and the full e2e: see the try list below. The user's own deck, OBS source
jobs, the OBS backup tick and the Twitch login were set up on the user's PC (details: private notes,
`STREAM-SETUP-HANDOFF-2026-12-08-progress.md`).

Findings (also in docs/milestones.md):
- Windows' camera switch can't be flipped through the registry (Windows ignores it): Kopche presses the switch on the
  Settings page through UI Automation, with the window off screen. OBS cameras stay frozen after the switch comes back
  on: Kopche refreshes OBS's video capture sources then.
- A Windows per-app sound mute also silences OBS's app sound capture of that program. A per-app *mic* (capture
  session) mute does nothing: the game-mic part of Talk is not built (question for the user).
- Twitch's refresh tokens for public clients work once: each refresh stores the new one (twitch.json, DPAPI).
- Full e2e (end of block): all parts pass. It first found three things, fixed in 7d8d435: the "Camera for all apps"
  key's own Settings flash let "OBS in front → Stream" move the deck to another tab (now ignored by the foreground
  watcher, a real bug); the import box drew a stray "null" when the file had no OBS part; the m6 tab-hiding check
  assumed a deck with only Work/Stream/Gaming. Reruns `m6`, `import`, `stream` all green on the first try.

Open: the game-mic question (whole-mic mute / the game's input device / the game's push-to-talk); push + release when
the user says so; M31 full screen in one move (plan with the user first).

## M32 — Game push-to-talk key (done 2026-12-08, commit only)

Why: games keep their mic open, so Windows can't mute one game's mic (spikes: capture-session mute and a per-app
silent input device both fail with Fortnite; details IDEAS.md "Game mic for Talk"). Planned with the user: deck key
**Game push-to-talk** (`game.ptt`): Kopche holds the game's push-to-talk key (default `Pause`) only while a program of
an app group (default `games`) is in front; amber + ⏸ while waiting (game not in front, or Talk on), green while held;
Talk pauses / resumes it; a hand release of the same key is pressed again (low-level hook only while holding); not
remembered after a restart; let go on exit. Works right away (not a risky action). New look `paused` via
`dynamic.look` `[PROTOCOL CHANGE]`; the phone needed no change.

- Tests: unit (GamePttTests, deck-level test, Talk pause), schema check, e2e part `gameptt` (Character Map as a
  stand-in game, Windows' key state). Guide page `game-ptt.md` en/bg/ru + pictures (demo copy sends no keys).
- Real Fortnite test (user): key off after start (by design), on by hand, amber on Alt+Tab and back to green,
  hand presses re-held (log). **Open:** did Fortnite react to Pause sent by Kopche (start sound / mic icon)?
- The user's deck: "Party" key added on the Gaming tab (games | Pause).
- Full e2e (end of M32): every part passed, some only after fixes or a second run: `m7` failed twice in the full run (tap
  timing; passed when run again), `import` then stopped on its leftovers (passed alone); `chat` assumed no chat tab,
  but the user has one, and its clean-up deleted it (the file came back). Fixed: the chat part now sets the person's
  own chat tab aside and puts the file back. `swipe` and `rescue` passed on the second try.
- Found: some key labels are cut (e.g. "Стриймът чу…"): the user wants to look at it later (IDEAS.md).
- Picture script: the "Program sounds" window sometimes still loads when tapped; it now waits for the list.

### Session 2026-12-08 evening — done (commit only, not pushed)

1. **Tray tooltip** read `Kopche â€“ No decks connected`: the source itself had the garbled dash (also the "last seen"
   placeholder in the deck list). Fixed; a test now fails on garbled characters in agent, app and guide texts.
2. **M33 Key names that fit** (planned with the user, see milestones.md): auto-fit on the deck (smaller icon first,
   then smaller letters; keys with small icons in a row or a number get two lines too); optional **Short name on the
   key** (`shortLabel` `[PROTOCOL CHANGE]`: layout file + editor form; the PC sends it to the deck as the key's label,
   the full name stays in the form) on the phone and the PC editor; the phone form shows the key at its real size and
   an orange note when the name will be cut. e2e part `labels`; guide en/bg/ru "Long names" + picture.

After the user's try (same evening): "Twitch: LoL" was still cut on their 5×3 grid (a name that only just fits on one
line wrapped when drawn): the fit check now keeps a small margin; seen fixed on the real deck. Tray said "No decks
connected" while a deck was connected: the tray counted before the phone was marked as logged in (old race); it now
counts the server's connected phones (test added). Note: e2e runs leave the agent running in test mode: start the
normal agent again after a run (the user saw the test copy's tray).

## Overnight 2026-12-09 → 12-10 — done, tried, released v0.6.0

Planned with the user (2026-12-09 evening). **Commit only: no push, tags or releases** (release v0.6.0 together
tomorrow). Small steps, commit + update this list after each. Claude's limit resets ~04:10: if a session stops, continue
from the first unchecked item.

Rules tonight (user): OBS may be closed/started/changed (use the "Kopche test" collection), camera free, going live on
Twitch allowed (prefer recordings), C: free to use; **never delete files on drive D or on network drives**. Back up
`%APPDATA%\Kopche` → `%APPDATA%\Kopche-backup-night1209` before tests that write there; put it back at the end. Also back up
`%APPDATA%\obs-studio` before the "Put back OBS" tests and put it back. At the end: start the normal agent (--autostart).

1. [x] m6 grid fix (passes, `-Only m6`): build APK, unit tests, `-Only m6`. First run: m6 failed twice at "auto: grid follows the screen
   again" (+3 checks after it). Cause: the test's landscape pin wrote `settings put system user_rotation 1`, which on
   HyperOS turned the screen UPRIGHT (checked by hand). Now `cmd window user-rotation lock 1` / `free` (checked: stays
   landscape). Then: HyperOS also MOVES the lock to the rotation an app asks for (Portrait), so the test pins again
   after tapping Auto (IDEAS: guide note?). Also: `-Only m6,obsback` with -File came as one text → now split on commas.
2. [x] Test reliability: `rescue` compared the put-back files with the files as they were, but Kopche keeps a "last
   good" copy only when it READS a file, and earlier parts write settings.json straight to disk; it now compares with
   the last good copies (passes first try). `swipe` passed first try in the full run. Still open: m6 portrait/auto
   misses now and then in the long run only (alone it passes; 4 alone/short runs passed tonight): seen once, the grid
   turned to 3x5 but the screen had not turned within 5 s, then "auto" kept the portrait grid. Now waits 9 s and saves
   `m6-portrait-fail.png` / `m6-auto-fail.png` + the rotation state when it misses. m7 "Remove the action" passed on the
   2nd try once (tap timing; Tap-In now scrolls half-shown controls into view first).
3. [x] F11 warning in the key form (phone + PC editor) and the guide (en/bg/ru) — built, unit tests pass (phone + 372 PC); seen on the phone with the next e2e run
4. [x] "Put back OBS" from the tray (after an OBS reinstall), tests, guide + pictures — built: tray → Backups →
   Put back OBS… (newest point or weekly copy with OBS, or Choose a file…; OBS open → "close OBS, Try again"),
   BackupService.NewestObs + unit test, /test/tray-open, tools/dialogs.ps1 (UI Automation + PrintWindow), e2e part
   `obsback` PASSES (all 4 checks, real OBS), guide en/bg/ru text; picture pc-obs-putback.png comes from guide-shots
   (not taken yet: GuideTests fail until then). Found: OBS started with --minimize-to-tray can't be closed by its window.
   Backups made: %APPDATA%\Kopche-backup-night1209 and %APPDATA%\obs-studio-backup-night1209.
5. [x] Twitch category picker in the "Twitch: game and title" form, tests, guide + pictures — PC part built
   [PROTOCOL CHANGE]: options `query` + catalog param `search` (manifest `optionsSearch`), source `twitch.categories`
   (Twitch search; no text = own category + top 40), unit tests; phone form + list ask again as you type (built); PC editor datalist built; e2e part `twitchcat`: PC search PASSES (real
   Twitch), phone form + Choose… list PASS (first try). Found on the way: the suggestions sat below the visible part
   of the form; now they scroll into view when they arrive and go away after a pick.
6. [x] Full e2e (04:30): all passed except m6 (see 2; passed right after with `-Only hint,keys,m6` and `-Only m6,rescue`),
   m7 on its 2nd try. PC unit tests 376/376, phone unit tests pass, schema check ALL GOOD. Guide pictures retaken.
   Put back: the user's 5 older restore points (pushed out by tonight's test points; the test points are kept in
   `%APPDATA%\Kopche-night1209-testpoints`, safe to delete). Settings and keys were unchanged; devices.json and
   twitch.json kept as they are now (phone pairing, fresh Twitch login). Phone rotation: free, as before. OBS
   folder unchanged (backup `%APPDATA%\obs-studio-backup-night1209` kept). Normal agent started (--autostart).

**Please try (2026-12-10):**
1. Tray → Backups → **Put back OBS…**: the dialog names your newest backup with OBS. Press Cancel (or try it with
   OBS open: it asks you to close OBS and press Try again).
2. Phone: add a key → Twitch: game and title → type "fort" in Category: Twitch names appear under the box; tap one.
3. Same form → **Choose…**: the list has a search box; type a game.
4. PC editor: the same Category box shows Twitch names while you type.
5. Phone or PC key form: a Press keys shortcut with **F11** shows the orange note.

User tried it 2026-12-10: OK. Released **v0.6.0** (2026-12-10). Next: pick the next step with the user; m6 long-run miss still open (pictures saved when it misses).

Parked (user 2026-12-09): "Full screen" key action (the deck already has full screen).

## M31 — Full screen in one move (built 2026-12-08 night, commit only, waiting for the user's try)

Planned with the user (vertical swipe was their idea; compared with Gemini's list): swipe **up** on the keys = full
screen, **down** = bars back; it must start in the middle of the key area (not the top/bottom 20 %), only a clearly
vertical move counts, the key under the finger is not pressed (the swipe takes the touch), off on the chat tab. Small
full screen button next to the gear (works everywhere). Settings → Dedicated deck: a switch for each (on by default);
the old Full screen switch stays. First button tap shows a tip about the swipe (once).

- Tests: unit `FullScreenSwipeTest`, e2e part `fullscreen` (swipe on/off, no key pressed, edge swipe ignored, button,
  chat tab, both switches off). Guide en/bg/ru "Full screen" (deck.md) + settings.md + picture `phone-fullscreen.png`.
- Full e2e: everything passed except part **m6** "small grid … 2nd page" (and "portrait" on its retry, a leftover of
  the first miss). **Not caused by M31:** the app from before M31 (f291f58) fails the same way. Seen in the events:
  the first "Rows −" tap after the portrait/auto check sends a turned grid (3x4 instead of 5x2). Look at it next.
- Pictures: the green dot next to the button in the pictures is Android's own "mic/camera in use" dot (status bar).

### Next session (decided with the user 2026-12-08 evening)

Released **v0.5.0** (pushed + tag) the same evening: M26, M29, M30, M32, M33 and the tray fixes.

1. **M31 "Full screen in one move"** — built 2026-12-08 night (see "M31" above). The user tried it: everything OK;
   pushed 2026-12-08 night (no new release tag yet: ask whether to release v0.6.0).
1b. **First next session: fix the m6 "small grid" miss.** Not only a test problem: after the orientation check, the
   first "Rows −" tap in Settings sent a turned grid (3x4 instead of 5x2), so a person who turns the screen and then
   changes Rows may get the wrong grid too. Find why the phone still holds the portrait grid, fix, run m6 + full e2e.
   2026-12-09: likely cause found: "auto" follows the motion sensor, so a phone lying flat/upright turns back to
   portrait after the check (then "Rows -" rightly makes a tall grid). e2e m6 now pins landscape during those checks
   (phone's rotation setting put back after, also on failure) and checks the screen really is landscape. App: the
   "already asked for a turned grid" note is cleared when a fixed orientation is picked (it could block the next ask
   in auto) + a log line per ask. **Still to do: build, unit tests, `-Only m6`, then full e2e** (postponed: the user
   was playing).
1c. 2026-12-09 (user): the "Discord sound" key (Ctrl+Shift+F11) resized the Fortnite window. Likely: key presses had
   no scan code, so the game missed Ctrl/Shift and saw a bare F11. Fixed in InputService (scan code like the game
   push-to-talk key). Built + unit tests pass (372). User's try: still resized: Fortnite switches full
   screen on F11 with any Ctrl/Shift. Fix (user's choice): Discord "Toggle Deafen" moved to Ctrl+Shift+F9 (the user
   sets it in Discord; their key file changed, backup default.json.before-f9). Idea for later: a note in the guide /
   key form when a shortcut uses F11 (games take it).
1d. 2026-12-09 (user): Party (game push-to-talk) stopped working after a few minutes. Logs: phone not involved, PC
   held Pause the whole time with nothing happening: Fortnite forgot the held key (a hand press fixed it). Fix:
   key-down repeat every 500 ms: did NOT help (Fortnite ignores a repeated down; Alt+Tab = up+down brought the voice
   back). Now: every 3 s HeldKeys lets go for 15 ms and presses again (own events marked, hook ignores them).
   Worked, but Fortnite plays its talk sound on every press (every 3 s). Test with refresh off (user): Fortnite
   forgets the key when a menu opens or closes (Esc menu; closing the inventory by click). **Final:** HeldKeys
   refreshes (15 ms let-go) 300 ms after a real Esc key-up or a mouse-pointer change (shown/hidden/held in, polled
   every 150 ms while a key is held); no timer. Log line "Held keys refreshed after <reason>": the pointer check
   catches Fortnite's menus. **User: "You nailed it"** (2026-12-09). Guide en/bg/ru "Game menus" + CHANGELOG.
2. After M31: **faster tests** — think about it. The user: tests may stay long as long as they are reliable.
4. Choose the next milestone with the user (candidates: "Full screen" key action; "Put back OBS" from the tray;
   Twitch category picker; push-to-talk on a mouse side button; which app opens which tab in the PC editor).
3. The empty key form seen once in e2e (artifacts/e2e/labels-full-fail.png): check only if it shows up again.

User's decisions on the other ideas (2026-12-08):
- Game push-to-talk on mouse side buttons: good idea, not urgent (the user's side buttons are taken in games:
  weapon change in Fortnite, summoner spell in LoL).
- Which program opens which tab from the PC editor: a possible feature only (not sure it's needed).
- "Put back OBS" from the tray after a reinstall: worth it, later.
- "Make this deck reliable": counts as working unless proven otherwise.
- Full en/bg/ru side-by-side check: from time to time in the future, not now.

## Plan of the block (2026-12-07)

Plan: docs/milestones.md "Next work block". The user's own stream setup (what was already done in OBS, decisions,
open questions, the night's checklist) is in the private notes: `STREAM-SETUP-HANDOFF-2026-12-07.md`. Read it first.
**Start only when the user says "start".** Commit only (no push / tags / releases).

**Before M30:** open (all waiting on the user, nothing started):
- M27 try list (counts as OK unless the user says otherwise): channel on PC Settings, Add chat tab on the phone,
  readability while live, New messages button, more tabs sideways.
- Parked: YouTube / Kick in the chat tab, M15 span mode, M26 OBS backup, light theme. Can wait: Home Assistant etc.
- Later: "Make this deck reliable" with a real phone restart; full en/bg/ru side-by-side text check (IDEAS #8);
  text fixes only when the user reports some.
- Maybe: the long full e2e has an occasional timing miss in a random part (m6 / m7) that passes when run again.

Decisions: the PC relays chat (one connection, works on a USB cable without internet); decks get `chat` messages only
when their layout has a chat tab; the PC keeps the last 100 lines, the phone 200; lines go out in batches (200 ms).


### Decisions made

- M23: probe first: a source made for a program that is not running catches its sound once it starts (window
  "::<exe>", priority "match by program"). Sources are named "<Program> (app sound)" (bg/ru translated). "Mute
  Desktop Audio" mutes every whole-PC capture (Settings → Audio Desktop Audio and Audio Output Capture sources).
- M23: OBS 32 (canvases) answers RemoveInput with OK but keeps a source that is still in a scene, so Undo removes the
  scene items first (the last one going removes the source). The fake OBS in the tests now acts the same way.
- M23: on the phone, programs are typed (the PC's files can't be browsed from the phone); the PC editor has Browse
  (only the file's name is used). The "running now" list never reads window titles. The guide pictures use a fixed
  demo list (--demo), not this PC's programs.
- M18: recipe files are rescued too (a broken recipe stops the layout from loading). A layout that is valid JSON but
  can't be used (e.g. no profiles) counts as broken and has no line number in the message. A broken recipe with no
  last good copy and no built-in one is just moved aside ("started without it").
- M18: the quiet copies live in `last-good\` (not in restore points or exports). Wrong value types in settings.json
  (e.g. `"port": "abc"`) count as broken too.
- M18 tray: a warning balloon (15 s, also at sign-in) + a "⚠ A settings file was broken — show" item at the top of the
  tray menu until the next start; it shows all messages and offers to open the folder.
- e2e safety net = per part: a part with a failed check runs once more from the deck screen; the table shows
  "PASS (2nd try)" with the first try's failed checks. Not for `network` (it ends unpaired).
- M20: "Start with Windows" on the page is null (hidden, with a note) in test runs; the demo (--demo) gets an
  in-memory switch so guide pictures show it. The OBS password is never sent to the page (only "a password is
  saved"); empty box = keep it; "Use automatic" removes it (OBS's own setting on this PC is read). Port: phones
  remember the port from pairing, so the warning says "pair them again" (not "they find it").
- M21: "Add to mine" lives in the PC editor (ticking needs a list); the tray's Import dialog has "Replace everything"
  and "Add to mine…" (opens the editor with the file). autoSwitch of an added tab is not carried (it would fight with
  own tabs); OBS scene keys are left out; per-phone placements are not carried. Recipes come in
  `recipes/imported-<time>.json`.
- M22: adb.exe is NOT shipped. Google's ready-made platform-tools come under the Android SDK License Agreement
  (it allows use, not passing on); only adb's source is Apache-2.0. Safe option: Kopche downloads Google's official
  zip from dl.google.com when the person clicks "Get Google's adb" (a confirm names Google's terms), keeps only adb,
  and checks each file carries a valid Windows signature from Google LLC. An installed adb is always preferred.
  The phone note shows once per app start on Wi-Fi, hides by itself after 20 s; "How?" opens the public guide page on
  GitHub (the PC guide is only reachable on the PC itself).
- M21: editor endpoints in docs/protocol.md §5.5 are local HTTP for the PC page only (not deck messages), so no
  schema files were added.
- M19: the whole key is grey if any of its steps (incl. both "if" branches and called recipes) is turned off; a tap
  then runs nothing at all (not even harmless first steps). Badge "⊘" (no new protocol fields: look `unavailable` +
  badge). The error text is now "Turned off in the PC settings" (same words as the guide heading).

## Next

See the block at the top. Releases: push a tag `vX.Y.Z` → GitHub builds the PC zip and the signed phone app
(`.github/workflows/release.yml`, `tools/release.ps1`). The phone signing key is only in the private notes folder and in
GitHub secrets. Ideas waiting for the user: IDEAS.md.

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
