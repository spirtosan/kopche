# Twitch chat on the deck

Keep an eye on your Twitch chat while you stream. The deck can have a **chat tab**: it shows your channel's chat,
big and easy to read. It only reads. You can't write in the chat from the deck.

![The chat tab on the phone](img/phone-chat.png)

## Set it up

1. On the PC: tray icon → **Settings…** → **Chat tab**. Type your channel name and click **Save**.
   Example: your channel is `twitch.tv/MiaPlays` → type `MiaPlays`. Pasting the whole link works too.
2. Add the chat tab, on the phone or on the PC:
   - phone: Settings → **Edit keys** → **Tabs** → **Add chat tab**;
   - PC editor: the chat button next to the tabs (right of **+**).
3. Tap **Chat** at the top of the deck. If the top is full, pick it there: Settings → *This screen* → *Tabs at the top*.

No Twitch login and no password: Kopche reads the chat like a visitor who is not logged in.

![Chat tab on the PC Settings page](img/pc-chat-settings.png)

The line above the box tells you how it goes, e.g. *Reading the chat*.

## What you see

- Names in their Twitch colours. Emotes as pictures.
- **Amber lines**: subs, resubs, raids and gifts, in Twitch's own words.
- *Italic lines*: `/me` messages.
- When a moderator deletes a message, or a user is timed out or banned, their messages go away.
- The newest message is at the bottom. Swipe down to read older ones: the chat then stays still.
  Tap **New messages** to jump back to the newest.

## Chat and keys

The chat is a normal tab. Tap **Chat** to see it; tap another tab to go back to your keys. Or swipe left/right:
the chat is one page in the row of tabs.

The chat tab has no keys. You can rename, move or remove it like any other tab (**Tabs** in edit mode on the
phone, or right-click it in the PC editor). There is only one chat tab. Removing it stops reading the chat.

## If something is wrong

| The tab says | What to do |
|---|---|
| *No Twitch channel yet* | Set the channel on the PC (step 1 above). |
| *The PC can't reach Twitch* | The PC needs internet. Kopche keeps trying by itself. |
| *No messages yet* | The chat is quiet, or the channel name is wrong. Check the name on the PC Settings page. |

An emote shows as its name until its picture arrives. The PC keeps the pictures, so a phone on a USB cable
without internet sees them too.

For now only Twitch. YouTube and Kick may come later.

## Change the game and title on Twitch

A **Twitch: game and title** key changes what your stream shows on Twitch: the category (the game), the title, the
language and the tags. One tap before you go live, and the stream is in the right place.

The key lights up while Twitch shows its game. So you can see at a glance which game Twitch thinks you are playing.

**Log in once** (PC editor → **Settings** → **Twitch stream info**):

1. Kopche needs a small Twitch app of your own (free, it takes 2 minutes). Go to
   [dev.twitch.tv/console/apps](https://dev.twitch.tv/console/apps) → **Register Your Application**:
   - Name: anything, e.g. *Kopche for me*
   - OAuth Redirect URL: `http://localhost`
   - Category: *Other*
   - Client Type: **Public**
2. Open the app, copy its **Client ID** and paste it into Kopche. Press **Save**.
3. Press **Log in to Twitch**. Kopche shows a code, e.g. `ABCD-EFGH`.
4. On your phone or PC, open [twitch.tv/activate](https://www.twitch.tv/activate), type the code and press
   **Authorize**. Kopche shows *Logged in as …* a few seconds later.

Your login stays on this PC. It is never in restore points or exported files. After a Windows reinstall, log in again.

**Make the keys:** add a key → action **Twitch: game and title**. Fill in only what should change:

| Box | Example | Empty means |
|---|---|---|
| Category (game) | `League of Legends` | the game stays |
| Stream title | `Ranked with friends` | the title stays |
| Language | `en` | the language stays |
| Tags, with commas | `English, Russian, Bulgarian` | the tags stay |

**Example:** two keys on the *Stream* tab. *LoL* with category `League of Legends`, *Fortnite* with `Fortnite`,
both with language `en` and tags `English, Russian, Bulgarian`. Tap *Fortnite* before the stream: Twitch shows
Fortnite, and the *Fortnite* key lights up.

**Pick the game from Twitch's list.** Start typing in **Category (game)**, e.g. `fort`. Kopche asks Twitch and shows
the matching names under the box (*Fortnite*, *Fortnite Festival*). Tap or click one. On the phone, **Choose…** opens
the whole list: your current category first, then the most watched ones, and a search box. The list needs the Twitch
login above. A name typed by hand still works, but a wrong name gives *Twitch has no such category*.
Tags: no spaces inside a tag (`DropsEnabled`, not `Drops Enabled`), at most 10.
