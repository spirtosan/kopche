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
- **Tabs at the top** — tap tabs to choose up to 3 (green = shown). The others stay reachable from keys.

## Follow the app in front on the PC

Kopche can switch tabs by itself. **Example:** when a game is in front on the PC, the *Gaming* tab opens.

- **Off** — never.
- **Switch and stay** — switch to the app's tab and stay there.
- **Switch and go back** — return to the first tab when you leave the app.

The ready-made tabs follow: *Work* → Teams, *Gaming* → Fortnite, *Stream* → OBS.
To change it (for now only in the file): tray → **Open config folder** → `layouts\default.json` (Notepad).
Find your tab and its `autoSwitch` line, and put the program names there. **Example** for two games:

```json
"autoSwitch": { "processes": ["FortniteClient-Win64-Shipping.exe", "RocketLeague.exe"] },
```

The program name is in Task Manager → *Details*. Save the file; Kopche picks it up by itself.

## Screen when not used

- After this time the screen goes dark. **The first touch only wakes it**, it never presses a key.
- **Dim clock on the dark screen** — shows the time while dark.
- **Wake when a key turns red** — e.g. your mic got muted.
- **Wake when something fails**.
- **Burn-in care** — moves the keys by 2 pixels now and then, good for old OLED screens that are on all day.

## Dedicated deck

For a phone that is only a deck now:

- **Open when the phone starts**.
- **Full screen** — hides the phone's bars. Swipe from the edge to see them for a moment.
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
