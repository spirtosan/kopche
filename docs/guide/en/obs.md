# OBS (streaming)

Kopche talks to OBS Studio (version 28 or newer) and shows what is live.

## Turn on the connection in OBS

1. In OBS: **Tools → WebSocket Server Settings**.
2. Tick **Enable WebSocket server**. Keep port `4455`.
3. If **Enable Authentication** is ticked, click **Show Connect Info** and copy the password.
   Then on the PC: tray → **Open config folder** → `settings.json` (Notepad) and put it in the `obs` part:

   ```json
   "obs": { "enabled": true, "host": "127.0.0.1", "port": 4455, "password": "paste-it-here",
   ```

   Save and restart Kopche (tray → **Quit**, start again).

While OBS is closed, OBS keys are **grey**. They come back by themselves when OBS starts.

## The Stream tab

The *Stream* tab has a key for each OBS scene. The scene people see now is **amber**.
Tap a key to switch to that scene.

To choose which scenes have keys: Settings → **OBS scenes** on the phone, or the **OBS scenes** button in the
PC editor. Tick a scene to add its key to the tab you have open; untick to remove it.

If you rename a scene in OBS, the key follows. If you delete it in OBS, the key shows **!** until you remove it.

## Go live and BRB

Kopche knows four jobs ("slots"): **Starting**, **Main**, **BRB** (be right back) and **Ending**.
In **OBS scenes**, pick which of your scenes does each job. You can add your own slots, e.g. *Just chatting*.

| Key | Tap | Tap again |
|---|---|---|
| **Go live** | starts the stream on the *Starting* scene, mic on | shows the *Ending* scene for a few seconds, then stops |
| **BRB** | switches to the *BRB* scene and mutes the mic | back to where you were, mic on |
| a slot key | switches to the scene of that slot (amber while live) | — |

Change the scene of a slot any time in **OBS scenes**; the keys follow, nothing else to edit.

## Other OBS actions

*Record*, *Save replay*, *Virtual camera*, *Mute a source*, *Show / hide in a scene*, *Filter on / off*,
*Set a text*, *Studio mode*, *Transition*. Choose them in **What it does** like any other action.

## Keep things off stream

*Private chat*, *Work call*, *Hold to mute* and the tile *What the stream hears* mute things in OBS only, so your
friends still hear you. See [Keep things off stream](keep-off-stream.md).
