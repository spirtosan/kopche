# Keep things off stream

Sometimes you want to talk to a friend, take a work call or cough without your viewers hearing it.
Kopche has keys for that. They change **OBS only**: you still hear your friends, and they still hear you.
Only the stream goes quiet.

![The Private tab: Private chat is on, the stream does not hear the mic or Discord](img/phone-private.png)

## Why things leak to the stream

OBS sends out everything its sources pick up. Two sources catch much more than people expect:

- **Desktop Audio** is *every* sound of the PC: the game, but also Discord, music, YouTube, a Teams call, the
  "ding" of a message. Mute your mic in Discord, and your friends' voices still go out through Desktop Audio.
- **Display Capture** shows *the whole screen*: a chat window, a notification with a private message, your
  e-mail if you switch to it.

Example: you play with the sound on and press nothing. Your friend says something private in Discord.
With Desktop Audio in OBS, your viewers hear it.

## Fix it once in OBS (5 minutes)

Do this once. After that, every Kopche key can mute exactly one thing.

**Shortcut:** Kopche can do steps 1 and 2 for you. See *Let Kopche make the sound sources* below.

1. **Sound per program.** In OBS, in the *Sources* box: **+** → **Application Audio Capture**. Name it *Game* and
   pick the game's program (e.g. `FortniteClient-Win64-Shipping.exe`). Add one more for **Discord** (`Discord.exe`)
   and one for your music program if you want music on stream.
2. **Turn off Desktop Audio.** OBS → **Settings → Audio → Desktop Audio: Disabled**. (Or mute it in the *Audio
   Mixer* — the speaker icon.) Now only the programs you added are heard.
3. **Show the game, not the screen.** Use **Game Capture** (or *Window Capture* of the game) instead of
   *Display Capture*. Then notifications and other windows are not seen.
4. **Camera that really switches off.** Right-click the camera source → **Properties** → set
   **Deactivate when not showing** on. When Kopche hides the camera, the camera light goes off too.
5. **A "Private" picture.** Add a text or image source to your main scene, e.g. "Private chat — back in a moment".
   Hide it (the eye icon). Kopche shows it during *Private chat*.

## Let Kopche make the sound sources (1 minute)

Instead of steps 1 and 2, Kopche can add the sources in OBS for you. OBS must be open.

1. In the PC editor: the **OBS scenes** button → **Program sounds for the stream** → **Create OBS audio sources for
   me…**. On the phone: Settings → **OBS scenes** → **Create OBS audio sources for me…**.
2. Tick the programs. You see three groups:
   - **Running now**: programs that are open, even if they make no sound right now.
   - **Often used**: Discord, Spotify, browsers, Teams, Zoom and more.
   - **Other program**: type its name (e.g. `Telegram.exe`), or on the PC press **Browse for .exe…** and pick the file.
   The program does **not** have to run now. Its sound is caught when you start it later.
3. Press **Create the sources**. Kopche shows what it will do: *"I will add these sources and mute Desktop Audio"*.
   Press **OK**.

Kopche adds one *Application Audio Capture* per program, in every scene, named e.g. *Discord (app sound)*. Then it
**mutes** Desktop Audio, so nothing is heard twice. Desktop Audio is **not deleted**. Discord and Spotify are also
picked for the *Discord* and *Music* jobs below, if those were empty.

**Changed your mind?** Press **Undo**. The new sources go away and Desktop Audio is as before.

Example: you tick *Discord* and *Spotify*. In OBS you now have *Discord (app sound)* and *Spotify (app sound)*, and
Desktop Audio is muted. Your game sound? Add the game too (tick it, or type its .exe), or the stream won't hear it.

![Program sounds in the PC editor](img/pc-obs-apps.png)

![Program sounds on the phone](img/phone-app-sounds.png)

## Tell Kopche which source is which

In the PC editor: the **OBS scenes** button → **Sources (Private from stream)**. On the phone: Settings → **OBS scenes** →
scroll to **Sources**. For each job pick the OBS source:

| Job | Example source in OBS |
|---|---|
| Mic | *Mic/Aux* |
| Desktop audio | *Desktop Audio* (if you still use it) |
| Game | *Game* (Application Audio Capture) |
| Discord (voice chat) | *Discord* (Application Audio Capture) |
| Music | *Spotify* |
| Camera | *Webcam* |
| Private overlay | *Private chat — back in a moment* |

Pick them once. If you rename a source in OBS, Kopche follows it.

![Sources in the PC editor](img/pc-obs-sources.png)

## The keys

Add them like any key: **What it does → OBS**.
A new Kopche already has some of them: *Talk*, *Cough* (hold to mute), *Cam on stream* and *Stream hears* on the
*Stream* tab, and *Camera* (for all apps) on the *Work* tab.

| Key | Tap | Tap again |
|---|---|---|
| **Private chat** | the stream stops hearing your mic and Discord; the *Private* picture shows | everything back as it was |
| **Work call** | the stream stops hearing your mic, switches to your *BRB* scene, hides the camera | back to the scene you were on, mic and camera back |
| **Hold to mute** (cough key) | hold it: the stream does not hear your mic | let go: it hears you again |
| **Talk** | the stream stops hearing your mic, and your games go quiet in Windows, for you **and** for the stream | mic and game sound back |
| **Camera on stream** | hides your camera in **every** OBS scene that has it | shows it again in all of them |
| **Camera for all apps** | turns the camera off in Windows: **no program** can use it, and its light goes off | the camera works again |
| **Mute on stream** (one program, e.g. Spotify) | the stream stops hearing that program; **you still hear it** | the stream hears it again |
| **What the stream hears** | shows mic, game, Discord and camera; **crossed out** = not on the stream now | — |

- The second tap puts back **only what the key changed**. Example: Discord was already muted in OBS before you
  pressed *Private chat*. After the second tap it stays muted.
- **Reminder:** when *Private chat*, *Work call* or *Talk* is on for 5 minutes, the key starts to pulse gently, so you don't
  forget that the stream can't hear you. Change the minutes in the key's settings (*Remind me after*; 0 = never).
- **Grey key with "!"**: a source this key needs is not chosen (or is gone from OBS). Pick it under **Sources**.
  **Grey key without "!"**: OBS is closed.
- *Work call* needs a scene for the **BRB** slot (see [OBS](obs.md#go-live-and-brb)).
- *Mute on stream* needs the program's own source (see *Let Kopche make the sound sources*). Without it the key is grey,
  and a tap tells you what to do.
- The tile reads OBS itself. If you mute something in OBS with the mouse, the tile shows it too.

## Talk: when someone in the room talks to you

*Talk* is for a short moment off the game: someone at the door, a family member asks you something.

- The stream stops hearing your mic (in OBS).
- Your **games** go quiet in Windows. You don't hear the game, and the stream doesn't either, because OBS takes the
  game sound from the game itself.
- A game you start while *Talk* is on stays quiet too.
- Discord, Teams and Chrome are **not** touched. Your friends in Discord still hear you.

Which programs are "games"? The ones in the app group **games**, in the file `audio-groups.json` on the PC
(tray → *Open config folder*). Add your game there once, e.g. `"League of Legends.exe"`. You can pick another group
in the key's settings.

**Example:** you play League of Legends. Your mum comes in. Tap *Talk*: the game sound and your mic are off for
the stream, you can talk. Tap again: everything is back.

**Game voice chat (Fortnite party, LoL voice):** Windows has no switch for one program's microphone, so *Talk* can't
mute it by itself. Use a [Game push-to-talk](game-ptt.md) key: your party hears you only while it is on, and *Talk*
pauses it for you. Example: you talk to your party in Fortnite, your mum comes in, you tap *Talk*. Now neither the
stream nor your party hears you. Tap *Talk* again: both hear you again.

## Camera: off for the stream, or off for real?

| | **Camera on stream** | **Camera for all apps** |
|---|---|---|
| What changes | OBS only | Windows' own camera switch |
| The stream shows your camera | no | no |
| Teams or Discord can use the camera | **yes** | no |
| The camera light | goes off (with *Deactivate when not showing*, step 4 above) | goes off |
| How fast | at once | about 1 second |

- **Camera on stream** hides the camera in every scene that has it. Example: you have the camera in the *Lol* and
  *Fortnite* scenes. One tap hides it in both, so it stays hidden when you switch scenes. The key needs the
  **Camera** job (see *Tell Kopche which source is which*).
- **Camera for all apps** is the switch in Windows **Settings → Privacy & security → Camera → Let apps access your
  camera**. Kopche presses it for you. A Settings window may flash for a moment: that is normal.
- When you turn **Camera for all apps** back on, Kopche wakes the camera in OBS too, so the stream picture comes back.

## Kopche mute or OBS mute?

| | Kopche mic key (*Mic*) | Private keys (OBS only) |
|---|---|---|
| Your friends in Discord hear you | no | **yes** |
| The stream hears you | no | no |
| A recording hears you | no | no |
| Changes Windows settings | yes (the mic is muted for every program) | no |

Use the normal **Mic** key when nobody should hear you. Use **Private chat** or **Hold to mute** when only the
stream should not hear you.

## Common moments

- **A friend says something private in Discord.** Tap *Private chat*. The stream hears neither of you, the
  *Private* picture shows. Tap again when you are done.
- **Your boss calls.** Tap *Work call*. The stream sees your BRB scene and no camera. Tap again after the call.
- **You need to cough or sneeze.** Hold *Hold to mute* while you do it.
- **Someone in the room talks to you.** Tap *Talk*. The stream hears neither you nor the game. Tap again when you
  are back.
- **A video call where nobody should see you.** Tap *Camera for all apps*. No program gets the camera until you
  tap again.
- **Fortnite party voice (no Discord).** Fortnite plays party voice itself, so *Application Audio Capture* of
  Fortnite catches the game **and** your party. Fortnite has a setting **Settings → Audio → Voice Chat Output
  Device**, but players report that it does not work while **Proximity Chat** is on. The simple way: talk in Discord
  instead of the Fortnite party, then *Private chat* can mute it alone. If you stay in the Fortnite party, mute the
  **Game** source in OBS for a private moment (the key *Mute a source* with *Game*).

## Keep pop-ups off the picture

Sound is one half. The picture is the other: a Teams call, a Discord message or a Windows notice pops up in the
corner of the screen. With **Display Capture** (the whole screen), the stream sees it too.

Use **Game Capture** (for a game) or **Window Capture** (for one program) instead. OBS then shows only that game or
window. Pop-ups still appear on your screen, so you see them, but the stream does not.

**Example:** you play Minecraft with *Display Capture*. Your boss writes in Teams, and the message shows on stream.
Change the source to *Game Capture* → *Capture specific window* → Minecraft. Next time the message shows only for you.

- In OBS: in **Sources**, click **+** → **Game Capture** (or **Window Capture**) → pick the game or window.
- Then hide or remove the old *Display Capture* source (the eye icon).
- Some games show black in *Game Capture*. Then use *Window Capture* for that game.

## Test your setup in 1 minute

1. In OBS, start a **recording** (not the stream).
2. Say "one" into the mic. Tap **Private chat**, say "two". Tap it again, say "three".
3. Play a sound in Discord (or ask a friend to talk) while *Private chat* is on.
4. Hold **Hold to mute**, say "four", let go, say "five".
5. Stop the recording and play it. You should hear "one", "three" and "five" — and no Discord while *Private chat*
   was on. If you hear Discord, it still goes out through *Desktop Audio*: see step 2 of
   [Fix it once in OBS](keep-off-stream.md#fix-it-once-in-obs-5-minutes).
