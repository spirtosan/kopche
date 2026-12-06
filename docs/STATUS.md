# Kopche — where we are (resume here)

_Last updated: 2026-12-06 (work block M18–M25 started; see "Work block" below). M0–M14, M16 and M17 done; the repo is public (GPL-3.0-or-later) with GitHub Releases. From now on every
visible change updates the user guide (docs/guide, en/bg/ru) and its pictures (`tools/guide-shots.ps1`). While working
run `tools/e2e.ps1 -SkipBuild -Only <part>`; the full e2e at the end of every milestone._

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
- M22 (in progress): [x] PC: UsbHelper + AdbSetup (download Google's platform-tools on request, keep only adb + DLLs +
  NOTICE in %LOCALAPPDATA%\Kopche\platform-tools, check Google's signature), Settings page "USB cable" section,
  tray "Set up the USB cable…" (only while missing), unit tests; [x] phone: "Connected over Wi-Fi…" note (How? opens
  the GitHub guide page usb.md, Don't show again), Android tests; [ ] guide page usb.md (en/bg/ru, incl. HyperOS),
  THIRD-PARTY-NOTICES, protocol.md (settings API usb), e2e part `usbnote`, pictures, commit
- [ ] Full e2e for M18–M22 (one run), then M23 · M24 · M25

**Next step:** M22: write guide `usb.md` ×3 + link it from install/help + README contents; THIRD-PARTY-NOTICES line;
protocol.md rows; e2e part `usbnote` (phone on Wi-Fi shows note:usb; Don't show again hides it); guide-shots (phone
note + PC USB section); commit; then the full e2e.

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
- M20 ✅ code + tests + e2e `pcsettings` + guide text — commit 699ef7d; [ ] pictures (guide-shots run, all languages)
- M21 (in progress): [x] LayoutMerge + MergeAsync + web API (open → tabs, pending, merge) + tray dialog (Replace
  everything / Add to mine…) + editor UI + unit tests written + guide text + guide-shots step `pc-import-add.png`;
  [ ] build + tests, [ ] e2e part, [ ] pictures, [ ] commit
- [ ] Full e2e for M18–M21 (one run), then M22 · M23 · M24 · M25

**Next step:** after the guide-shots run ends: build, run unit tests, add e2e part `import` (open the own export →
add one tab → "(2)" tab on the phone → Undo), take pictures again (bg/en/ru), commit M21, then the full e2e.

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
- M18: [x] rescue code + unit tests (commit 9d62dc6) · [x] e2e: m7 opens the key's tab first (`Tap-Key`), every part
  except network retries once and reports "PASS (2nd try)", new part `rescue` · [x] guide help page (en/bg/ru) ·
  [ ] e2e run of m7 + rescue · [ ] full e2e at the end of M19 (M18+M19 share one full run)
- M19: [x] code (grey + ⊘ badge, a tap runs nothing and says "Turned off in the PC settings") + unit tests written, not yet built
- [ ] M20 · [ ] M21 · [ ] M22 · [ ] M23 · [ ] M24 · [ ] M25

**Next step:** finish the e2e of m7 + rescue (`tools\e2e.ps1 -Only m7,rescue`, run it with
`powershell -Command "& 'C:\...	ools\e2e.ps1' -Only m7,rescue"` — with -File the list arrives as one word), commit;
then build + test M19.

### Decisions made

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

1. Push the overnight and M17 commits and make a release when the user is happy (needs the user's OK).
2. M15 span mode (optional). Small ideas found while writing the guide (USB without adb, …): IDEAS.md.
3. A new release: push a tag `vX.Y.Z` → GitHub builds the PC zip and the signed phone app (`.github/workflows/release.yml`).
   The phone signing key is only in the private notes folder and in GitHub secrets.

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
