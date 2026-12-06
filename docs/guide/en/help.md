# Problems and fixes

## The phone says "Not connected. Retrying…"

1. Is Kopche running on the PC? Look for the icon in the tray (click **^** if hidden). If not, start `Kopche.Agent.exe`.
2. Are the phone and the PC on the **same Wi-Fi**? A guest network often blocks devices from seeing each other.
3. **Windows firewall:** Start → *Windows Security* → *Firewall & network protection* →
   *Allow an app through firewall* → *Change settings* → tick **Kopche.Agent** for *Private*.
   If it's not in the list, click *Allow another app…* and pick `Kopche.Agent.exe`.
4. Is the PC's network set to **Private**? (Settings → Network → your Wi-Fi or cable → *Private network*.)

## It worked, then stopped after some minutes

Android stopped the app to save battery. On the phone: Settings → **Make this deck reliable**, and switch on
everything it shows. See [Phone settings](settings.md#make-this-deck-reliable).

## "That code expired" / "is not valid any more"

Click **New code** in the pairing window on the PC and scan again.

## "This phone was removed on the PC" / "does not know this phone any more"

Pair again: tray → **Pair a phone…** and scan.

## A key is grey

It needs something that isn't there now. OBS keys are grey while OBS is closed. All keys are grey while
the phone is not connected.

## A key flashes red with a message

The message says what went wrong, e.g. *"Step 2: OBS is not connected"*. Fix that and press again.
*"No answer from PC"* means the PC got the press but did not answer in time.

## "Turned off in the PC settings"

That action is off for safety. A key that uses it is **grey with a ⊘ mark**, and a tap does nothing at all (not
even the key's other steps). Example: a key "Mute + show desktop" also presses keys, so it stays grey until you turn
on *Press keys*. Turn it on in tray → **Settings…**: the key looks normal again at once. See
[Things that are off at first](actions.md#things-that-are-off-at-first).

## The Mic key shows the wrong microphone

Kopche uses the Windows **default** microphone. Change it in Windows (Settings → System → Sound → Input),
or make a key with *Mute a mic or speakers* and pick the device by name.

## "A settings file was broken"

Kopche checks its files every time it starts. If one has a mistake (for example a missing comma after a
hand edit), Kopche does **not** stop. It:

1. moves the broken file aside, e.g. `settings.json` becomes `settings.broken-2026-12-06-1430.json`,
2. starts with your **last good copy** of that file (Kopche keeps one quietly every time a file reads fine),
   or with the built-in one if there is no copy yet,
3. shows a message in the tray, e.g. *"settings.json has a mistake on line 12, so Kopche started with your
   last good copy."* The tray menu shows **⚠ A settings file was broken — show** until the next start.

Nothing is deleted. To get your change back: open the broken copy (tray → **Open config folder**), fix the line
it names, copy the text into `settings.json`, then tray → **Restart Kopche**.

## Asking for help

Open an issue on [GitHub](https://github.com/spirtosan/kopche/issues). Helpful to add:

- what you did and what happened,
- phone model and Android version,
- on the phone: Settings → **Diagnostics** (a screenshot),
- on the PC: tray → **Open logs** (the newest file). Check it for things you don't want to share before sending.
