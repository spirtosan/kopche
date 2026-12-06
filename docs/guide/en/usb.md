# USB cable

Wi-Fi is the normal way, and it is fine. A USB cable is handy when there is no Wi-Fi, or the Wi-Fi is slow.
It also charges the phone.

You need two things: **USB debugging** on the phone, and Google's small **adb** tool on the PC.

## 1. On the PC: get adb (once)

If you have Android Studio, adb is there already, and Kopche finds it by itself.

If not:

1. Right-click the Kopche icon → **Settings…** (or **Set up the USB cable…**).
2. Under **USB cable**, click **Get Google's adb (about 8 MB)** and say OK.
3. It says **Ready**. Done.

Kopche downloads adb from google.com. It keeps it for this PC only. It is not in your backups.
Kopche checks the files are signed by Google before it uses them.

![USB cable on the Settings page](img/pc-usb.png)

## 2. On the phone: turn on USB debugging (once)

**Most phones:**

1. **Settings → About phone**. Tap **Build number** 7 times. The phone says "You are now a developer".
2. **Settings → System → Developer options**. Turn on **USB debugging**.

**Xiaomi, REDMI, POCO (HyperOS):**

1. **Settings → About phone**. Tap **OS version** (the HyperOS number) 7 times.
   The phone may ask for your screen lock. Then it says "You are now a developer".
2. **Settings → Additional settings → Developer options**. Turn on **USB debugging**. Say OK to the warning.

**Example:** on a REDMI Note 15 Pro, "OS version" is the big tile at the top of *About phone*.

## 3. Plug in the cable

1. Plug the phone into the PC.
2. The phone asks **Allow USB debugging?** Tick **Always allow from this computer** and tap **OK**.
3. Next to the gear the deck now says **USB** instead of **Wi-Fi**.

Kopche switches by itself: cable in → USB, cable out → Wi-Fi.

## The note "Connected over Wi-Fi"

While the deck runs over Wi-Fi, a small note at the top says
*Connected over Wi-Fi. Want the cable? Turn on USB debugging.*

- **How?** opens this page.
- **Don't show again** hides it for good on this phone.
- Or just leave it: it goes away by itself after 20 seconds, and comes back only the next time you open Kopche.

![The note on the phone](img/phone-usb-note.png)

## It still says Wi-Fi

- Use a cable that carries data (some cables only charge).
- Pull down the phone's notifications. Tap **USB…** and pick **File transfer**.
- Unplug and plug in again. Look for the **Allow USB debugging?** question on the phone.
- On the PC: Settings → **USB cable** must say **Ready**.
