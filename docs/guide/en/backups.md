# Move to another PC and backups

Kopche keeps your keys safe in two ways:

- **Restore points** — Kopche saves your keys and settings by itself, on this PC. If a change goes wrong, go back.
- **Export / Import** — one file with everything. Use it to move to a new PC, or keep it somewhere safe.

## Restore points

### When Kopche saves one by itself

| When | Name in the list |
|---|---|
| The first change after a quiet time (30 minutes without changes) | *Before editing · Gaming tab* |
| A long editing session: at most one every 20 minutes | *While editing · Gaming tab* |
| 30 minutes after your last change (the finished keys) | *Auto · 3 keys changed* |
| Just before an import | *Before import* |
| Just before you go back to a point | *Before restore · …* |

It does not matter where you change things: on the phone, in the PC editor, or in the files by hand.

**Example.** At 20:00 you start moving keys on the phone. Kopche saves *Before editing* (the keys as they were at
19:59). You stop at 20:10. At 20:40 Kopche saves *Auto · 6 keys changed* (the keys as you left them).

### Save one yourself

Before a big change, save a point with a name you will recognise:

- on the PC: right-click the Kopche icon → **Backups → Save restore point**, or
  **Edit keys… → Restore points → Save restore point** (type a name first, if you like);
- on the phone: hold the gear → **Save restore point**.

![Save restore point on the phone](img/phone-restore-point.png)

### See the list and go back

Right-click the Kopche icon → **Backups → Restore points…**. The PC editor opens with the list:

![The list of restore points](img/pc-restore-points.png)

- **Restore** — go back to this point. Your phones change at once.
- **Rename** — give it a name. A named point is kept until you delete it.
- **Delete** — remove it.

**Undo a restore.** Before every restore Kopche saves your keys as they were (*Before restore*). After a restore the
editor shows **Undo** at the top. Clicked away? Restore the *Before restore* point from the list instead.

If the phone was in edit mode, it closes edit mode and says *Settings were restored*. Nothing is left half-saved.

### How many are kept

- The last 50 automatic points, and one per day for the last 30 days.
- Points you saved yourself or renamed: until you delete them.

They live in `%APPDATA%\Kopche\backups` (tray → **Open config folder**).

## Move to another PC (Export and Import)

### On the old PC: Export

1. Right-click the Kopche icon → **Backups → Export settings…**
2. Tick **Include restore points** if you want them on the new PC too (the file gets bigger).
3. Click **Export…** and save the file, e.g. `Kopche-settings-2026-12-06.zip`.
4. Copy the file to the new PC (USB stick, cloud drive, e-mail to yourself).

### On the new PC: Import

1. Install Kopche and start it.
2. Right-click the Kopche icon → **Backups → Import settings…** and pick the file.
3. Kopche shows what is inside (tabs, keys, pictures, restore points). Click **Replace everything**.
4. Pair your phones with the new PC (tray → **Pair a phone…**). Phones paired with the new PC before stay paired.

Your keys and settings on the new PC are replaced. They are saved as a *Before import* restore point first,
so you can go back.

The PC editor can do the same: **Restore points → Export settings… / Import settings…**.

### Take only some keys: "Add to mine"

Want a friend's *Gaming* tab, but keep your own keys? Import their file and click **Add to mine…** instead.

1. The PC editor opens with the file's tabs and keys, all ticked.
2. Untick what you don't want. Unticking a tab leaves it out with all its keys.
3. Click **Add the ticked keys**.

Nothing of yours changes. A tab with a name you already have comes in with a number:
**Example:** you have *Gaming*, the file has *Gaming* too → you get *Gaming (2)* next to yours.
The steps the keys need come along. Keys for OBS scenes are left out (they belong to the other PC's OBS).
A *Before import* restore point is saved first, so the **Undo** bar takes it all back.

![Add to mine](img/pc-import-add.png)

### What the file has, and what it doesn't

| In the file | Not in the file |
|---|---|
| All tabs, pages, folders and keys | Paired phones (pair them again) |
| Steps (recipes) | Passwords (e.g. the OBS password) |
| Key pictures | This PC's own settings: port, *Start with Windows*, OBS address |
| Sound groups, OBS scene and source slots | Logs |
| Settings (language, which risky actions are on…) | Apps seen playing sound, what is muted right now |
| Restore points — only if you ticked it | |

**Example.** Your OBS needs a password. After the import, Kopche on the new PC still uses the new PC's own OBS
settings. If OBS on the new PC has a password, see [OBS (streaming)](obs.md).

### When an import is refused

| Message | What to do |
|---|---|
| *This file is not a Kopche settings file, or it is damaged* | Export it again on the old PC and copy it again. |
| *This file was made by a newer Kopche* | Update Kopche on this PC first. |
| *A settings file is open in another program* | Close Notepad (or the program that has the file open) and try again. |

In all of these cases **nothing was changed**.

A zip made by an older Kopche, or your settings folder zipped by hand, is converted and imported.

## Automatic backup copy (every week)

Kopche can put a copy of your keys and settings in a folder once a week, by itself. Choose a folder of OneDrive or
Google Drive, and the copy is also safe in the cloud — even if the PC breaks.

1. Right-click the Kopche icon → **Backups → Automatic backup copy…**
2. Click **OneDrive** or **Google Drive** (shown if they are on this PC), or **Choose a folder…**
3. The first copy is made at once, in a folder *Kopche backups*. Then one every week.

- The last **8** copies stay; older ones are deleted. Other files in the folder are not touched.
- A copy is a normal export file: bring it back with **Import settings…** (see above).
- If the folder is not there (e.g. a USB drive is not plugged in), Kopche tries again every hour. After 2 weeks
  without a copy, a message by the tray icon tells you.
- To stop: the same menu → **Turn off**. A tick in the menu shows that it is on.

Example: you choose OneDrive. Every Sunday a file like `Kopche backup 2026-12-06 2000.zip` appears in
*OneDrive → Kopche backups*, and OneDrive puts it in the cloud.

## OBS scenes and settings too

Kopche can keep your OBS setup next to your keys. After a reinstall you get your scenes back in a minute.

1. Open the PC editor → **Restore points**.
2. Tick **Include OBS scenes and settings**.
3. Optional: type your **stream folder**, e.g. `C:\streaming`, and press **Save folder**. Everything in it comes
   along: pictures, sounds, AutoHotkey scripts.

From now on, restore points you **save yourself**, **Export** and the **weekly copy** also keep OBS. They get the
mark **+ OBS** in the list. (The points Kopche makes by itself while you edit keys don't: they would only fill up.)

What is kept:

- your scene collections and profiles (resolution, bitrate, recording settings),
- the pictures and other files your scenes use, e.g. `C:\streaming\brb.png`,
- your stream folder.

What is **never** kept: your **stream key**, a Twitch login, the OBS WebSocket password. After a reinstall you paste
the stream key into OBS once more (OBS → Settings → Stream).

**Put OBS back:**

1. **Close OBS.** (OBS writes its files when it quits, so it would undo the restore.)
2. Tray icon → **Backups** → **Put back OBS…**. Kopche finds your newest backup with OBS (a restore point or the
   weekly copy) and shows its date. Press **Put back this one**. Or press **Choose a file…** for an exported file.
   Is OBS still open? Kopche asks you to close it, then press **Try again**.

   ![Put back OBS from the tray](img/pc-obs-putback.png)

   Another way: in **Restore points**, press **Put back OBS** next to a point with **+ OBS**. With an exported file:
   **Import settings…** → **Put back OBS from this file**.
3. Start OBS. Your scenes are there.

The OBS files that were there before are copied aside first, to a folder like
`obs-studio-before-restore-2026-12-08-213000` next to OBS's own folder. Scene collections that are not in the backup
stay as they are.

**Example:** you reinstall Windows. Install OBS and Kopche, import last week's file, press **Put back OBS from this
file**, start OBS, paste your stream key. Your *Start*, *Lol* and *BRB* scenes and their pictures are back.

Files bigger than 20 MB (a long video, for example) are left out. Keep those somewhere else.
