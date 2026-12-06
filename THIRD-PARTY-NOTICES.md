# Third-party notices

Kopche is free software under the GNU General Public License v3.0 or later (see `LICENSE`).
It uses these parts made by others. All of their licenses allow use in a GPL-3.0 program.

## PC app (Windows)

| Part | License | Where |
|---|---|---|
| .NET runtime and libraries | MIT | https://github.com/dotnet/runtime |
| NAudio (Wasapi) | MIT | https://github.com/naudio/NAudio |
| QRCoder | MIT | https://github.com/codebude/QRCoder |
| Makaretu.Dns.Multicast.New | MIT | https://github.com/jdomnitz/net-mdns |
| Serilog (Extensions.Logging, Sinks.File) | Apache-2.0 | https://github.com/serilog/serilog |
| LibreHardwareMonitorLib (CPU temperature helper) | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| Markdig (user guide pages) | BSD-2-Clause | https://github.com/xoofx/markdig |
| Material Symbols font and names (PC editor) | Apache-2.0 | https://github.com/google/material-design-icons |

The CPU temperature helper downloads the signed PawnIO driver installer from its official release page when you agree
to set it up; PawnIO is not part of Kopche's files (https://github.com/namazso/PawnIO.Setup).

The USB cable helper downloads Google's Android SDK Platform-Tools from dl.google.com when you agree to set it up
(Settings → USB cable), and keeps only adb (`adb.exe`, `AdbWinApi.dll`, `AdbWinUsbApi.dll`) with Google's own
`NOTICE.txt` in `%LOCALAPPDATA%\Kopche\platform-tools`. adb is not part of Kopche's files; Google's terms for
Platform-Tools apply (https://developer.android.com/studio/releases/platform-tools). adb's source code is Apache-2.0
(https://android.googlesource.com/platform/packages/modules/adb).

## Phone app (Android)

| Part | License | Where |
|---|---|---|
| AndroidX (core, activity, lifecycle) and Jetpack Compose | Apache-2.0 | https://developer.android.com/jetpack/androidx |
| Kotlin standard library, kotlinx.coroutines, kotlinx.serialization | Apache-2.0 | https://github.com/Kotlin |
| OkHttp | Apache-2.0 | https://github.com/square/okhttp |
| ZXing Android Embedded and ZXing core (QR scanning) | Apache-2.0 | https://github.com/journeyapps/zxing-android-embedded |
| Material Symbols font | Apache-2.0 | https://github.com/google/material-design-icons |

Full license texts: MIT, Apache-2.0, BSD-2-Clause and MPL-2.0 texts are at https://opensource.org/licenses and in each project above.
