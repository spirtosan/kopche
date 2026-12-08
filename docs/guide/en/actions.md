# What a key can do

In the key form, **What it does** → *Choose an action*. The list is grouped. Here is what each part does,
with an example.

## Sound

| Action | Example |
|---|---|
| Mute a mic or speakers | One tap mutes the mic, the next tap turns it on again. The key is red while muted. |
| Volume up / down | *Change by* `+5` on one key, `-5` on another. Or *Set to* `30` for a quiet evening. |
| Switch audio device | One key for *Headphones*, one for *Speakers*. |
| Mute an app | Mute only the game, or only Discord. |
| App volume | Make the music quieter without touching the game. |
| Mute a group of apps | Groups are in `audio-groups.json` on the PC (tray → *Open config folder*). Example: a *music* group with Spotify and the browser. |
| Mute everything except a group | "Work mode": only your work apps keep their sound. |

The **Mic** key also turns red when you mute the mic somewhere else, for example with a button on your headset.

## Music and video

*Play / pause*, *Next track*, *Previous track*, *Stop playing*. They control whatever plays on the PC
(Spotify, YouTube in the browser, a video player). The play/pause key shows the song name and turns green while playing.

## Apps, web pages, files

| Action | Example |
|---|---|
| Open a program | Opens Discord. If it is already open, brings it to the front. |
| Close a program | Closes the game launcher. *Force* if it doesn't close by itself. |
| Open a web page | `https://calendar.google.com` |
| Open a file or folder | `C:\Users\Me\Documents\Notes.txt` |
| Lock the PC | Lock when you walk away. |
| Screenshot | Snip a part of the screen. |
| Camera for all apps | Turn the camera off for every program (Windows' own switch). |
| Game push-to-talk | Your party in the game hears you while the key is on. See [Talk to your party with a deck key](game-ptt.md). |
| Copy text to the clipboard | Your email address, ready to paste. |
| Web request | Call a smart-home or Discord webhook address. |

**Tip:** when you choose a program, tap *Choose…* to pick from the programs on the PC instead of typing a path.

## Things that are off at first

These can do harm if a key is pressed by mistake, so they are **off** until you turn them on:
*Put the PC to sleep*, *Shut down the PC*, *Restart the PC*, *Run a command*, *Press keys*, *Type text*.
In the form they show *Turned off in the PC settings*.

To turn one on:

1. Tray icon → **Settings…** (or the **Settings** button at the top of the PC editor).
2. Click the switch next to the action. Kopche asks "Allow …?" with a short warning. Read it, then **OK**.
3. Done. It works at once, no restart. Phones update by themselves: the action is no longer grey.

![Settings on the PC](img/pc-settings.png)

**Example:** a "Show desktop" key. Turn on *Press keys*. Then make a new key → *Press keys* → Keys: `Win+D`.

**Tip: avoid F11 in shortcuts.** Many games use F11 for full screen, even when Ctrl or Shift is held. Example: a
Discord shortcut `Ctrl+Shift+F11` made the game leave full screen. Use `Ctrl+Shift+F9` instead. The key form shows an
orange note when the keys contain F11.

To turn it off again, click the switch again. Kopche doesn't ask.

### For people who like editing the file

You can also change it in `settings.json` with Notepad or Notepad++:

1. Tray → **Open config folder** → open `settings.json`.
2. Find the line with `"plugins"` and set the action to `true`. Example, to allow *Run a command*:

   ```json
   "plugins": { "enabled": { "keys.send": false, "text.type": false, "run": true } },
   ```

   Names: `system.sleep`, `system.shutdown`, `system.restart`, `run`, `keys.send`, `text.type`.
3. Save, then tray → **Restart Kopche**.

If the file has a mistake (for example a missing comma), Kopche does not restart. It says which line is wrong and
keeps running. Fix that line and try again.

The ready-made *Shut down* and *Sleep* keys work only when you **hold** them, and wait a few seconds before they act. Hold again to cancel.

## Several steps

One key can do several things in a row: see [on the phone](edit-phone.md#several-steps-on-one-key) and
[on the PC](edit-pc.md#the-key-form).

**Example — "Stream ready":** mute the music group → open OBS → wait 3 s → switch to the *Starting soon* scene.

## Live tiles

Tiles are keys that show something that changes:

| Tile | What it shows | Tap / hold |
|---|---|---|
| Clock | the PC's time or date | — |
| Timer | counts down, red at 0 | tap: start / pause, hold: reset |
| Stopwatch | counts up | tap: start / pause, hold: reset |
| Counter | a number (kept when the PC restarts) | tap: +1, hold: back to 0 |
| PC load and temperature | CPU, memory, GPU load, GPU or CPU temperature; amber when high | — |
| Phone battery | the battery of a paired phone or tablet; red at 20 % or less | — |

**Example:** a *Timer* of 5 minutes for a break; a *Counter* for deaths in a game.

**CPU temperature** needs admin rights once: the PC asks for approval when you first use it
(or tray → **Turn on CPU temperature…**). The GPU temperature works for NVIDIA cards without this.

**Twitch: game and title:** sets the category, title, language and tags of your Twitch stream; it lights up while Twitch shows that game.
See [Twitch chat on the deck](chat.md#change-the-game-and-title-on-twitch).

**OBS, private from stream:** *Private chat*, *Work call*, *Hold to mute* (works while you hold the key), *Talk*,
*Camera on stream* and the tile *What the stream hears*. **Mute on stream** takes one program (e.g. Spotify) off the stream while you still hear it.
See [Keep things off stream](keep-off-stream.md).
