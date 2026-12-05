# Install and connect

You need:

- a **Windows 10 or 11** PC (64-bit),
- an **Android 8 or newer** phone or tablet,
- both on the **same Wi-Fi network** (or a USB cable, see the end of this page).

## 1. The PC app

1. Open the [Releases page](https://github.com/spirtosan/kopche/releases) and download `Kopche-PC-….zip`.
2. Unzip it to a folder that stays, for example `C:\Kopche` (not the Downloads folder you clean up).
3. Double-click `Kopche.Agent.exe`. Nothing else needs to be installed.
4. Windows may ask *"Allow Kopche on networks?"*. Choose **Allow** (private networks). Without this the phone
   can't find the PC over Wi-Fi.

Kopche now runs in the **tray** (bottom right, next to the clock). If you don't see the icon, click the small
arrow **^** there: Windows hides new icons. You can drag the icon out so it is always visible.

> **Kopche starts with Windows by itself.** You don't need to do anything: after the first start it opens
> quietly in the tray every time you sign in. To turn this off or on: right-click the tray icon → **Start with
> Windows** (a tick means on). If you move the Kopche folder, start Kopche once from the new place.
>
> **Example:** before, the guide said to put a shortcut into the `shell:startup` folder. If you did that, delete
> that shortcut now (<kbd>Win</kbd>+<kbd>R</kbd>, type `shell:startup`, press Enter). It does no harm if it
> stays: a second Kopche quietly closes itself.

## 2. The phone app

1. On the phone, open the [Releases page](https://github.com/spirtosan/kopche/releases) and download
   `Kopche-Phone-….apk`.
2. Open the downloaded file. Android asks to allow installing apps from your browser: allow it, then tap **Install**.
3. Open **Kopche**. You see the pairing screen:

![The pairing screen on the phone](img/phone-pair.png)

## 3. Pair the phone with the PC

Pairing happens once. After that the phone connects by itself.

1. On the PC: right-click the Kopche tray icon → **Pair a phone…**. A window with a QR code opens.
2. On the phone: tap **Scan QR code** and point the camera at the code.
3. A moment later the phone shows its keys. Done.

> **To open the phone's Settings, press and hold the gear** (top right) for about a second. A quick tap does
> nothing, so nobody opens Settings by accident.

The code is valid for a few minutes. If it expired, click **New code** in the window on the PC.

**Example:** you have two phones. Pair the first one, then click **Pair a phone…** again and scan with the
second one. Both work at the same time, each with its own grid size.

## Wi-Fi or USB?

Wi-Fi is the normal way. A USB cable is faster and works without Wi-Fi, but it needs a little setup for now:

1. On the phone, turn on *Developer options* and **USB debugging** (search the web for your phone model:
   "enable USB debugging").
2. On the PC, install Google's **Android platform tools** (the `adb` program) into
   `%LOCALAPPDATA%\Android\Sdk\platform-tools`, or anywhere on the `PATH`.
3. Plug in the cable and allow the PC on the phone when asked.

When the cable is in, the top of the deck says **USB**; without it, **Wi-Fi**. Kopche switches by itself.

## Remove a phone

On the PC: tray icon → **Paired phones** → the phone → **Remove**. On the phone: Settings → **Unpair this PC**.
