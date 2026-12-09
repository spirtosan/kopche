# Kopche

[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-support-yellow.svg?logo=buy-me-a-coffee)](https://buymeacoffee.com/spirtosan)

**Kopche** (копче — "little button") is a free, home-made Stream Deck: old Android phones become touch control decks
for a Windows gaming/streaming PC. Press a key on a phone → the PC mutes the mic, switches an OBS scene, launches apps
or runs a multi-step recipe. Keys always show the **real** state (mic muted = red), and the phone clicks and buzzes like
a physical button.

| Part | What | Tech |
|---|---|---|
| **Agent** (`/agent`) | Windows tray app: runs actions, watches real state, serves the decks | C# / .NET 10 |
| **Deck** (`/android`) | Android app: draws keys, sends presses, haptics + sounds | Kotlin + Jetpack Compose, minSdk 26 |

Status: **M34 done** (editors on the PC and the phone, live tiles, OBS, sound and apps, user guide in English, Bulgarian
and Russian, restore points and Export/Import, "Private from stream" keys for OBS, settings on a PC page, USB cable
without setup, a **Twitch chat tab** on the deck, up to 6 tabs on wide screens, swipe between tabs, stream and Twitch keys, game push-to-talk, OBS in restore points,
key names that fit, full screen in one move, put back OBS from the tray, Twitch category list, choose which programs open a tab, more useful starting keys). See [docs/STATUS.md](docs/STATUS.md) and [docs/milestones.md](docs/milestones.md).

## Get it

Download the PC app (zip) and the phone app (APK) from [Releases](https://github.com/spirtosan/kopche/releases).
The **[user guide](docs/guide/README.md)** (English, Български, Русский) explains everything step by step.

> **Settings on the phone open with a long press.** Press and hold the gear (top right) for about a second.
> A quick tap does nothing, so nobody opens Settings by accident.

## Docs

- [Changelog](CHANGELOG.md) — what changed in each release

- [Architecture](docs/architecture.md) — components, platform interfaces, files on disk, security
- [Protocol](docs/protocol.md) + [JSON Schemas](docs/schemas/) — WebSocket messages between agent and deck
- [Plugins](docs/plugins.md) — action manifest format and the built-in action catalog
- [Recipes](docs/recipes.md) — layouts, keys, state expressions, multi-step recipes
- [UX](docs/ux.md) — deck screens, colours, haptic and sound language, screen-off, OEM guidance
- [Testing](docs/testing.md) — unit, schema, integration and real-phone E2E tests (all automated)
- [Milestones](docs/milestones.md) — M0…M33 with definitions of done

## Repo layout

```
/agent            C# solution (core + windows platform + tests)          — from M1
/android          Gradle project (app + tests)                           — from M1
/docs             specs and JSON schemas
/config-examples  example layout, recipe templates, settings, audio groups
/tools            adb / e2e / build scripts, schema checker
```

## Checks

```powershell
# validate all schemas, examples, negative fixtures and config examples (needs Node 20+)
cd tools/schema-check; npm ci; npm run check

# list connected phones
powershell -File tools/devices.ps1
```

## Support the Project

If Kopche is useful to you, consider buying me a coffee:

[![Buy Me a Coffee](https://img.buymeacoffee.com/button-api/?text=Buy%20me%20a%20coffee&emoji=&slug=spirtosan&button_colour=FFDD00&font_colour=000000&font_family=Cookie&outline_colour=000000&coffee_colour=ffffff)](https://buymeacoffee.com/spirtosan)

## License

Copyright (C) 2026 the Kopche contributors.

Kopche is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as
published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. It is
distributed WITHOUT ANY WARRANTY. See [LICENSE](LICENSE) and [third-party notices](THIRD-PARTY-NOTICES.md).
