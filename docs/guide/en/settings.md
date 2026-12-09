# Phone settings

Hold the gear (top right) to open Settings. Each phone or tablet has its own settings.

![Settings](img/phone-settings.png)

## Top

- **Edit keys** — see [Change keys on the phone](edit-phone.md).
- **OBS scenes** — see [OBS](obs.md). At the end of that screen: **Sources** for the private keys, see
  [Keep things off stream](keep-off-stream.md).
- **Save restore point** — saves all your keys and settings on the PC now; see [Backups](backups.md).

## Feel and sound

- **Vibration** and **Vibration strength** (light, medium, strong).
- **Sounds** and **Click volume** — the click when you tap a key.
- **Silent when phone is on silent** — no clicks while the phone is muted.

## This screen

- **Columns** and **Rows** — how many keys fit. **Example:** a phone 5 × 3, a 10" tablet 7 × 5.
  Bigger keys are easier to hit; more keys need fewer pages.
- **Orientation** — *Auto*, *Portrait* or *Landscape*.
  On some phones (for example Xiaomi with HyperOS) the phone's own **rotation lock** follows Kopche: pick
  *Portrait* while the lock is on, and the lock moves to portrait too. A later *Auto* then stays upright.
  **Fix:** open the phone's quick settings and tap the rotation lock off (or turn the phone once with the lock off).
- **Tabs at the top** — tap tabs to choose them (green = shown): up to 3 on an upright phone, more on a phone on its
  side or a tablet (up to 6). The others stay reachable from keys.
- **Swipe left/right past the pages to change tabs** — on by default. Turn it off if you open other tabs by
  mistake while pressing keys fast; then swiping only moves between the pages of the open tab.

## Follow the app in front on the PC

Kopche can switch tabs by itself. **Example:** when a game is in front on the PC, the *Gaming* tab opens.

- **Off** — never. This is the default: pick one of the two below to turn it on.
- **Switch and stay** — switch to the app's tab and stay there.
- **Switch and go back** — return to the first tab when you leave the app.

The ready-made tabs follow: *Work* → Teams, *Gaming* → Fortnite, *Stream* → OBS.

**Choose which programs open a tab** in the PC editor: right-click the tab → **Opens when…**.

- Click a program under *Running now* to add it. **Tip:** start the game first, then it is in that list.
- Or type its name (for example `RocketLeague.exe`) and press **Add**, or pick its file with **Browse for .exe…**.
- **✕** removes a program. Press **Save**. **Undo** (Ctrl+Z) takes it back.
- One program opens only one tab. If you add a program that opens another tab, Kopche asks and moves it.

**Example:** right-click *Gaming* → Opens when… → click *Rocket League* → Save. Now Rocket League in front opens *Gaming*.

![The "Opens when…" window in the PC editor](img/pc-tab-apps.png)

Remember: the phone switches only when **Follow the app in front** is on (see above).

## Screen when not used

- After this time the screen goes dark. **The first touch only wakes it**, it never presses a key.
- **Dim clock on the dark screen** — shows the time while dark.
- **Wake when a key turns red** — e.g. your mic got muted.
- **Wake when something fails**.
- **Burn-in care** — moves the keys by 2 pixels now and then, good for old OLED screens that are on all day.

## Dedicated deck

For a phone that is only a deck now:

- **Open when the phone starts**.
- **Full screen** — hides the phone's bars. Swipe from the edge to see them for a moment. Quicker: swipe up or down
  on the keys, or tap the button next to the gear, see [Full screen](deck.md#full-screen).
- **Swipe up or down on the keys for full screen** — on by default.
- **Full screen button at the top** — on by default.
- **Make this deck reliable** — see below.

## Make this deck reliable

Phones stop apps in the background to save battery. Then the deck goes "Not connected" after a while.
**Make this deck reliable** shows the switches for your phone brand, each with an **Open** button:

- **Battery: no restrictions** — the most important one.
- **Autostart** (Xiaomi, Huawei and others) — needed to open when the phone starts.
- **Display over other apps** — lets Kopche open itself when the phone starts.
- **Pin the app** (optional) — nobody can leave the deck by accident.

Green = done. Yellow = Android can't tell us, check it yourself.

## Bottom

- **Diagnostics** — connection details, ping to the PC, the last events. Useful when asking for help.
- **Unpair this PC** — forget the PC; you will need to pair again.

## Settings on the PC

A few settings live on the PC, not on the phone. Tray icon → **Settings…** opens them.
It is also the **Settings** button at the top of the PC editor.

![Settings on the PC](img/pc-settings.png)

- **Risky actions** — turn *Press keys*, *Run a command*, *Shut down the PC* and the others on or off.
  See [Things that are off at first](actions.md#things-that-are-off-at-first).
- **Language** — the language of the tray menu and the PC editor. **Automatic** follows Windows.
  A new language needs a restart: the page shows a **Restart Kopche** button for it.
  **Example:** Windows is in English, but you want Kopche in Bulgarian. Choose *Български*, then **Restart Kopche**.
  The phone app follows the phone's own language.

- **OBS connection** — on/off, address, port and password of OBS. For OBS on this PC the usual values just work;
  only a password may be needed (see [OBS](obs.md)). The password shows as dots and never goes into exports or
  restore points. The line above the boxes says whether Kopche reaches OBS.
- **Chat tab** — your Twitch channel name, for the deck's chat tab. See [Twitch chat](chat.md).
- **Start with Windows** — the same switch as the tick in the tray menu.
- **USB cable** — gets Google's adb tool with one click, so a phone on a cable works. See [USB cable](usb.md).
- **Deck port** — the number phones connect to (48200). Change it only if another program needs it.
  **Example:** a game server uses 48200. Type 48300, **Save**, **Restart Kopche**, then pair your phones again:
  they remember the old number. **Reset to default** puts 48200 back.

![More settings on the PC](img/pc-settings-more.png)

## Restart Kopche

Tray icon → **Restart Kopche** closes Kopche and starts it again at once.

![Tray menu](img/pc-tray-menu.png)

- Phones connect again by themselves after a few seconds. An open PC editor page keeps working.
- Use it after you change `settings.json` by hand, or after you choose a new language.
- If `settings.json` has a mistake, Kopche does not restart. It says which line is wrong and keeps running.
  **Example:** "settings.json has a mistake on line 12". Look at line 12 and the line before it.
  Often a comma is missing at the end of line 11.
