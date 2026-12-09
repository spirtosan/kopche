# Talk to your party with a deck key

Many games have **push-to-talk**: your party hears you only while you hold a key.
The **Game push-to-talk** key holds that key for you. Tap it once: your party hears you. Tap again: they don't.

Why a key and not a mute? A game keeps its microphone open all the time. Windows can't mute the mic for one
program only. But every game listens to its own push-to-talk key, so Kopche presses that key.

## What you need

1. **In the game:** voice chat set to *push-to-talk*, with a quiet key (see below). Example: `Pause`.
2. **The game in the app group "games".** It is the same group that [Talk](keep-off-stream.md)
   uses. The groups are in the file `audio-groups.json` on the PC (tray → *Open config folder*). Fortnite is in it
   from the start. Add other games once, e.g. `"League of Legends.exe"`.

## Pick a quiet key

Kopche holds the key down for a long time, sometimes for a whole game. And you may press it yourself too.
So pick a key that does **nothing** in other programs.

- **Good:** `Pause` (on the keyboard it says *Pause* or *Pause/Break*). Almost no program uses it.
- **Not good:** letters, Space, Enter, and F-keys that do something in your browser. Example: `F7` turns on a
  text cursor in Chrome, `F5` reloads the page.
- Ctrl, Shift, Alt and Win can't be used: holding one of them would change every other key you press.
- A keyboard without *Pause* (many laptops)? Pick a key the game doesn't use, then test it in your browser and in
  Discord first: nothing should happen.

## Make the key

A new Kopche already has this key: *Party* on the *Gaming* tab, with the key `Pause`. If your game uses `Pause` too, you are done. Otherwise make your own:

1. In the PC editor make a new key (or on the phone: hold the gear → **Edit keys**).
2. **What it does → Keyboard and clipboard → Game push-to-talk.**
3. **Games (app group):** `games`. **The game's push-to-talk key:** the same key as in the game, e.g. `Pause`.
4. Save. The key is green when it is on, amber while it waits.

![The Game push-to-talk key in the PC editor](img/pc-game-ptt.png)

## What the key shows

| The key | What it means |
|---|---|
| plain | Off. Kopche doesn't hold the key. Your party hears you only if you press the key yourself. |
| **green** | On, and the game is in front. Kopche holds the key: your party hears you. |
| **amber** with ⏸ | On, but waiting. The game is not in front, or *Talk* is on. Kopche lets go meanwhile. |
| grey | There is no app group with that name. Check the key's *Games* box. |

![Party is green: the party hears you](img/phone-game-ptt.png)

**Note:** the deck can't see if the game really sends your voice. Green means "Kopche holds the key".
The first time, check it in the game: most games show a mic icon or play a short sound when push-to-talk starts.

## What Kopche does for you

- **Alt+Tab.** Kopche sends the key only to the game. Example: you Alt+Tab to Chrome to read a message. The key
  turns amber, and Chrome never gets the key. Back in the game, the key is green again (Fortnite plays its
  push-to-talk sound again).
- **Talk.** Someone in the room talks to you and you tap *Talk*: your party stops hearing you too, and the key turns
  amber. Tap *Talk* again: the key is green, your party hears you again.

  ![Talk is on: Party waits (amber)](img/phone-game-ptt-talk.png)
- **You press the key yourself.** When you let go of it, the game would stop. So Kopche presses it again at once:
  while the deck key is on, your party keeps hearing you.
- **Game menus.** Many games forget a held key when a menu opens or closes. Example: in Fortnite you press Esc,
  or close the inventory. Your party would stop hearing you. So right after each menu change, Kopche lets go of
  the key for a moment and presses it again. You may hear the push-to-talk sound once when you leave a menu:
  that is Kopche bringing your voice back.
- **Kopche closes or restarts.** Kopche lets go of the key first. After a restart the deck key is off: tap it again.

## Example: Fortnite

1. Fortnite → **Settings → Audio → Voice Chat**: set the voice chat method to **Push to Talk**.
2. **Settings → Keyboard Controls → Push to Talk**: press `Pause`.
3. Make the deck key as above: *games* and `Pause`.
4. Test it in the lobby: tap the deck key. Fortnite plays its push-to-talk sound, and your party hears you.

The menu names can change a little with game updates. Other games work the same way: set push-to-talk in the game,
then use the same key on the deck key.

## Problems

- **Nothing happens in the game.** Is the game's program in the group *games*? Is the key the same in the game and
  on the deck key? Is the deck key green while you play?
- **Green, but the party doesn't hear you.** Does the game run as administrator? Then Windows doesn't let Kopche
  press keys in it. Start the game normally.
- **Anti-cheat.** Some anti-cheat systems may notice keys sent by programs. Fortnite worked in our test. If you
  are not sure about your game, don't use it in ranked games, or ask the game's support.
