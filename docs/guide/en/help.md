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

That action is off for safety. See [Things that are off at first](actions.md#things-that-are-off-at-first).

## The Mic key shows the wrong microphone

Kopche uses the Windows **default** microphone. Change it in Windows (Settings → System → Sound → Input),
or make a key with *Mute a mic or speakers* and pick the device by name.

## Asking for help

Open an issue on [GitHub](https://github.com/spirtosan/kopche/issues). Helpful to add:

- what you did and what happened,
- phone model and Android version,
- on the phone: Settings → **Diagnostics** (a screenshot),
- on the PC: tray → **Open logs** (the newest file). Check it for things you don't want to share before sending.
