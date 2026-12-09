<#
.SYNOPSIS
  End-to-end test on a real phone over USB and Wi-Fi. Windows PowerShell 5.1 compatible.

  Starts its own agent (--test), installs the debug APK, clears the app (unpaired), then checks:
    pairing   : pairing link from the agent's QR -> paired + connected over USB (agent ran adb reverse itself)
    hint      : fresh app shows "Hold for Settings"; quick tap keeps it; Settings once -> gone, also after a restart
    keys      : tap -> agent got it -> pending -> done; vibration + click sound (dry-run)
    mic (M3)  : tap really mutes the PC mic -> key red + confirm buzz; tap again unmutes
    headset   : mic muted outside Kopche (tools\mic.ps1) -> key red < 1 s, no buzz
    dry-run   : lock + 'Start work' resolve their steps, nothing runs
    editor    : Settings -> Edit keys -> new key (action + device from the PC) -> on the deck, real state, press, delete; layout file unchanged
    PC editor : hidden browser on the PC editor page -> new key -> on the phone; drag swaps; undo x2; layout file unchanged
    M9        : PC editor makes a tab (moved to the front, shown on the phone), a page, a folder; Move to… into the folder; delete tab
    backup    : export, change a key, import -> old key on the phone; undo; restore in edit mode; Save restore point on the phone
    private   : real OBS (test scene collection): Private chat, Work call, Hold to mute, stream tile, grey without a source, pulse
    settings  : PC editor Settings page turns "Press keys" on/off -> the phone's action list follows without reconnecting;
                Restart Kopche -> new copy, same options, phone reconnects; broken settings.json -> no restart, line named
    pcsettings: PC Settings page: OBS address/port shown, a wrong port drops real OBS, the right one reconnects; deck port saved
    import: PC editor Import -> "Add to mine": the first tab of the own export comes in as "Name (2)", reaches the phone; Undo takes it back
    gameptt   : Game push-to-talk with a stand-in game (Character Map): Pause held only while it is in front (Windows'
                key state), paused (amber) / on (green) on the phone, let go on Alt+Tab and on the second tap
    appaudio  : real OBS (test collection): sources made for a program that is not running, Desktop Audio muted; a
                "Mute on stream" key mutes only that source; Undo puts it all back
    offkeys   : a key whose action is turned off is grey; a tap runs nothing; on in Settings -> normal at once
    twitchcat : Twitch category picker (real Twitch, read-only, needs the login): suggestions while typing, Choose… list
    obsback   : tray Put back OBS (real OBS folder, a test scene file): newest point offered, close-OBS prompt, files back
    tabapps   : M34 tab menu "Opens when…" (PC editor): a running stand-in program opens the second tab on the phone; new phones: Off
    rescue    : broken settings.json + layout at start-up -> moved aside, last good copies used, phone still works
    restart   : app restarted -> reconnects by itself with the stored pairing
    wifi      : no USB route -> deck finds the PC over Wi-Fi; mDNS sees the PC
    usb back  : USB route returns -> deck switches to USB within ~10 s
    quit      : tray Quit -> keys grey < 2 s; agent back -> reconnect
    revoke    : PC removes the phone -> phone shows the pairing screen
  Ends by pairing again, so the phone is left paired and connected (agent keeps running in the tray).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\e2e.ps1
  powershell -ExecutionPolicy Bypass -File tools\e2e.ps1 -SkipBuild -SkipInstall
#>
param(
    [string]$Serial = '',   # the test phone's adb serial; default: tools/e2e.local.json {"serial": "…"} (not in git)
    [int]$Port = 48200,
    [int]$TestPort = 48201,
    [switch]$SkipBuild,
    [switch]$SkipInstall,
    # Run only these parts (setup, pairing and the end always run): hint, keys, m6, m7, m8, m9, m11, m12, backup, private, settings, pcsettings, import, appaudio, offkeys, chat, swipe, fullscreen, stream, gameptt, labels, twitchcat, obsback, tabapps, rescue, network.
    # Quick checks while working; the full run (no -Only) is still done at the end of every milestone.
    [string[]]$Only
)
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })   # -File passes "m6,obsback" as one text
function Want([string]$part) { -not $Only -or ($Only -contains $part) }
if ($Only) { $bad = @($Only | Where-Object { $_ -notin 'hint', 'keys', 'm6', 'm7', 'm8', 'm9', 'm11', 'm12', 'backup', 'private', 'settings', 'pcsettings', 'import', 'appaudio', 'offkeys', 'chat', 'swipe', 'fullscreen', 'rescue', 'network', 'stream', 'gameptt', 'labels', 'obsback', 'twitchcat', 'tabapps' }); if ($bad) { throw "Unknown part(s): $($bad -join ', ')" } }

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Serial) {
    $localCfg = Join-Path $PSScriptRoot 'e2e.local.json'
    if (-not (Test-Path $localCfg)) { throw 'Give -Serial <adb serial> or put it in tools\e2e.local.json: { "serial": "..." }' }
    $Serial = (Get-Content $localCfg -Raw | ConvertFrom-Json).serial
}
$agentDir = Join-Path $root 'agent\src\Kopche.Agent\bin\Debug\net10.0-windows10.0.19041.0'
$agentExe = Join-Path $agentDir 'Kopche.Agent.exe'
$apk = Join-Path $root 'android\app\build\outputs\apk\debug\app-debug.apk'
$out = Join-Path $root 'artifacts\e2e'
New-Item -ItemType Directory -Force $out | Out-Null
$test = "http://127.0.0.1:$TestPort/test"
$results = New-Object System.Collections.ArrayList
$micTool = Join-Path $PSScriptRoot 'mic.ps1'
# The PC's real mic is muted/unmuted by the M3 checks; remember how it was and always put it back.
$micOriginal = [int](& $micTool)
trap { & $micTool -Mute $micOriginal | Out-Null; if ($layoutCopy) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }; if ($ownLayout) { [IO.File]::WriteAllText($layoutFile, $ownLayout) }; if ($rotationOriginal) { Restore-Rotation }; break }

function Find-Adb {
    $c = Get-Command adb -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    $p = Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe'
    if (Test-Path $p) { return $p }
    throw 'adb not found'
}
$adb = Find-Adb
# The phone's own screen rotation setting (auto-rotate, or locked to one rotation), kept while m6 pins landscape.
# "cmd window user-rotation" is Android's own lock: on HyperOS, writing the user_rotation setting directly turned the
# screen upright instead (seen 2026-12-09), so the pin fought the checks it was meant to keep steady.
$rotationOriginal = $null
function Pin-Landscape {
    if (-not $script:rotationOriginal) { $script:rotationOriginal = "$(Invoke-Adb shell cmd window user-rotation)".Trim() }
    Invoke-Adb shell cmd window user-rotation lock 1 | Out-Null
}
function Restore-Rotation {
    $o = $script:rotationOriginal
    if (-not $o) { return }
    if ($o -match 'lock\D*(\d)') { Invoke-Adb shell cmd window user-rotation lock $Matches[1] | Out-Null }
    else { Invoke-Adb shell cmd window user-rotation free | Out-Null }
    $script:rotationOriginal = $null
}
# stderr lines become plain strings (PS 5.1 would otherwise raise NativeCommandError on adb warnings)
function Invoke-Adb { $ErrorActionPreference = 'Continue'; & $adb -s $Serial @args 2>&1 | ForEach-Object { "$_" } }
# Binary-safe screenshot (PowerShell redirection would re-encode the PNG as text)
function Save-Screenshot([string]$name) { cmd /c "`"$adb`" -s $Serial exec-out screencap -p > `"$(Join-Path $out $name)`"" }

function Add-Result([string]$name, [bool]$ok, [string]$detail = '') {
    [void]$results.Add([pscustomobject]@{ Check = $name; Result = $(if ($ok) { 'PASS' } else { 'FAIL' }); Detail = $detail })
    $color = if ($ok) { 'Green' } else { 'Red' }
    Write-Host ("{0,-4} {1} {2}" -f $(if ($ok) { 'ok' } else { 'FAIL' }), $name, $detail) -ForegroundColor $color
}

function Wait-Until([scriptblock]$cond, [int]$timeoutMs = 8000, [int]$stepMs = 200) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        try { $r = & $cond; if ($r) { return $r } } catch { }
        Start-Sleep -Milliseconds $stepMs
    }
    return $null
}

function Get-Logcat { (Invoke-Adb logcat -d -s Kopche:I) -join "`n" }
function Get-Events([long]$since = 0) { $r = Invoke-RestMethod "$test/events?since=$since"; foreach ($e in $r) { $e } }  # unroll the array (PS 5.1)
function Get-Devices { $r = Invoke-RestMethod "$test/devices"; foreach ($d in $r) { $d } }

function Get-UiNodes {
    Invoke-Adb shell uiautomator dump /sdcard/kopche-ui.xml | Out-Null
    [xml]$xml = (& $adb -s $Serial exec-out cat /sdcard/kopche-ui.xml) -join ''
    $xml.SelectNodes('//node')
}
function Get-Node([string]$descPrefix) {
    # Off-screen nodes (inside a scrolled list) come with an empty box: skip them, a tap there would miss.
    $node = Get-UiNodes | Where-Object { $_.'content-desc' -like "$descPrefix*" -and $_.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]' -and [int]$Matches[3] -gt [int]$Matches[1] -and [int]$Matches[4] -gt [int]$Matches[2] } | Select-Object -First 1
    if (-not $node) { return $null }
    if ($node.bounds -notmatch '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') { return $null }
    [pscustomobject]@{
        Desc = $node.'content-desc'
        X = [int](([int]$Matches[1] + [int]$Matches[3]) / 2)
        Y = [int](([int]$Matches[2] + [int]$Matches[4]) / 2)
        H = [int]$Matches[4] - [int]$Matches[2]
    }
}
function Get-KeyNode([string]$keyId) { Get-Node "key:$keyId " }
function Get-Boxes([string]$descPrefix) {
    Get-UiNodes | Where-Object { $_.'content-desc' -like "$descPrefix*" -and $_.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]' } |
        ForEach-Object { [pscustomobject]@{ L = [int]$Matches[1]; T = [int]$Matches[2]; R = [int]$Matches[3]; B = [int]$Matches[4] } }
}

function Stop-Agent {
    Get-Process Kopche.Agent -ErrorAction SilentlyContinue | Stop-Process -Force
    [void](Wait-Until { -not (Get-Process Kopche.Agent -ErrorAction SilentlyContinue) } 5000)
}
function Start-Agent([string[]]$extra = @()) {
    Start-Process -FilePath $agentExe -ArgumentList (@('--test', '--no-autostart') + $extra) -WorkingDirectory $agentDir | Out-Null
    return [bool](Wait-Until { (Invoke-RestMethod "$test/health").ok } 15000)
}
function Wait-Connected([string]$transport, [int]$timeoutMs = 15000) {
    Wait-Until { (Get-Logcat) -match "CONN state=connected transport=$transport" } $timeoutMs 250
}
function Open-PairingLink {
    $uri = (Invoke-RestMethod "$test/pairing" -Method Post).uri
    # Single quotes keep the & characters away from the phone's shell.
    Invoke-Adb shell "am start -a android.intent.action.VIEW -d '$uri' dev.kopche.deck" | Out-Null
}
function Get-ShellRet { param([string]$cmd) (Invoke-Adb shell $cmd) -join ' ' }

# ---------- helpers shared by several parts ----------
$layoutFile = Join-Path $env:APPDATA 'Kopche\layouts\default.json'
# The checks expect the keys a new Kopche starts with, not the person's own ones: the shipped layout is put in place
# for the run, and the person's own layout goes back at the end (also when the run stops early).
$ownLayout = if (Test-Path $layoutFile) { [IO.File]::ReadAllText($layoutFile) }
[IO.File]::WriteAllText($layoutFile, [IO.File]::ReadAllText((Join-Path $root 'config-examples\layouts\default.json')))
# Shared by the parts below (each part can run alone with -Only).
$norm = { param($s) ($s -replace '\s', '') }
. (Join-Path $PSScriptRoot 'cdp.ps1')
function Open-Settings {
    $dot = Get-Node 'status:'
    Invoke-Adb shell input swipe $dot.X $dot.Y $dot.X $dot.Y 900 | Out-Null
    Wait-Until {
        $n = Get-Node 'cols:plus'
        if ($n) { return $n }
        $d = Get-Node 'settings'
        if ($d) { Invoke-Adb shell input swipe $d.X ($d.Y + 300) $d.X ($d.Y - 300) 300 | Out-Null; Start-Sleep -Milliseconds 900 }
    } 20000 500
}
function Close-Settings { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 500 }
function Find-Node([string]$desc) {  # scrolls the settings list (down, then back up) until the control is on screen
    for ($i = 0; $i -lt 18; $i++) {
        Start-Sleep -Milliseconds 400
        $n = Get-Node $desc
        if ($n) { return $n }
        $d = Get-Node 'settings'
        if (-not $d) { return $null }
        $dy = if ($i -lt 9) { 250 } else { -250 }
        Invoke-Adb shell input swipe $d.X ($d.Y + $dy) $d.X ($d.Y - $dy) 300 | Out-Null; Start-Sleep -Milliseconds 900
    }
    $null
}
function Tap-Node([string]$desc) {
    $n = Find-Node $desc
    if ($n) { Invoke-Adb shell input tap $n.X $n.Y | Out-Null; Start-Sleep -Milliseconds 300; return $true }
    $false
}
function Wait-Layout([long]$since, [scriptblock]$match) {  # not $cond: Wait-Until's own $cond would shadow it
    Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'layout-sent' -and (& $match $_.data) } | Select-Object -Last 1 } 8000
}
function Tap-In([string]$desc, [string]$container, [int]$waitMs = 600) {  # scrolls $container until the control is on screen
    for ($i = 0; $i -lt 8; $i++) {
        $n = Get-Node $desc
        # A control only partly shown at the edge (a thin slice) is scrolled into view first: a tap there can miss.
        if ($n -and ($n.H -ge 60 -or $i -ge 6)) { Invoke-Adb shell input tap $n.X $n.Y | Out-Null; Start-Sleep -Milliseconds $waitMs; return $true }
        $c = Get-Node $container
        if (-not $c) { return $false }
        Invoke-Adb shell input swipe $c.X ($c.Y + 200) $c.X ($c.Y - 200) 300 | Out-Null; Start-Sleep -Milliseconds 700
    }
    $false
}

# ---------- safety net: a part with a failed check runs once more; the report says so ----------
# (Not for "network": it ends unpaired.) A part that passes on its second try is listed as "PASS (2nd try)".
$script:partName = ''; $script:partTry = 0; $script:partStart = 0; $script:firstFails = ''
function Start-Part([string]$name) { $script:partName = $name; $script:partTry = 1; $script:partStart = $results.Count }
function Retry-Part {
    $failed = @($results | Select-Object -Skip $script:partStart | Where-Object Result -eq 'FAIL')
    if ($script:partTry -eq 1 -and $failed.Count -gt 0) {
        $script:firstFails = ($failed | ForEach-Object { $_.Check }) -join '; '
        Write-Host "Part $($script:partName): $($failed.Count) check(s) failed - running the part once more" -ForegroundColor Yellow
        $results.RemoveRange($script:partStart, $results.Count - $script:partStart)
        $script:partTry = 2
        # Back to the deck: close what a miss left open, bring the app to the front.
        for ($b = 0; $b -lt 3; $b++) { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 400 }
        Invoke-Adb shell am start -n dev.kopche.deck/.MainActivity | Out-Null
        [void](Wait-Until { @(Invoke-RestMethod "$test/sessions") | Where-Object { $_.transport -eq 'usb' } } 10000)
        Start-Sleep -Milliseconds 1500
        return $true
    }
    if ($script:partTry -eq 2) {
        $detail = "first try failed: $($script:firstFails)"
        if ($failed.Count -eq 0) {
            [void]$results.Add([pscustomobject]@{ Check = "part $($script:partName): passed on the second try"; Result = 'PASS (2nd try)'; Detail = $detail })
            Write-Host "Part $($script:partName) passed on the second try ($detail)" -ForegroundColor Yellow
        } else { Write-Host "Part $($script:partName) failed twice" -ForegroundColor Red }
    }
    $script:partTry = 0
    return $false
}

# M18: the phone may move to another tab by itself (a tab that follows the app in front on the PC). Before tapping a
# key, open the tab it is on.
function Show-KeyTab([string]$keyId) {
    $layout = [IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json
    foreach ($p in @($layout.profiles)) {
        foreach ($pg in @($p.pages)) {
            if (@($pg.keys) -contains $keyId) {
                $tab = Get-Node "profile:$($p.id)"
                if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null; Start-Sleep -Milliseconds 800 }
                # A full page: the key went on the next page (same page in the file, shown as a 2nd page). Swipe once.
                if (-not (Wait-Until { Get-KeyNode $keyId } 1500)) { Invoke-Adb shell input swipe 2000 640 600 640 250 | Out-Null; Start-Sleep -Milliseconds 800 }
                return
            }
        }
    }
}
function Tap-Key([string]$keyId, [int]$waitMs = 2000) {
    $n = Get-KeyNode $keyId
    if (-not $n) { Show-KeyTab $keyId; $n = Wait-Until { Get-KeyNode $keyId } 4000 }
    if ($n) { Invoke-Adb shell input tap $n.X $n.Y | Out-Null; Start-Sleep -Milliseconds $waitMs; return $true }
    Tap-In "key:$keyId " 'edit:banner' $waitMs
}

# ---------- prepare ----------
if (-not ((& $adb devices) -match "^$Serial\s+device")) { throw "Phone $Serial is not connected (adb devices). Plug in the test phone with USB debugging on." }

Stop-Agent  # the running exe would lock the build output
if (-not $SkipBuild) {
    Write-Host 'Building agent and app...'
    & dotnet build (Join-Path $root 'agent\src\Kopche.Agent') -c Debug --nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'agent build failed' }
    if (-not $env:JAVA_HOME) { $env:JAVA_HOME = 'C:\Program Files\Android\Android Studio\jbr' }
    Push-Location (Join-Path $root 'android'); & .\gradlew.bat assembleDebug -q --console=plain; $code = $LASTEXITCODE; Pop-Location
    if ($code -ne 0) { throw 'app build failed' }
}
if (-not $SkipInstall) {
    $inst = (Invoke-Adb install -r $apk) -join ' '
    Add-Result 'apk installs' ($inst -match 'Success') $inst
}

# Start clean: no USB route (the agent must create it), app unpaired, phone awake.
Invoke-Adb reverse --remove-all | Out-Null
Invoke-Adb shell pm clear dev.kopche.deck | Out-Null
Invoke-Adb shell input keyevent KEYCODE_WAKEUP | Out-Null
Add-Result 'agent starts (with automatic adb reverse)' (Start-Agent)
# Remove this phone's entries from earlier runs (other phones stay paired).
$model = ((Invoke-Adb shell getprop ro.product.model) -join '').Trim()
Get-Devices | Where-Object { $_.model -like "*$model" } | ForEach-Object { Invoke-RestMethod "$test/revoke?deviceId=$($_.deviceId)" -Method Post | Out-Null }
$reversed = Wait-Until { $r = Invoke-RestMethod "$test/adb"; if (@($r) -contains $Serial) { $true } } 10000
Add-Result 'agent set up the USB route by itself' ([bool]$reversed)

# ---------- pairing ----------
Invoke-Adb logcat -c
Invoke-Adb shell am start -n dev.kopche.deck/.MainActivity | Out-Null
$pairScreen = Wait-Until { Get-Node 'pair:scan' } 8000
Add-Result 'unpaired app shows the pairing screen' ([bool]$pairScreen)
Save-Screenshot '0-pair-screen.png'
Open-PairingLink
$paired = Wait-Until { (Get-Logcat) -match 'PAIR state=paired' } 10000
Add-Result 'phone pairs from the QR link' ([bool]$paired)
Add-Result 'paired phone connects over USB' ([bool](Wait-Connected 'usb'))
$dev = @(Get-Devices) | Select-Object -Last 1
Add-Result 'PC lists the paired phone' ([bool]$dev) $(if ($dev) { "$($dev.name) ($($dev.deviceId))" })
$mic = Wait-Until { Get-KeyNode 'mic' } 8000
Add-Result 'deck shows the keys' ([bool]$mic)
if (-not $mic) { $results | Format-Table -AutoSize; exit 1 }
Save-Screenshot '1-connected.png'

if (Want 'hint') { Start-Part 'hint'; do {
# ---------- "Hold for Settings" hint: fresh app -> shown; quick tap keeps it; Settings once -> gone for good ----------
# Runs first: it needs the fresh (just cleared) app, before any other part opens Settings.
$hint = Wait-Until { Get-Node 'hint:settings' } 5000
Add-Result 'fresh app shows "Hold for Settings" by the gear' ([bool]$hint) $(if ($hint) { $hint.Desc })
$hb = @(Get-Boxes 'hint:settings') | Select-Object -First 1
$keyTop = (@(Get-Boxes 'key:') | Measure-Object -Property T -Minimum).Minimum
Add-Result 'hint covers no key' ($hb -and $keyTop -and $hb.B -le $keyTop) $(if ($hb) { "hint bottom $($hb.B), first key top $keyTop" })
Save-Screenshot 'hint-1-shown.png'
$gear = Get-Node 'status:'
Invoke-Adb shell input tap $gear.X $gear.Y | Out-Null   # the gear does nothing on a quick tap: safe
$flashed = Wait-Until { Get-Node 'hint:settings flashes:1' } 3000
Add-Result 'quick tap on the gear keeps the hint (and shakes it)' ([bool]$flashed)
Add-Result 'quick tap does not open Settings' (-not (Get-Node 'cols:plus'))
$opened = Open-Settings
Add-Result 'long press on the gear opens Settings' ([bool]$opened)
Close-Settings
$gone = Wait-Until { if (-not (Get-Node 'hint:settings') -and (Get-KeyNode 'mic')) { $true } } 3000
Add-Result 'hint is gone after Settings was opened' ([bool]$gone)
Invoke-Adb logcat -c
Invoke-Adb shell am force-stop dev.kopche.deck | Out-Null
Invoke-Adb shell am start -n dev.kopche.deck/.MainActivity | Out-Null
[void](Wait-Connected 'usb')
$back = Wait-Until { Get-KeyNode 'mic' } 8000
Add-Result 'hint stays gone after an app restart' ([bool]$back -and -not (Get-Node 'hint:settings'))
$mic = Get-KeyNode 'mic'
} while (Retry-Part) }

if (Want 'keys') { Start-Part 'keys'; do {
# ---------- tap -> agent -> ack (dry-run: resolved, not executed) ----------
Invoke-RestMethod "$test/dry-run?on=true" -Method Post | Out-Null
$since = (Invoke-RestMethod "$test/health").lastEvent
Invoke-Adb logcat -c
Invoke-Adb shell input tap $mic.X $mic.Y
$press = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'press-received' -and $_.data.keyId -eq 'mic' } } 5000
Add-Result 'agent received the press' ([bool]$press)
$steps = Get-Events $since | Where-Object { $_.kind -eq 'step-resolved' -and $_.data.keyId -eq 'mic' }
Add-Result 'agent resolved the recipe (would mute mic)' ([bool]($steps | Where-Object { $_.data.do -eq 'audio.mute' -and $_.data.params.value -eq $true })) (($steps | ForEach-Object { "$($_.data.branch):$($_.data.do)" }) -join ', ')
$done = Wait-Until { (Get-Logcat) -match 'STATUS press=\S+ key=mic status=done' } 5000
$sys = (Invoke-Adb logcat -d) -join "`n"
# Proof from the system log (Xiaomi lines): the vibrator service accepted our vibration and an AudioTrack started for us.
Add-Result 'phone vibrated on tap' ($sys -match 'VIBRATE for uid \d+ and package dev\.kopche\.deck returned allow')
Add-Result 'click sound played' ($sys -match 'AudioTrack: start.*packageName: dev\.kopche\.deck')
Add-Result 'phone got pending -> done' ([bool]($done -and (Get-Logcat) -match 'key=mic status=pending'))
if ($press) {
    $t0 = [double]@($press)[0].ms
    $ack = Get-Events $since | Where-Object { $_.kind -eq 'status-sent' -and $_.data.status -eq 'pending' } | Select-Object -First 1
    if ($ack) { $ms = [double]$ack.ms - $t0; Add-Result 'agent ack latency < 20 ms' ($ms -lt 20) ("{0:N1} ms" -f $ms) }
}

# ---------- M3: real mic mute from the phone ----------
# The PC's real default mic is used; its original mute state is restored at the end (and on failure, see trap).
Invoke-RestMethod "$test/dry-run?on=false" -Method Post | Out-Null
& $micTool -Mute 0 | Out-Null
Wait-Until { $n = Get-KeyNode 'mic'; if ($n.Desc -like '*look:off*') { $n } } 5000 | Out-Null
Invoke-Adb logcat -c
Invoke-Adb shell input tap $mic.X $mic.Y
$red = Wait-Until { $n = Get-KeyNode 'mic'; if ($n.Desc -like '*look:on*') { $n } } 5000
Add-Result 'phone tap really mutes the PC mic' ((& $micTool) -eq $true)
Add-Result 'mic key turns red (state from Windows)' ([bool]$red)
$fx = (Invoke-Adb logcat -d -s Kopche:D) -join "`n"
Add-Result 'confirm buzz on the real state change' ($fx -match 'fx=TOGGLE_ON')
Save-Screenshot '2-mic-muted-from-phone.png'
Invoke-Adb shell input tap $mic.X $mic.Y
$off = Wait-Until { $n = Get-KeyNode 'mic'; if ($n.Desc -like '*look:off*') { $n } } 5000
Add-Result 'second tap unmutes, key back to normal' ([bool]($off -and (& $micTool) -eq $false))

# ---------- M3: mute from outside (like the headset button) ----------
Invoke-Adb logcat -c
$t0 = [double]((Invoke-Adb shell 'date +%s.%N') -join '').Trim()
& $micTool -Mute 1 | Out-Null
$line = Wait-Until { ((Invoke-Adb logcat -d -v epoch -s Kopche:I) -match 'RENDER key=mic look=on') | Select-Object -First 1 } 5000 100
$sec = if ($line -and $line.Trim() -match '^(\d+\.\d+)') { [double]$Matches[1] - $t0 } else { 99 }
Add-Result 'mic muted outside Kopche -> key red (< 1 s)' ($sec -lt 1) ("{0:N2} s" -f $sec)
$fx = (Invoke-Adb logcat -d -s Kopche:D) -join "`n"
Add-Result 'no buzz for a change the phone did not ask for' (-not ($fx -match 'fx=TOGGLE_ON'))
Save-Screenshot '3-mic-muted-outside.png'
& $micTool -Mute 0 | Out-Null
Add-Result 'unmuted outside -> key back to normal' ([bool](Wait-Until { $n = Get-KeyNode 'mic'; if ($n.Desc -like '*look:off*') { $n } } 5000))

# ---------- M3: dry-run (nothing really happens) ----------
# The deck may have opened on another tab (auto profile: e.g. OBS in front on the PC); these keys are on Work.
$work = Get-Node 'profile:work'; if ($work) { Invoke-Adb shell input tap $work.X $work.Y | Out-Null; Start-Sleep -Milliseconds 800 }
Invoke-RestMethod "$test/dry-run?on=true" -Method Post | Out-Null
$since = (Invoke-RestMethod "$test/health").lastEvent
$lock = Get-KeyNode 'lock'
Invoke-Adb shell input tap $lock.X $lock.Y
$lockStep = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'step-resolved' -and $_.data.do -eq 'system.lock' -and $_.data.dryRun } } 5000
Add-Result 'dry-run: lock key resolves but the PC stays unlocked' ([bool]$lockStep)
$work = Get-KeyNode 'start_work'
Invoke-Adb shell input tap $work.X $work.Y
$ws = Wait-Until { $s = @(Get-Events $since | Where-Object { $_.kind -eq 'step-resolved' -and $_.data.keyId -eq 'start_work' }); if ($s.Count -ge 5) { $s } } 5000
Add-Result 'dry-run: "Start work" resolves all 5 steps' ([bool]$ws) (($ws | ForEach-Object { $_.data.do }) -join ', ')
Invoke-RestMethod "$test/dry-run?on=false" -Method Post | Out-Null
& $micTool -Mute $micOriginal | Out-Null

# ---------- app restart -> reconnects with stored pairing ----------
Invoke-Adb shell am force-stop dev.kopche.deck | Out-Null
Invoke-Adb logcat -c
Invoke-Adb shell am start -n dev.kopche.deck/.MainActivity | Out-Null
Add-Result 'app restart reconnects by itself' ([bool](Wait-Connected 'usb' 10000))

} while (Retry-Part) }

if (Want 'm6') { Start-Part 'm6'; do {
# ---------- M6: this screen's grid, tabs and orientation (from the app's settings) ----------

$since = (Invoke-RestMethod "$test/health").lastEvent
$opened = Open-Settings
Add-Result 'settings show the screen section' ([bool]$opened)
# The grid the PC last sent (the Rows number may be scrolled out of view here).
$lastGrid = (Get-Events 0 | Where-Object { $_.kind -eq 'layout-sent' } | Select-Object -Last 1).data.grid
$cols, $rows = $lastGrid -split 'x' | ForEach-Object { [int]$_ }
$grid0 = "${cols}x$rows"
Tap-Node 'cols:plus' | Out-Null
$wider = Wait-Layout $since { param($d) $d.grid -eq "$($cols + 1)x$rows" }
Add-Result 'columns + gives the phone a wider grid' ([bool]$wider) "${cols}x$rows -> $($wider.data.grid)"
$since = (Invoke-RestMethod "$test/health").lastEvent
Tap-Node 'cols:minus' | Out-Null
Add-Result 'columns - goes back' ([bool](Wait-Layout $since { param($d) $d.grid -eq "${cols}x$rows" }))

$since = (Invoke-RestMethod "$test/health").lastEvent
Tap-Node 'tab:gaming' | Out-Null
$hidden = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'device-settings' -and ($_.data.profilesShown -split ',') -contains 'work' -and ($_.data.profilesShown -split ',') -notcontains 'gaming' } } 5000
Close-Settings
$gone = Wait-Until { if ((Get-Node 'profile:work') -and -not (Get-Node 'profile:gaming')) { $true } } 5000
if (-not ($hidden -and $gone)) { Save-Screenshot 'm6-hide-tab-fail.png' }
Add-Result 'hiding a tab removes it from the top bar' ([bool]($hidden -and $gone)) "shown=$(@(Get-Events $since | Where-Object { $_.kind -eq 'device-settings' } | ForEach-Object { $_.data.profilesShown }) -join ' | ')"
Open-Settings | Out-Null
Tap-Node 'tab:gaming' | Out-Null
Close-Settings
Add-Result 'tab comes back when chosen again' ([bool](Wait-Until { Get-Node 'profile:gaming' } 5000))

# "Auto" follows the phone's motion sensor, so how the phone lies on the desk would decide the grid (flat or upright =
# portrait a moment later, and "Rows -" then makes a tall grid). Pin the screen to landscape while these checks run and
# put the person's rotation setting back afterwards (and in the trap). An app's own portrait choice still wins.
Pin-Landscape
$since = (Invoke-RestMethod "$test/health").lastEvent
Open-Settings | Out-Null
Tap-Node 'orientation:portrait' | Out-Null
$portrait = Wait-Layout $since { param($d) $p = $d.grid -split 'x'; [int]$p[0] -lt [int]$p[1] }
$turned = Wait-Until { if (((Invoke-Adb shell dumpsys window displays) -join ' ') -match ' cur=(\d+)x(\d+)' -and [int]$Matches[1] -lt [int]$Matches[2]) { $true } } 9000  # cur=WxH: portrait = narrower than tall
if (-not ($portrait -and $turned)) { Save-Screenshot 'm6-portrait-fail.png'; Write-Host "  rotation: $(Invoke-Adb shell cmd window user-rotation) | $((Invoke-Adb shell dumpsys window displays) -match ' cur=' | Select-Object -First 1)" }
Add-Result 'portrait: screen turns and grid gets more rows' ([bool]($portrait -and $turned)) $portrait.data.grid
$since = (Invoke-RestMethod "$test/health").lastEvent
Tap-Node 'orientation:auto' | Out-Null
# HyperOS moves the rotation lock to the rotation an app asks for (portrait above), as long as it asks: pin landscape
# again once the app has let go (Auto), so "Auto" follows the (pinned) phone, not the lock HyperOS left.
Start-Sleep -Milliseconds 800
Pin-Landscape
Close-Settings
$back = Wait-Layout $since { param($d) $d.grid -eq $grid0 }
$wide = Wait-Until { if (((Invoke-Adb shell dumpsys window displays) -join ' ') -match ' cur=(\d+)x(\d+)' -and [int]$Matches[1] -gt [int]$Matches[2]) { $true } } 5000
if (-not ($back -and $wide)) { Save-Screenshot 'm6-auto-fail.png' }
Add-Result 'auto: grid follows the screen again' ([bool]($back -and $wide)) "back to $grid0, landscape=$([bool]$wide)"


# ---------- M6: pages (swipe) and folders (back key) ----------
Tap-Node 'profile:work' | Out-Null
$apps = Wait-Until { Get-KeyNode 'apps' } 5000
if ($apps) { Invoke-Adb shell input tap $apps.X $apps.Y | Out-Null }
$back = Wait-Until { Get-KeyNode 'back' } 5000
$inFolder = [bool]$back -and -not (Get-KeyNode 'mic')
if ($back) { Invoke-Adb shell input tap $back.X $back.Y | Out-Null }
Add-Result 'folder opens with a back key, back returns' ($inFolder -and [bool](Wait-Until { Get-KeyNode 'mic' } 5000))

$since = (Invoke-RestMethod "$test/health").lastEvent
Open-Settings | Out-Null
Tap-Node 'rows:minus' | Out-Null
Tap-Node 'rows:minus' | Out-Null           # one row: Work's keys no longer fit on one page
$oneRow = Wait-Layout $since { param($d) ($d.grid -split 'x')[1] -eq '1' }
Close-Settings
$first = Wait-Until { Get-KeyNode 'mic' } 5000
$hiddenBefore = -not (Get-KeyNode 'playpause')
Invoke-Adb shell input swipe 2000 640 600 640 250 | Out-Null
$second = Wait-Until { Get-KeyNode 'playpause' } 5000
Add-Result 'small grid: keys continue on a 2nd page, swipe shows it' ([bool]($oneRow -and $first -and $hiddenBefore -and $second)) $oneRow.data.grid
Invoke-Adb shell input swipe 600 640 2000 640 250 | Out-Null
Open-Settings | Out-Null
Tap-Node 'rows:plus' | Out-Null
Tap-Node 'rows:plus' | Out-Null
Close-Settings
Restore-Rotation


# ---------- M6: fake screen-off (first touch only wakes; wake on a key turning red) ----------
function Dim-Now { Invoke-Adb shell am start -n dev.kopche.deck/.MainActivity -a android.intent.action.VIEW -d 'kopche://screen-off' | Out-Null }
Tap-Node 'profile:work' | Out-Null
$mic = Wait-Until { Get-KeyNode 'mic' } 5000
Dim-Now
$dark = Wait-Until { Get-Node 'screen-off' } 5000
$since = (Invoke-RestMethod "$test/health").lastEvent
Invoke-Adb shell input tap $mic.X $mic.Y | Out-Null
$awake = Wait-Until { if (-not (Get-Node 'screen-off')) { $true } } 5000
Start-Sleep -Milliseconds 500
$pressed = Get-Events $since | Where-Object { $_.kind -eq 'press-received' }
Add-Result 'dark screen: first touch only wakes, presses nothing' ([bool]($dark -and $awake -and -not $pressed))

Dim-Now
Wait-Until { Get-Node 'screen-off' } 5000 | Out-Null
& $micTool -Mute 1 | Out-Null        # like the headset button: mic key turns red on the PC's word
$woke = Wait-Until { if (-not (Get-Node 'screen-off')) { $true } } 5000
& $micTool -Mute 0 | Out-Null
Add-Result 'dark screen wakes when a key turns red' ([bool]$woke)


# ---------- M6: dedicated deck (reliable screen, full screen, open on phone start) ----------
function Test-StatusBar { $l = (Invoke-Adb shell dumpsys window) -join "`n"; if ($l -match 'type=statusBars frame=\S+ visible=(true|false)') { $Matches[1] -eq 'true' } }
Open-Settings | Out-Null
Tap-Node 'settings:reliable' | Out-Null
$rel = Wait-Until { Get-Node 'reliable:' } 5000
$steps = (Get-UiNodes | Where-Object { $_.'content-desc' -like 'rel-step:*' } | ForEach-Object { ($_.'content-desc' -split ':')[1] }) -join ', '
Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 600
Add-Result '"Make this deck reliable" shows the steps for this phone' ([bool]$rel) "$($rel.Desc -replace 'reliable:', ''): $steps"

Open-Settings | Out-Null
Tap-Node 'dedicated-full:false' | Out-Null
Close-Settings
$hidden = Wait-Until { if ((Test-StatusBar) -eq $false) { $true } } 5000
$dot = Get-Node 'status:'   # the slider sits near the top (under "Save restore point")
Invoke-Adb shell input swipe $dot.X $dot.Y $dot.X $dot.Y 900 | Out-Null
Add-Result 'click volume slider shows in full screen' ([bool](Wait-Until { Get-Node 'settings' } 5000) -and [bool](Find-Node 'volume:'))
Close-Settings
Open-Settings | Out-Null
Tap-Node 'dedicated-full:true' | Out-Null
Close-Settings
Add-Result 'full screen hides the bars, off shows them again' ([bool]($hidden -and (Wait-Until { if (Test-StatusBar) { $true } } 5000)))

Open-Settings | Out-Null
Tap-Node 'dedicated-boot:false' | Out-Null
Close-Settings
Invoke-Adb shell appops set dev.kopche.deck SYSTEM_ALERT_WINDOW allow | Out-Null   # what the user grants on the reliable screen
Invoke-Adb shell am force-stop dev.kopche.deck | Out-Null
Invoke-Adb shell am broadcast -a dev.kopche.deck.TEST_BOOT -n dev.kopche.deck/.BootReceiver -f 32 | Out-Null   # 32: reach a stopped app
$opened = Wait-Until { if ((Invoke-Adb shell dumpsys activity activities | Select-String 'topResumedActivity') -match 'dev\.kopche\.deck') { $true } } 8000
Add-Result 'phone start opens the deck by itself (and it connects)' ([bool]($opened -and (Wait-Connected 'usb' 15000)))
Open-Settings | Out-Null
Tap-Node 'dedicated-boot:true' | Out-Null
Close-Settings
Invoke-Adb shell appops set dev.kopche.deck SYSTEM_ALERT_WINDOW default | Out-Null

# ---------- M6: auto profile (the app in front on the PC) ----------
# Uses OBS (listed in the Stream profile): brought to the front for a moment, then put back as it was.
$fg = Join-Path $PSScriptRoot 'foreground.ps1'
$obsWasMin = powershell -File $fg -Process obs64 -IsMinimized
if ("$obsWasMin" -eq 'not-running') {
    Add-Result 'auto profile (needs OBS running)' $true 'skipped: OBS is not running'
} else {
    Open-Settings | Out-Null   # remember the phone's own choice, test from "Switch and stay"
    $modeWas = 'stay'; if ($n = Get-Node 'auto-profile:') { $modeWas = $n.Desc -replace 'auto-profile:', '' }
    Tap-Node 'auto-mode:stay' | Out-Null
    Close-Settings
    powershell -File $fg -Process obs64 -Minimize | Out-Null   # OBS may already be in front: then bringing it up is no change
    Start-Sleep -Milliseconds 800
    Tap-Node 'profile:work' | Out-Null
    Wait-Until { Get-KeyNode 'start_work' } 5000 | Out-Null
    $since = (Invoke-RestMethod "$test/health").lastEvent
    powershell -File $fg -Process obs64 | Out-Null
    $stream = Wait-Until { Get-KeyNode 'go_live' } 5000
    $ev = Get-Events $since | Where-Object { $_.kind -eq 'auto-profile' } | Select-Object -Last 1
    Add-Result 'OBS in front -> deck opens Stream by itself' ([bool]$stream) "$($ev.data.process) -> $($ev.data.profileId)"

    powershell -File $fg -Process obs64 -Minimize | Out-Null   # something else in front: no revert, deck stays
    Start-Sleep -Milliseconds 800
    $stayed = [bool](Get-KeyNode 'go_live')
    Tap-Node 'profile:work' | Out-Null
    Add-Result 'leaving OBS keeps Stream; a tab tapped by hand wins' ($stayed -and [bool](Wait-Until { Get-KeyNode 'start_work' } 5000))

    Open-Settings | Out-Null
    $back = (Tap-Node 'auto-mode:back') -and [bool](Wait-Until { Get-Node 'auto-profile:back' } 5000)
    Close-Settings
    powershell -File $fg -Process obs64 | Out-Null
    $stream = Wait-Until { Get-KeyNode 'go_live' } 5000
    powershell -File $fg -Process obs64 -Minimize | Out-Null
    $work = [bool](Wait-Until { Get-KeyNode 'start_work' } 8000)
    Add-Result '"Switch and go back": leaving OBS returns to Work' ($back -and [bool]$stream -and $work) "chosen=$back stream=$([bool]$stream) work=$work"

    Open-Settings | Out-Null
    $off = (Tap-Node 'auto-mode:off') -and [bool](Wait-Until { Get-Node 'auto-profile:off' } 5000)
    Close-Settings
    $since = (Invoke-RestMethod "$test/health").lastEvent
    powershell -File $fg -Process obs64 | Out-Null
    Start-Sleep -Milliseconds 1500
    $ev = Get-Events $since | Where-Object { $_.kind -eq 'auto-profile' } | Select-Object -Last 1
    Add-Result 'switched off on the phone -> OBS in front changes nothing' ($off -and [bool](Get-KeyNode 'start_work') -and $ev.data.devices.Count -eq 0)

    Open-Settings | Out-Null
    Tap-Node "auto-mode:$modeWas" | Out-Null   # leave the phone as the e2e found it
    Close-Settings
    if ("$obsWasMin" -eq 'True') { powershell -File $fg -Process obs64 -Minimize | Out-Null }
}

} while (Retry-Part) }

if (Want 'm7') { Start-Part 'm7'; do {
# ---------- M7: make a key on the phone, press it, delete it ----------
# Edits really go to the PC's layout file; keep a copy and put it back whatever happens.
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$work = Get-Node 'profile:work'; if ($work) { Invoke-Adb shell input tap $work.X $work.Y | Out-Null; Start-Sleep -Milliseconds 800 }
[void](Open-Settings)
$editing = (Tap-Node 'settings:edit') -and (Wait-Until { Get-Node 'edit:banner' } 5000)
Add-Result 'Settings -> "Edit keys" opens edit mode' ([bool]$editing)
# The person's own keys may fill a tab (Work had 15 of 15): use the first tab on the phone that still has an empty square.
if ($editing -and -not (Get-Node 'add:')) {
    foreach ($tabDesc in @(Get-UiNodes | ForEach-Object { $_.'content-desc' } | Where-Object { $_ -like 'profile:*' })) {
        if (Tap-Node $tabDesc) { Start-Sleep -Milliseconds 800; if (Get-Node 'add:') { break } }
    }
}
$before = @(Get-UiNodes | Where-Object { $_.'content-desc' -like 'key:k-*' }).Count
$form = (Tap-In 'add:' 'edit:banner' 1500) -and (Wait-Until { Get-Node 'edit:label' } 8000)
$picked = $form -and (Tap-In 'edit:action' 'editor' 1500) -and (Tap-In 'action:audio.mute' 'actions' 1200) -and
          (Tap-In 'param:device:choose' 'editor' 2000) -and (Tap-In 'option:speakers' 'options:' 1000)
Add-Result 'key form: action list and device list come from the PC' ([bool]$picked)
Add-Result 'a picked device shows by name and can not be typed over' ([bool]($picked -and (Get-Node 'param:device=')))
Save-Screenshot '7-editor.png'
$since = (Invoke-RestMethod "$test/health").lastEvent
[void](Tap-In 'edit:save' 'editor' 500)
$newKey = Wait-Until { Get-UiNodes | Where-Object { $_.'content-desc' -like 'key:k-*' } | Select-Object -Skip $before -First 1 } 8000
$keyId = if ($newKey) { ($newKey.'content-desc' -split ' ')[0] -replace '^key:', '' }
Add-Result 'saved key shows up on the deck' ([bool]$newKey) $keyId
$spk = Get-KeyNode 'speakers'; $mine = if ($keyId) { Get-KeyNode $keyId }
$same = $mine -and $spk -and (($mine.Desc -split ' ')[1] -eq ($spk.Desc -split ' ')[1])
Add-Result 'new key shows the real speaker state' ([bool]$same) "$($mine.Desc) / $($spk.Desc)"
$done = Get-Node 'edit:done'; if ($done) { Invoke-Adb shell input tap $done.X $done.Y | Out-Null; Start-Sleep -Milliseconds 800 }
if ($keyId) {
    Invoke-RestMethod "$test/dry-run?on=true" -Method Post | Out-Null
    $since = (Invoke-RestMethod "$test/health").lastEvent
    $mine = Get-KeyNode $keyId
    if (-not $mine) { Show-KeyTab $keyId; $mine = Wait-Until { Get-KeyNode $keyId } 4000 }
    Invoke-Adb shell input tap $mine.X $mine.Y | Out-Null
    $step = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'step-resolved' -and $_.data.keyId -eq $keyId -and $_.data.do -eq 'audio.mute' -and $_.data.params.device -eq 'speakers' } } 5000
    Add-Result 'pressing it runs "mute speakers" (dry-run)' ([bool]$step)
    Invoke-RestMethod "$test/dry-run?on=false" -Method Post | Out-Null
    [void](Open-Settings); [void](Tap-Node 'settings:edit'); [void](Wait-Until { Get-Node 'edit:banner' } 5000)
    # M13: Copy in the key window, Paste in the bar: a second key with the same setup; then delete the copy.
    $copyId = $null
    if ((Tap-Key $keyId) -and (Wait-Until { Get-Node 'edit:copy' } 5000) -and (Tap-Node 'edit:copy') -and
        (Wait-Until { Get-Node 'edit:copied' } 3000)) {
        Save-Screenshot '7-copied.png'
        [void](Tap-Node 'edit:paste')
        $copyId = Wait-Until {
            $keys = ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).keys
            $orig = $keys.$keyId | ConvertTo-Json -Depth 10 -Compress
            $keys.PSObject.Properties | Where-Object { $_.Name -ne $keyId -and $_.Name -like 'k-*' -and ($_.Value | ConvertTo-Json -Depth 10 -Compress) -eq $orig } |
                Select-Object -First 1 -ExpandProperty Name
        } 8000
    }
    $copyShown = $copyId -and (Wait-Until { Get-KeyNode $copyId } 5000)
    if ($copyId -and -not $copyShown) { Show-KeyTab $copyId; $copyShown = Wait-Until { Get-KeyNode $copyId } 4000 }   # a full page: on the next one
    Add-Result 'Copy / Paste on the phone makes a second key with the same setup' ([bool]$copyShown) $copyId
    [void](Tap-Node 'edit:cancel-copy')
    if ($copyShown) {
        [void]((Tap-Key $copyId) -and (Tap-In 'edit:delete' 'editor' 600) -and (Tap-In 'edit:delete' 'editor' 1500) -and
               (Wait-Until { -not (Get-KeyNode $copyId) } 8000))
    }
    # M13: more steps on the phone (add a wait), take one away again, then "Remove the action".
    $keyDef = { ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).keys.$keyId }
    $two = (Tap-Key $keyId) -and (Wait-Until { Get-Node 'edit:label' } 5000) -and (Tap-In 'edit:more-steps' 'editor' 600) -and
           (Tap-In 'edit:add-wait' 'editor' 600) -and (Tap-In 'edit:save' 'editor' 500) -and
           (Wait-Until { $d = & $keyDef; if (@($d.actions).Count -eq 2 -and @($d.actions)[1].do -eq 'wait') { $d } } 6000)
    Save-Screenshot '13-phone-steps.png'
    # A miss leaves the key window open: close it so the next checks still run.
    $closeEditor = { if (Get-Node 'editor') { [void](Tap-In 'edit:cancel' 'editor' 600) } }
    & $closeEditor
    $one = $two -and (Tap-Key $keyId) -and (Wait-Until { Get-Node 'edit:label' } 5000) -and
           (Tap-In 'step-remove:1' 'editor' 600) -and (Tap-In 'edit:save' 'editor' 500) -and
           (Wait-Until { $d = & $keyDef; if (@($d.actions).Count -eq 1 -and $d.state) { $d } } 6000)
    & $closeEditor
    Add-Result 'phone: add a wait step to a key, then take it away (an ordinary key again)' ([bool]$one)
    $none = (Tap-Key $keyId) -and (Wait-Until { Get-Node 'edit:label' } 5000) -and (Tap-In 'edit:clear-action' 'editor' 600) -and
            (Tap-In 'edit:save' 'editor' 500) -and (Wait-Until { $d = & $keyDef; if ($d -and -not $d.actions -and -not $d.state) { $d } } 6000)
    & $closeEditor
    Add-Result 'phone: "Remove the action" leaves a name-only key' ([bool]$none)

    # M13: tabs and pages from the phone: add a tab, give it a second page, delete the page and the tab.
    $profilesOf = { @(([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).profiles) }
    $newTab = $null
    if ((Tap-Node 'edit:tabs') -and (Wait-Until { Get-Node 'tabs' } 4000) -and (Tap-In 'tabs:add' 'tabs' 800) -and (Tap-Node 'tabs:name')) {
        Invoke-Adb shell input text 'E2E%stab' | Out-Null; Start-Sleep -Milliseconds 400
        Invoke-Adb shell input keyevent 66 | Out-Null  # the keyboard's Done saves (it covers the Save button in landscape)
        $newTab = Wait-Until { & $profilesOf | Where-Object { $_.name -eq 'E2E tab' } | Select-Object -First 1 } 6000
    }
    $pageMade = $newTab -and (Tap-In "tabs:tab:$($newTab.id)" 'tabs' 800) -and (Tap-In "tabs:page-add:$($newTab.id)" 'tabs' 800) -and (Tap-Node 'tabs:save') -and
                (Wait-Until { & $profilesOf | Where-Object { $_.id -eq $newTab.id -and @($_.pages).Count -eq 2 } } 6000)
    Save-Screenshot '13-phone-tabs.png'
    $pageGone = $pageMade -and (Tap-In "tabs:page:$($newTab.id)/p2:delete" 'tabs' 500) -and (Tap-In "tabs:page:$($newTab.id)/p2:delete" 'tabs' 500) -and
                (Wait-Until { & $profilesOf | Where-Object { $_.id -eq $newTab.id -and @($_.pages).Count -eq 1 } } 6000)
    $tabGone = $newTab -and (Tap-In "tabs:tab:$($newTab.id):delete" 'tabs' 500) -and (Tap-In "tabs:tab:$($newTab.id):delete" 'tabs' 500) -and
               (Wait-Until { -not (& $profilesOf | Where-Object { $_.id -eq $newTab.id }) } 6000)
    [void](Tap-Node 'tabs:close')
    Add-Result 'phone: Tabs -> add a tab and a page, delete them again' ([bool]($newTab -and $pageMade -and $pageGone -and $tabGone)) $newTab.id

    $deleted = (Tap-Key $keyId) -and (Tap-In 'edit:delete' 'editor' 600) -and (Tap-In 'edit:delete' 'editor' 1500) -and
               (Wait-Until { -not (Get-KeyNode $keyId) } 8000)
    Add-Result 'delete removes it again' ([bool]$deleted)
    $done = Get-Node 'edit:done'; if ($done) { Invoke-Adb shell input tap $done.X $done.Y | Out-Null; Start-Sleep -Milliseconds 800 }
}
$restored = (& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $layoutCopy)
Add-Result 'layout file is back as it was' $restored
if (-not $restored) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }

} while (Retry-Part) }

if (Want 'm8') { Start-Part 'm8'; do {
# ---------- M8: PC editor in a hidden browser: add a key, swap it, undo twice ----------
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$editUrl = (Invoke-RestMethod "$test/editor").url
$browser = $null
try {
    $browser = Start-Browser $editUrl (Join-Path $out 'browser-profile')
    $wait = 'for (let i = 0; i < 60; i++) { if (COND) return true; await new Promise(r => setTimeout(r, 200)); } return false;'
    $shown = Invoke-Js $browser ($wait -replace 'COND', "document.querySelectorAll('#grid-view .key').length > 0")
    Add-Result 'PC editor page opens and shows the keys' ([bool]$shown)
    # Same as on the phone: the first tab may be full of the person's own keys; go to one with an empty square.
    Invoke-Js $browser @"
if (!document.querySelector('#grid-view .cell.empty'))
  for (const b of [...document.querySelectorAll('#profiles button:not(.add)')]) {
    b.click(); await new Promise(r => setTimeout(r, 500));
    if (document.querySelector('#grid-view .cell.empty')) break;
  }
return true;
"@ | Out-Null
    $formOk = Invoke-Js $browser ("document.querySelector('#grid-view .cell.empty').click();" +
        ($wait -replace 'COND', "!document.getElementById('panel').hidden && document.querySelectorAll('#f-action option').length > 5"))
    Invoke-Js $browser @"
document.getElementById('f-label').value = 'PC test';
document.querySelector('#f-icons button').click();
const a = document.getElementById('f-action'); a.value = 'media.next'; a.dispatchEvent(new Event('change'));
return true;
"@ | Out-Null
    $plain = Invoke-Js $browser "return document.getElementById('on-color-field').offsetParent === null;"
    Add-Result 'PC form: actions come from the PC; "colour when on" only for on/off actions' ([bool]($formOk -and $plain))
    Save-BrowserShot $browser (Join-Path $out '8-pc-editor.png')
    $since = (Invoke-RestMethod "$test/health").lastEvent
    Invoke-Js $browser ("document.getElementById('save').click();" + ($wait -replace 'COND', "document.getElementById('panel').hidden")) | Out-Null
    $ev = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'editor' -and $_.data.deviceId -eq 'pc' -and $_.data.op -eq 'add' -and $_.data.ok } } 5000
    $pcKey = if ($ev) { $ev.data.keyId }
    if ($pcKey) {
        # Show the tab the key went to on the phone (a tab tap only switches the view).
        $prof = ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).profiles |
            Where-Object { ($_.pages | ForEach-Object { $_.keys }) -contains $pcKey } | Select-Object -First 1
        $tab = if ($prof) { Get-Node "profile:$($prof.id)" }
        if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null; Start-Sleep -Milliseconds 600 }
    }
    $onPhone =$pcKey -and (Wait-Until { Get-KeyNode $pcKey } 8000)
    Add-Result 'key saved on the PC shows up on the phone' ([bool]$onPhone) $pcKey
    if ($pcKey) {
        $first = Invoke-Js $browser @"
const src = document.querySelector('[data-key="$pcKey"]'), dst = document.querySelector('#grid-view .key[data-key]');
const dt = new DataTransfer();
src.dispatchEvent(new DragEvent('dragstart', { dataTransfer: dt, bubbles: true }));
dst.dispatchEvent(new DragEvent('dragover', { dataTransfer: dt, bubbles: true, cancelable: true }));
dst.dispatchEvent(new DragEvent('drop', { dataTransfer: dt, bubbles: true, cancelable: true }));
return dst.dataset.key;
"@
        $swapped = Invoke-Js $browser ($wait -replace 'COND', "document.querySelector('#grid-view .key[data-key]').dataset.key === '$pcKey'")
        Add-Result 'drag and drop on the PC swaps two keys' ([bool]$swapped) "with $first"
        Save-BrowserShot $browser (Join-Path $out '8-pc-editor-moved.png')
        Invoke-Js $browser ("document.getElementById('undo').click();" + ($wait -replace 'COND', "document.querySelector('#grid-view .key[data-key]').dataset.key === '$first'")) | Out-Null
        Invoke-Js $browser ("document.activeElement?.blur(); document.dispatchEvent(new KeyboardEvent('keydown', { key: 'з', code: 'KeyZ', ctrlKey: true, bubbles: true }));" + ($wait -replace 'COND', "!document.querySelector('[data-key=`"$pcKey`"]')")) | Out-Null
        $gone = Wait-Until { -not (Get-KeyNode $pcKey) } 8000
        Add-Result 'undo on the PC (button, then Ctrl+Z on a Bulgarian layout) takes both changes back (phone too)' ([bool]$gone)
    }
    $note = Invoke-Js $browser ("document.querySelector('[data-key=`"mic`"]').click();" +
        ($wait -replace 'COND', "document.getElementById('form-note').offsetParent !== null && document.getElementById('action-field').offsetParent === null"))
    Add-Result 'PC form on a ready-made key: name/icon/colours only, with a note' ([bool]$note)

    # M13: the steps of a multi-step key (the shipped "Start work"): remove the first, add a wait, save; then undo.
    Invoke-Js $browser ("document.getElementById('cancel').click();" + @"
for (const b of [...document.querySelectorAll('#profiles button:not(.add)')]) {
  if (document.querySelector('[data-key="start_work"]')) break;
  b.click(); await new Promise(r => setTimeout(r, 500));
}
return true;
"@) | Out-Null
    $listed = Invoke-Js $browser ("document.querySelector('[data-key=`"start_work`"]').click();" +
        ($wait -replace 'COND', "!document.getElementById('steps-field').hidden && document.querySelectorAll('#f-steps li').length >= 2"))
    $before = if ($listed) { Invoke-Js $browser "return document.querySelectorAll('#f-steps li').length;" }
    Invoke-Js $browser @"
document.querySelector('#f-steps li button.danger').click();
const add = document.getElementById('f-add-step'); add.value = 'wait'; add.dispatchEvent(new Event('change'));
const s = document.getElementById('f-wait-seconds'); s.value = '2.5'; s.dispatchEvent(new Event('input'));
return true;
"@ | Out-Null
    Save-BrowserShot $browser (Join-Path $out '13-pc-steps.png')
    Invoke-Js $browser ("document.getElementById('save').click();" + ($wait -replace 'COND', "document.getElementById('panel').hidden")) | Out-Null
    $def = Wait-Until { $k = ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).keys.start_work; if (-not $k.template -and $k.actions) { $k } } 5000
    $okSteps = $def -and @($def.actions).Count -eq $before -and @($def.actions)[-1].do -eq 'wait' -and @($def.actions)[-1].ms -eq 2500
    Add-Result 'PC form edits the steps of a multi-step key (remove one, add a 2.5 s wait)' ([bool]$okSteps) "$before steps"
    Invoke-Js $browser ("document.getElementById('undo').click();" + ($wait -replace 'COND', "true")) | Out-Null
    $back = Wait-Until { ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).keys.start_work.template } 5000

    # M13: "Nothing" on a one-action key makes it a label-only key; undo brings the action back.
    Invoke-Js $browser ("document.querySelector('#grid-view .key[data-key=`"lock`"], #grid-view .key[data-key=`"next`"]')?.click();" +
        ($wait -replace 'COND', "!document.getElementById('panel').hidden && document.getElementById('f-action').value !== ''")) | Out-Null
    $cleared = $null
    $clearId = Invoke-Js $browser "return S.form?.keyId || '';"
    if ($clearId) {
        Invoke-Js $browser ("const a = document.getElementById('f-action'); a.value = ''; a.dispatchEvent(new Event('change')); document.getElementById('save').click();" +
            ($wait -replace 'COND', "document.getElementById('panel').hidden")) | Out-Null
        $cleared = Wait-Until { $k = ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).keys.$clearId; if ($k -and -not $k.template -and -not $k.actions -and $k.label) { $k } } 5000
        Invoke-Js $browser ("document.getElementById('undo').click();" + ($wait -replace 'COND', "true")) | Out-Null
        [void](Wait-Until { ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).keys.$clearId.template } 5000)
    }
    Add-Result '"Nothing" on the PC makes a label-only key (undo brings it back)' ([bool]($cleared -and $back)) $clearId
} catch {
    Add-Result 'PC editor check ran' $false $_.Exception.Message
} finally {
    if ($browser) { Stop-Browser $browser }
}
$restored = (& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $layoutCopy)
Add-Result 'layout file is back as it was (PC editor)' $restored
if (-not $restored) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }

} while (Retry-Part) }

if (Want 'm9') { Start-Part 'm9'; do {
# ---------- M9: new tab, page, folder from the PC editor; move a key into the folder; delete the tab ----------
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$browser = $null
try {
    $browser = Start-Browser (Invoke-RestMethod "$test/editor").url (Join-Path $out 'browser-profile')
    $wait = 'for (let i = 0; i < 60; i++) { if (COND) return true; await new Promise(r => setTimeout(r, 200)); } return false;'
    # Helpers inside the page: right-click an element, click a menu entry, answer the name window.
    Invoke-Js $browser @"
window.confirm = () => true;
window.t = {
  rclick: (node) => node.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: 300, clientY: 200 })),
  menu: (text) => { const b = [...document.querySelectorAll('#menu button')].find(x => x.textContent.includes(text)); if (!b) throw new Error('no menu entry ' + text); b.click(); },
  ask: (name) => { document.getElementById('ask-name').value = name; document.getElementById('ask-ok').click(); },
  tab: (name) => [...document.querySelectorAll('#profiles button')].find(x => x.textContent.includes(name)),
};
for (let i = 0; i < 50 && !document.querySelector('#grid-view .key'); i++) await new Promise(r => setTimeout(r, 200));
return true;
"@ | Out-Null
    $tabs0 = Invoke-Js $browser "return document.querySelectorAll('#profiles button').length;"
    Invoke-Js $browser "document.querySelector('#profiles button.add').click(); await new Promise(r => setTimeout(r, 300)); t.ask('E2E tab'); return true;" | Out-Null
    $made = Invoke-Js $browser ($wait -replace 'COND', "t.tab('E2E tab') && document.querySelector('#profiles button.on').textContent.includes('E2E tab')")
    for ($i = 0; $i -lt $tabs0; $i++) {
        Invoke-Js $browser "t.rclick(t.tab('E2E tab')); t.menu('Move left'); await new Promise(r => setTimeout(r, 900)); return true;" | Out-Null
    }
    $first = Invoke-Js $browser ($wait -replace 'COND', "document.querySelector('#profiles button').textContent.includes('E2E tab')")
    $state = Invoke-RestMethod ("http://127.0.0.1:{0}/edit/api/state" -f ([Uri](Invoke-RestMethod "$test/editor").url).Port) -Headers @{ 'X-Kopche-Editor' = ([Uri](Invoke-RestMethod "$test/editor").url).Fragment.TrimStart('#') }
    $tabId = ($state.layout.profiles | Where-Object { $_.name -eq 'E2E tab' }).id
    # The phone may have its 3 tabs chosen by hand (earlier check): the new tab is then offered in Settings, not shown on top.
    Open-Settings | Out-Null
    $onPhone = $tabId -and [bool](Find-Node "tab:$tabId")
    Add-Result 'new tab made on the PC (moved to the front) reaches the phone' ([bool]($made -and $first -and $onPhone)) $tabId

    Invoke-Js $browser "[...document.querySelectorAll('#pages button')].find(b => b.classList.contains('add')).click(); await new Promise(r => setTimeout(r, 300)); t.ask(''); return true;" | Out-Null
    $page2 = Invoke-Js $browser ($wait -replace 'COND', "document.querySelectorAll('#pages button:not(.add)').length === 2")
    Invoke-Js $browser "[...document.querySelectorAll('#where button')].pop().click(); await new Promise(r => setTimeout(r, 300)); t.ask('E2E folder'); return true;" | Out-Null
    $folder = Invoke-Js $browser ($wait -replace 'COND', "[...document.querySelectorAll('#grid-view .key')].some(k => k.textContent.includes('E2E folder'))")
    Add-Result 'new page and new folder on the PC' ([bool]($page2 -and $folder))

    Invoke-Js $browser ("document.querySelector('#grid-view .cell.empty').click();" + ($wait -replace 'COND', "!document.getElementById('panel').hidden && document.querySelectorAll('#f-action option').length > 5") +
        "") | Out-Null
    Invoke-Js $browser ("document.getElementById('f-label').value = 'E2E key'; document.getElementById('save').click();" + ($wait -replace 'COND', "[...document.querySelectorAll('#grid-view .key')].some(k => k.textContent.includes('E2E key'))")) | Out-Null
    Invoke-Js $browser @"
const k = [...document.querySelectorAll('#grid-view .key')].find(k => k.textContent.includes('E2E key'));
t.rclick(k); t.menu('Move to'); await new Promise(r => setTimeout(r, 100)); t.menu('E2E folder');
return true;
"@ | Out-Null
    $inFolder = Invoke-Js $browser (($wait -replace 'COND', "![...document.querySelectorAll('#grid-view .key')].some(k => k.textContent.includes('E2E key'))") +
        "")
    $opened = Invoke-Js $browser ("[...document.querySelectorAll('#grid-view .key')].find(k => k.textContent.includes('E2E folder')).dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));" +
        ($wait -replace 'COND', "[...document.querySelectorAll('#grid-view .key')].some(k => k.textContent.includes('E2E key'))"))
    Add-Result 'right-click -> Move to... puts a key into the folder' ([bool]($inFolder -and $opened))
    Save-BrowserShot $browser (Join-Path $out '9-pc-editor-folder.png')

    # M13: Ctrl+C on the folder key (its name box has the cursor), Ctrl+V on the page: a second folder with its own copy of the key.
    $pasted = Invoke-Js $browser (@"
document.querySelector('#grid-view .key.back').click();
for (let i = 0; i < 30 && ![...document.querySelectorAll('#grid-view .key')].some(k => k.textContent.includes('E2E folder')); i++) await new Promise(r => setTimeout(r, 200));
[...document.querySelectorAll('#grid-view .key')].find(k => k.textContent.includes('E2E folder')).click();
await new Promise(r => setTimeout(r, 500));
const dt = new DataTransfer();
document.activeElement.dispatchEvent(new ClipboardEvent('copy', { clipboardData: dt, bubbles: true, cancelable: true }));
if (!dt.getData('text/plain').startsWith('kopche-key:')) return false;
document.activeElement.dispatchEvent(new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true }));
"@ + ($wait -replace 'COND', "[...document.querySelectorAll('#grid-view .key')].filter(k => k.textContent.includes('E2E folder')).length === 2"))
    $copyInside = $pasted -and (Invoke-Js $browser ("[...document.querySelectorAll('#grid-view .key')].filter(k => k.textContent.includes('E2E folder'))[1].dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));" +
        ($wait -replace 'COND', "[...document.querySelectorAll('#grid-view .key')].some(k => k.textContent.includes('E2E key'))")))
    Add-Result 'Ctrl+C / Ctrl+V on the PC copies a folder with the key inside' ([bool]$copyInside)

    Invoke-Js $browser "t.rclick(t.tab('E2E tab')); t.menu('Delete tab'); return true;" | Out-Null
    $gone = Invoke-Js $browser ($wait -replace 'COND', "!t.tab('E2E tab')")
    $phoneGone = (Wait-Until { -not (Get-Node "tab:$tabId") } 8000) -and -not (Find-Node "tab:$tabId")
    Close-Settings
    Add-Result 'deleting the tab on the PC removes it from the phone' ([bool]($gone -and $phoneGone))
} catch {
    Add-Result 'M9 PC editor check ran' $false $_.Exception.Message
} finally {
    if ($browser) { Stop-Browser $browser }
}
$restored = (& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $layoutCopy)
Add-Result 'layout file is back as it was (tabs/pages/folders)' $restored
if (-not $restored) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }

} while (Retry-Part) }

if (Want 'm11') { Start-Part 'm11'; do {
# ---------- M11: live tiles made in the PC editor (clock, this phone's battery); album art ----------
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$browser = $null
try {
    $browser = Start-Browser (Invoke-RestMethod "$test/editor").url (Join-Path $out 'browser-profile')
    $wait = 'for (let i = 0; i < 60; i++) { if (COND) return true; await new Promise(r => setTimeout(r, 200)); } return false;'
    Invoke-Js $browser @"
for (let i = 0; i < 50 && !document.querySelector('#grid-view .key'); i++) await new Promise(r => setTimeout(r, 200));
if (!document.querySelector('#grid-view .cell.empty'))
  for (const b of [...document.querySelectorAll('#profiles button:not(.add)')]) {
    b.click(); await new Promise(r => setTimeout(r, 500));
    if (document.querySelector('#grid-view .cell.empty')) break;
  }
return true;
"@ | Out-Null
    $phone = Get-Devices | Sort-Object lastSeen | Select-Object -Last 1
    # Adds a tile in the first empty square; returns its key id (from the editor event).
    $addTile = {
        param([string]$label, [string]$action, [string]$fill)
        $since = (Invoke-RestMethod "$test/health").lastEvent
        Invoke-Js $browser ("document.querySelector('#grid-view .cell.empty').click();" +
            "for (let i = 0; i < 60 && !(!document.getElementById('panel').hidden && document.querySelectorAll('#f-action option').length > 5); i++) await new Promise(r => setTimeout(r, 200));" + @"
document.getElementById('f-label').value = '$label';
const a = document.getElementById('f-action'); a.value = '$action'; a.dispatchEvent(new Event('change'));
await new Promise(r => setTimeout(r, 300));
$fill
document.getElementById('save').click();
"@ + ($wait -replace 'COND', "document.getElementById('panel').hidden")) | Out-Null
        $ev = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'editor' -and $_.data.op -eq 'add' -and $_.data.ok } } 5000
        $id = if ($ev) { @($ev)[0].data.keyId }
        if ($id) {
            # The editor may have put it on another tab than the phone shows (the first tab can be full): show that tab
            # on the phone. A tab tap only switches the view.
            $prof = ([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).profiles |
                Where-Object { ($_.pages | ForEach-Object { $_.keys }) -contains $id } | Select-Object -First 1
            $tab = if ($prof) { Get-Node "profile:$($prof.id)" }
            if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null; Start-Sleep -Milliseconds 600 }
        }
        $id
    }
    $undo = { Invoke-Js $browser "document.getElementById('undo').click(); await new Promise(r => setTimeout(r, 800)); return true;" | Out-Null }

    $clock = & $addTile 'E2E clock' 'tile.clock' ''
    $node = $clock -and (Wait-Until { Get-KeyNode $clock | Where-Object { $_.desc -match ' value:\d\d:\d\d' } } 8000)
    Add-Result 'clock tile made on the PC shows the time on the phone' ([bool]$node) $(if ($node) { ($node | Select-Object -First 1).desc })
    Save-Screenshot '11-clock-tile.png'
    & $undo

    $fill = @"
for (let i = 0; i < 25 && !document.querySelector('#opts-phone option'); i++) await new Promise(r => setTimeout(r, 200));
const p = document.querySelector('#f-params input[list=opts-phone]'); p.value = '$($phone.name)'; p.dispatchEvent(new Event('input'));
"@
    $bat = & $addTile 'E2E battery' 'tile.battery' $fill
    $level = [int](((Invoke-Adb shell dumpsys battery) -join "`n") -replace '(?s).*?\blevel: (\d+).*', '$1')
    $node = $bat -and (Wait-Until { Get-KeyNode $bat | Where-Object { $_.desc -match " value:$level%" } } 8000)
    Add-Result "battery tile shows this phone's battery ($level%)" ([bool]$node) $(if ($node) { ($node | Select-Object -First 1).desc })
    Invoke-Adb shell dumpsys battery unplug | Out-Null
    Invoke-Adb shell dumpsys battery set level 9 | Out-Null
    $low = $bat -and (Wait-Until { Get-KeyNode $bat | Where-Object { $_.desc -match ' value:9%' -and $_.desc -match 'look:on' } } 8000)
    Save-Screenshot '11-battery-low.png'
    Invoke-Adb shell dumpsys battery reset | Out-Null
    Add-Result 'battery tile turns red at 9% when not charging' ([bool]$low)
    & $undo

    # Album art: only when something with a cover is playing on the PC and the Play/Pause key is on screen.
    $art = (Invoke-RestMethod "$test/read?key=media.art").value
    $pp = Get-KeyNode 'playpause'
    if ($art -and $pp) {
        # The track can change between the two reads: re-read both until they agree.
        $same = Wait-Until { $a = (Invoke-RestMethod "$test/read?key=media.art").value; $k = Get-KeyNode 'playpause'; $a -and $k -and $k.desc -match " image:$($a.Substring(0, 8))" } 6000
        Add-Result 'Play/Pause key shows the album art' ([bool]$same) (Get-KeyNode 'playpause').desc
    }
} catch {
    Add-Result 'M11 tile check ran' $false $_.Exception.Message
} finally {
    if ($browser) { Stop-Browser $browser }
    Invoke-Adb shell dumpsys battery reset | Out-Null
}
$restored = (& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $layoutCopy)
Add-Result 'layout file is back as it was (tiles)' $restored
if (-not $restored) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }

} while (Retry-Part) }

if (Want 'm12') { Start-Part 'm12'; do {
# ---------- M12: OBS scenes on the phone (Settings -> OBS scenes): add a slot, see it, delete it ----------
$slotsFile = Join-Path $env:APPDATA 'Kopche\obs-slots.json'
$slotsCopy = if (Test-Path $slotsFile) { [IO.File]::ReadAllText($slotsFile) } else { $null }
try {
    $null = Open-Settings
    Add-Result 'Settings shows "OBS scenes"' (Tap-Node 'settings:obs')
    Add-Result 'OBS scenes screen opens with the slots' ([bool](Wait-Until { (Get-Node 'obs-scenes') -and (Get-Node 'slot:starting=') } 6000))
    Save-Screenshot 'm12-obs-scenes.png'
    $null = Tap-In 'obs:add' 'obs-scenes' 700   # "Add slot" sits under the slots: scroll to it
    $name = Wait-Until { Get-Node 'slot-name' } 4000
    Invoke-Adb shell input tap $name.X $name.Y | Out-Null
    Invoke-Adb shell input text 'E2E%sslot' | Out-Null
    Start-Sleep -Milliseconds 400
    $ok = Get-Node 'slot-name:ok'
    Invoke-Adb shell input tap $ok.X $ok.Y | Out-Null
    $saved = Wait-Until { (Test-Path $slotsFile) -and ([IO.File]::ReadAllText($slotsFile) -match '"E2E slot"') } 6000
    Add-Result 'a slot added on the phone is saved on the PC' ([bool]$saved)
    $id = if ($saved) { (Get-Content $slotsFile -Raw -Encoding UTF8 | ConvertFrom-Json).slots | Where-Object { $_.name -eq 'E2E slot' } | ForEach-Object { $_.id } | Select-Object -First 1 }
    if ($id) {
        # The list scrolls (a phone in landscape shows 2 slots): Tap-In swipes it until the button shows. 2nd tap confirms.
        $null = Tap-In "slot:$($id):delete" 'obs-scenes' 700
        $null = Tap-In "slot:$($id):delete" 'obs-scenes' 700
        Add-Result 'the slot is deleted from the phone' ([bool](Wait-Until { -not ([IO.File]::ReadAllText($slotsFile) -match '"E2E slot"') } 6000))
    }
} catch {
    Add-Result 'M12 OBS scenes check ran' $false $_.Exception.Message
} finally {
    if (Get-Node 'obs-scenes') { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 500 }
    # Whatever happened on the phone: a test slot left over is deleted through the PC editor.
    if ((Test-Path $slotsFile) -and ([IO.File]::ReadAllText($slotsFile) -match 'E2E slot')) {
        $u = (Invoke-RestMethod "$test/editor").url; $base = $u.Substring(0, $u.IndexOf('/edit#')); $secret = $u.Substring($u.IndexOf('#') + 1)
        foreach ($s in ((Get-Content $slotsFile -Raw -Encoding UTF8 | ConvertFrom-Json).slots | Where-Object { $_.name -eq 'E2E slot' })) {
            $body = @{ type = 'editor'; v = 1; id = 'e2e-clean'; op = 'section-change'; source = 'obs.scenes'; change = @{ action = 'delete'; slot = $s.id } } | ConvertTo-Json -Compress
            Invoke-RestMethod "$base/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $secret } -ContentType 'application/json' -Body $body | Out-Null
        }
    }
}
Add-Result 'no E2E slot left behind' (-not (Test-Path $slotsFile) -or -not ([IO.File]::ReadAllText($slotsFile) -match 'E2E slot'))

# ---------- M12b: scene keys you own (tick / untick a scene on the phone) ----------
$layoutBefore = [IO.File]::ReadAllText($layoutFile)
try {
    $sec = Invoke-RestMethod "$test/read?key=obs.connected"
    $scenesNow = if ($sec.value -eq $true) { (Get-Content (Join-Path $env:APPDATA 'Kopche\obs-scenes.json') -Raw -Encoding UTF8 | ConvertFrom-Json) } else { @() }
    $stream = ((Get-Content $layoutFile -Raw -Encoding UTF8 | ConvertFrom-Json).profiles | Where-Object { $_.pages[0].keys -match '^obs-scene-' } | Select-Object -First 1)
    $sceneKey = if ($stream) { @($stream.pages[0].keys | Where-Object { $_ -match '^obs-scene-' })[-1] } else { $null }
    $scene = if ($sceneKey) { (Get-Content $layoutFile -Raw -Encoding UTF8 | ConvertFrom-Json).keys.$sceneKey.label } else { $null }
    if (-not $scene -or $scenesNow.Count -eq 0) { Add-Result 'M12b scene ticks (needs OBS open and a scene key)' $true 'skipped' }
    else {
        $firstTab = ((Get-Content $layoutFile -Raw -Encoding UTF8 | ConvertFrom-Json).profiles[0].id)
        $tab = Get-Node "profile:$($stream.id)"; Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null; Start-Sleep -Milliseconds 800
        $null = Open-Settings
        $null = Tap-Node 'settings:obs'
        $null = Wait-Until { Get-Node 'obs-scenes' } 5000
        $null = Wait-Until { Get-Node 'obs:add' } 6000   # the list has loaded
        $ticked = Tap-In "scene-key:$scene=true" 'obs-scenes' 900   # tap = untick
        Save-Screenshot 'm12b-scene-ticks.png'
        Add-Result 'a scene with a key shows ticked' $ticked ("looked for scene-key:$scene=true; seen: " + ((Get-UiNodes | Where-Object { $_.'content-desc' -like 'scene-key:*' } | ForEach-Object { $_.'content-desc' }) -join ', '))
        Add-Result 'untick removes the scene key from the layout' ([bool](Wait-Until { -not ([IO.File]::ReadAllText($layoutFile).Contains("`"$sceneKey`"")) } 6000))
        Add-Result 'tick puts it back (same key)' (Tap-In "scene-key:$scene=false" 'obs-scenes' 900)
        Add-Result 'the key is on the open tab again' ([bool](Wait-Until { (Get-KeyNode $sceneKey) -or ([IO.File]::ReadAllText($layoutFile).Contains("`"$sceneKey`"")) } 6000))
    }
} catch {
    Add-Result 'M12b scene tick check ran' $false $_.Exception.Message
} finally {
    if (Get-Node 'obs-scenes') { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 500 }
    [IO.File]::WriteAllText($layoutFile, $layoutBefore)   # the key goes back to its old square
    if ($firstTab) { Start-Sleep -Milliseconds 1500; $t = Get-Node "profile:$firstTab"; if ($t) { Invoke-Adb shell input tap $t.X $t.Y | Out-Null } }   # leave the phone on the first tab
}
Start-Sleep -Milliseconds 1500
Add-Result 'layout file is back as it was (scene ticks)' ([IO.File]::ReadAllText($layoutFile) -eq $layoutBefore)

} while (Retry-Part) }

if (Want 'backup') { Start-Part 'backup'; do {
# ---------- Backups: export, change a key, import -> the phone shows the old key; undo the import; restore a point while
#            the phone is in edit mode -> it leaves edit mode and says so; Settings -> Save restore point ----------
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$exportFile = Join-Path $out 'e2e-export.zip'
$pointsBefore = @((Invoke-RestMethod "$test/backups").points | ForEach-Object { $_.id })
function Edit-Pc([hashtable]$fields) {
    $u = (Invoke-RestMethod "$test/editor").url; $base = $u.Substring(0, $u.IndexOf('/edit')); $secret = $u.Substring($u.IndexOf('#') + 1)
    $body = (@{ type = 'editor'; v = 1; id = 'e2e-bk' } + $fields) | ConvertTo-Json -Compress -Depth 6
    Invoke-RestMethod "$base/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $secret } -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
}
function Wait-Text([string]$text, [int]$ms = 8000) { Wait-Until { Get-UiNodes | Where-Object { $_.text -eq $text } | Select-Object -First 1 } $ms 400 }
try {
    $mic = Edit-Pc @{ op = 'update'; keyId = 'mic'; key = @{ label = 'E2E Before' } }
    Add-Result 'backup: the key gets a test name' ([bool]($mic.ok -and (Wait-Text 'E2E Before')))
    Invoke-RestMethod "$test/backups/export?path=$([uri]::EscapeDataString($exportFile))&points=false" -Method Post | Out-Null
    $zipText = if (Test-Path $exportFile) { Add-Type -AssemblyName System.IO.Compression.FileSystem; $z = [IO.Compression.ZipFile]::OpenRead($exportFile); try { ($z.Entries | ForEach-Object { $_.FullName }) -join ',' } finally { $z.Dispose() } }
    Add-Result 'backup: Export writes a zip with the keys and no paired phones' ([bool]($zipText -match 'settings/layouts/default.json' -and $zipText -notmatch 'devices.json')) $zipText
    [void](Edit-Pc @{ op = 'update'; keyId = 'mic'; key = @{ label = 'E2E After' } })
    Add-Result 'backup: the key is changed after the export' ([bool](Wait-Text 'E2E After'))
    Invoke-Adb logcat -c
    $imp = Invoke-RestMethod "$test/backups/import?path=$([uri]::EscapeDataString($exportFile))" -Method Post
    Add-Result 'backup: Import -> the phone shows the old key again' ([bool]($imp.ok -and (Wait-Text 'E2E Before'))) $imp.message
    Add-Result 'backup: the phone is told "Settings were restored"' ([bool](Wait-Until { (Get-Logcat) -match 'NOTICE code=settings-restored' } 5000))
    Save-Screenshot 'backup-imported.png'
    $undo = Invoke-RestMethod "$test/backups/restore?id=$($imp.undo)" -Method Post
    Add-Result 'backup: undo the import ("Before import" point) -> the changed key is back' ([bool]($undo.ok -and (Wait-Text 'E2E After')))
    # Restore while the phone is in edit mode: it leaves edit mode cleanly.
    [void](Open-Settings)
    $editing = (Tap-Node 'settings:edit') -and (Wait-Until { Get-Node 'edit:banner' } 5000)
    Invoke-Adb logcat -c
    $back = Invoke-RestMethod "$test/backups/restore?id=$($undo.undo)" -Method Post   # the point made before the undo = "E2E Before"
    $left = Wait-Until { -not (Get-Node 'edit:banner') } 6000
    Add-Result 'backup: a restore during phone edit mode -> edit mode closes, the new keys show' ([bool]($editing -and $back.ok -and $left -and (Wait-Text 'E2E Before')))
    # Settings -> Save restore point (name typed on the phone).
    [void](Open-Settings)
    $dlg = (Tap-Node 'settings:restore-point') -and (Wait-Until { Get-Node 'restore-point:name' } 4000)
    if ($dlg) {
        $n = Get-Node 'restore-point:name'; Invoke-Adb shell input tap $n.X $n.Y | Out-Null
        Invoke-Adb shell input text 'E2E%spoint' | Out-Null; Start-Sleep -Milliseconds 400
        Save-Screenshot 'backup-save-point.png'
        Invoke-Adb shell input keyevent 66 | Out-Null   # the keyboard's Done (Enter) saves
    }
    $saved = Wait-Until { (Invoke-RestMethod "$test/backups").points | Where-Object { $_.label -eq 'E2E point' } } 6000
    Add-Result 'backup: "Save restore point" on the phone saves a named point on the PC' ([bool]$saved)
} catch {
    Add-Result 'backup check ran' $false $_.Exception.Message
} finally {
    if (Get-Node 'edit:done') { $d = Get-Node 'edit:done'; Invoke-Adb shell input tap $d.X $d.Y | Out-Null }
    [IO.File]::WriteAllText($layoutFile, $layoutCopy)
    Start-Sleep -Milliseconds 3000
    # The test's own points go; the person's stay.
    foreach ($p in @((Invoke-RestMethod "$test/backups").points)) { if ($pointsBefore -notcontains $p.id) { Invoke-RestMethod "$test/backups/delete?id=$($p.id)" -Method Post | Out-Null } }
    Remove-Item $exportFile -ErrorAction SilentlyContinue
}
Add-Result 'backup: layout file is back as it was' ([IO.File]::ReadAllText($layoutFile) -eq $layoutCopy)
} while (Retry-Part) }

if (Want 'private') { Start-Part 'private'; do {
# ---------- M16 Private from stream, with the real OBS: a test scene collection ("Kopche test", tools\obs-test.mjs);
#            4 keys on the Work tab become Private chat / Work call / Hold to mute / What the stream hears; tap, hold,
#            read OBS after each; grey + "!" without a source; the reminder pulse after 1 minute. Everything put back. ----------
$obsTool = Join-Path $PSScriptRoot 'obs-test.mjs'
function Get-Obs { node $obsTool state | ConvertFrom-Json }
function Invoke-PcEditor([hashtable]$fields) {
    $u = (Invoke-RestMethod "$test/editor").url; $base = $u.Substring(0, $u.IndexOf('/edit')); $secret = $u.Substring($u.IndexOf('#') + 1)
    $body = (@{ type = 'editor'; v = 1; id = 'e2e-pv' } + $fields) | ConvertTo-Json -Compress -Depth 6
    Invoke-RestMethod "$base/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $secret } -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
}
function Set-SourceSlot([string]$slot, $source) { Invoke-PcEditor @{ op = 'section-change'; source = 'obs.sources'; change = @{ action = 'set'; slot = $slot; source = $source } } | Out-Null }
$pvLayout = [IO.File]::ReadAllText($layoutFile)
$obsRunning = [bool](Get-Process obs64 -ErrorAction SilentlyContinue)
if (-not $obsRunning) { Add-Result 'private (needs OBS running)' $true 'skipped: OBS is not running' }
else {
$srcBefore = $null; $brbBefore = $null; $pvSwapped = $null
try {
    $setup = node $obsTool setup | ConvertFrom-Json
    Add-Result 'private: OBS test scene collection ready' ([bool]$setup.collection) "before: $($setup.before)"
    Add-Result 'private: Kopche sees OBS' ([bool](Wait-Until { (Invoke-RestMethod "$test/read?key=obs.connected").value -eq $true } 15000))
    $srcBefore = (Invoke-PcEditor @{ op = 'section'; source = 'obs.sources' }).data
    $brbBefore = ((Invoke-PcEditor @{ op = 'section'; source = 'obs.scenes' }).data.slots | Where-Object { $_.id -eq 'brb' }).scene
    Wait-Until { (Invoke-PcEditor @{ op = 'section'; source = 'obs.sources' }).data.sources | Where-Object { $_.name -eq 'Test mic' } } 8000 | Out-Null
    foreach ($p in @(@('mic', 'Test mic'), @('discord', 'Test Discord'), @('game', 'Test game'), @('camera', 'Test camera'), @('overlay', 'Private sign'))) { Set-SourceSlot $p[0] $p[1] }
    Invoke-PcEditor @{ op = 'section-change'; source = 'obs.scenes'; change = @{ action = 'set'; slot = 'brb'; scene = 'BRB' } } | Out-Null
    $src = (Invoke-PcEditor @{ op = 'section'; source = 'obs.sources' }).data.slots
    $slotsOk = (($src | Where-Object { $_.id -eq 'mic' }).source -eq 'Test mic') -and (($src | Where-Object { $_.id -eq 'overlay' }).source -eq 'Private sign')
    Add-Result 'private: source slots chosen (PC editor)' $slotsOk
    if (-not $slotsOk) { throw 'source slots not set: nothing is tapped' }

    # A test tab with the four keys, made in the PC editor (the layout file is put back at the end).
    $pv = (Invoke-PcEditor @{ op = 'profile-add'; name = 'E2E private'; icon = 'visibility_off' }).data.profileId
    Invoke-PcEditor @{ op = 'profile-update'; profileId = $pv; index = 0 } | Out-Null   # first tab: on screen
    $actions = @(@{ do = 'obs.private.chat'; remind = 1 }, @{ do = 'obs.private.call' }, @{ do = 'obs.private.hold' }, @{ do = 'obs.stream.hears' })
    $names = @('E2E chat', 'E2E call', 'E2E hold', 'E2E hears')
    $ids = @()
    for ($i = 0; $i -lt 4; $i++) {
        $r = Invoke-PcEditor @{ op = 'add'; profileId = $pv; pageId = 'p1'; key = @{ label = $names[$i]; action = $actions[$i] } }
        if (-not $r.ok) { throw "add key: $($r.error.message)" }
        $ids += $r.data.keyId
    }
    $tab = Wait-Until { Get-Node "profile:$pv" } 8000
    if (-not $tab) {
        # This phone has its own tab choice (max 3, set by an earlier part): swap the last shown tab for the test tab
        # in Settings (not a deck key), and swap it back at the end.
        $shownNow = (Get-Events 0 | Where-Object { $_.kind -eq 'device-settings' -and $_.data.profilesShown } | Select-Object -Last 1).data.profilesShown
        Open-Settings | Out-Null
        if ($shownNow -and @($shownNow -split ',').Count -ge 3) { $pvSwapped = @($shownNow -split ',')[-1]; Tap-Node "tab:$pvSwapped" | Out-Null; Start-Sleep -Milliseconds 500 }
        Tap-Node "tab:$pv" | Out-Null
        Close-Settings
        $tab = Wait-Until { Get-Node "profile:$pv" } 8000
    }
    if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null }
    $chat = $ids[0]; $call = $ids[1]; $hold = $ids[2]; $hears = $ids[3]
    $keysOk = [bool](Wait-Until { (Get-KeyNode $chat) -and (Get-KeyNode $hears) } 8000)
    Add-Result 'private: the four keys are on the phone' $keysOk
    if (-not $keysOk) { throw 'test keys not on the phone: nothing is tapped' }
    $tile = Wait-Until { $n = Get-KeyNode $hears; if ($n -and $n.Desc -match 'chips:(\S+)') { $Matches[1] } } 8000
    Add-Result 'private: tile shows what the stream hears (all on)' ($tile -eq 'mic:1,sports_esports:1,headset_mic:1,videocam:1') $tile
    Save-Screenshot 'private-keys.png'

    # Private chat
    $k = Get-KeyNode $chat; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $on = Wait-Until { $o = Get-Obs; if ($o.muted.'Test mic' -and $o.muted.'Test Discord' -and $o.items.Main.'Private sign') { $o } } 8000
    Add-Result 'private chat: OBS mutes mic + Discord and shows the sign' ([bool]$on)
    Add-Result 'private chat: key is on (amber), tile crosses out mic + Discord' ([bool](Wait-Until { (Get-KeyNode $chat).Desc -match 'look:on' -and (Get-KeyNode $hears).Desc -match 'chips:mic:0,sports_esports:1,headset_mic:0' } 6000))
    Save-Screenshot 'private-chat-on.png'
    $pulse = Wait-Until { (Get-KeyNode $chat).Desc -match 'pulse:true' } 90000 3000
    Add-Result 'private chat: reminder pulse after 1 minute' ([bool]$pulse)
    $k = Get-KeyNode $chat; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $off = Wait-Until { $o = Get-Obs; if (-not $o.muted.'Test mic' -and -not $o.muted.'Test Discord' -and -not $o.items.Main.'Private sign') { $o } } 8000
    Add-Result 'private chat: second tap puts everything back' ([bool]$off)

    # Work call
    $k = Get-KeyNode $call; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $on = Wait-Until { $o = Get-Obs; if ($o.scene -eq 'BRB' -and $o.muted.'Test mic' -and -not $o.items.BRB.'Test camera' -and -not $o.items.Main.'Test camera') { $o } } 8000
    Add-Result 'work call: BRB scene, mic muted, camera hidden in OBS' ([bool]$on)
    $k = Get-KeyNode $call; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $off = Wait-Until { $o = Get-Obs; if ($o.scene -eq 'Main' -and -not $o.muted.'Test mic' -and $o.items.Main.'Test camera' -and $o.items.BRB.'Test camera') { $o } } 8000
    Add-Result 'work call: second tap -> back on Main, mic and camera back' ([bool]$off)

    # Hold to mute: a 4-second press (adb swipe on one spot), OBS read while it is held and after.
    $k = Get-KeyNode $hold
    $p = Start-Process -FilePath $adb -ArgumentList @('-s', $Serial, 'shell', 'input', 'swipe', $k.X, $k.Y, $k.X, $k.Y, '4000') -NoNewWindow -PassThru
    $held = Wait-Until { (Get-Obs).muted.'Test mic' } 3500 300
    $p.WaitForExit(8000) | Out-Null
    $after = Wait-Until { -not (Get-Obs).muted.'Test mic' } 4000 300
    Add-Result 'hold to mute: mic muted in OBS while held, back when let go' ([bool]$held -and [bool]$after) "held=$([bool]$held) after=$([bool]$after)"

    # Muted in OBS by hand -> the tile follows (read from OBS).
    node $obsTool set SetInputMute "{'inputName':'Test game','inputMuted':true}" | Out-Null
    Add-Result 'tile: game muted in OBS -> crossed out' ([bool](Wait-Until { (Get-KeyNode $hears).Desc -match 'sports_esports:0' } 6000))
    node $obsTool set SetInputMute "{'inputName':'Test game','inputMuted':false}" | Out-Null

    # No mic source chosen -> grey with "!"; a tap says why.
    Set-SourceSlot 'mic' $null
    Add-Result 'no mic source: Private chat grey with "!"' ([bool](Wait-Until { (Get-KeyNode $chat).Desc -match 'look:unavailable' } 6000))
    Save-Screenshot 'private-no-source.png'
    Set-SourceSlot 'mic' 'Test mic'
    Add-Result 'mic source back: key normal again' ([bool](Wait-Until { (Get-KeyNode $chat).Desc -match 'look:off' } 6000))
} catch {
    Add-Result 'private check ran' $false $_.Exception.Message
} finally {
    [IO.File]::WriteAllText($layoutFile, $pvLayout)
    Start-Sleep -Milliseconds 2000
    $r = node $obsTool restore | ConvertFrom-Json
    Wait-Until { (Invoke-PcEditor @{ op = 'section'; source = 'obs.sources' }).data.sources | Where-Object { $_.name -notlike 'Test *' } } 10000 | Out-Null
    if ($srcBefore) { foreach ($s in $srcBefore.slots) { try { Set-SourceSlot $s.id $s.source } catch { } } }
    try { Invoke-PcEditor @{ op = 'section-change'; source = 'obs.scenes'; change = @{ action = 'set'; slot = 'brb'; scene = $brbBefore } } | Out-Null } catch { }
    Add-Result 'private: OBS is back on its own scene collection' ([bool]$r.restored) $r.restored
    if ($pvSwapped) { Open-Settings | Out-Null; Tap-Node "tab:$pvSwapped" | Out-Null; Close-Settings }
}
Add-Result 'private: layout file is back as it was' ([IO.File]::ReadAllText($layoutFile) -eq $pvLayout)
}
} while (Retry-Part) }

if (Want 'stream') { Start-Part 'stream'; do {
# ---------- M30 stream keys, with the real OBS (test scene collection) and the real Windows camera switch:
#            Talk (mic in OBS + the "games" group in Windows), Camera on stream (every scene), Camera for all apps
#            (Windows Settings switch: really off, then on again; no Settings window left open). Everything put back. ----------
$obsTool = Join-Path $PSScriptRoot 'obs-test.mjs'
function Get-Obs { node $obsTool state | ConvertFrom-Json }
function Invoke-PcEditor([hashtable]$fields) {
    $u = (Invoke-RestMethod "$test/editor").url; $base = $u.Substring(0, $u.IndexOf('/edit')); $secret = $u.Substring($u.IndexOf('#') + 1)
    $body = (@{ type = 'editor'; v = 1; id = 'e2e-st' } + $fields) | ConvertTo-Json -Compress -Depth 6
    Invoke-RestMethod "$base/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $secret } -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
}
function Set-SourceSlot([string]$slot, $source) { Invoke-PcEditor @{ op = 'section-change'; source = 'obs.sources'; change = @{ action = 'set'; slot = $slot; source = $source } } | Out-Null }
function Read-State([string]$expr) { (Invoke-RestMethod "$test/read?key=$([uri]::EscapeDataString($expr))").value }
function Get-CameraReg { (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam' -Name Value).Value }
function Get-SettingsWindows {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $pids = @(Get-Process SystemSettings -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $n = 0
    foreach ($f in [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ClassNameProperty, 'ApplicationFrameWindow')))) {
        $core = $f.FindFirst('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ClassNameProperty, 'Windows.UI.Core.CoreWindow')))
        if ($core -and $pids -contains $core.Current.ProcessId) { $n++ }
    }
    $n
}
$stLayout = [IO.File]::ReadAllText($layoutFile)
if (-not (Get-Process obs64 -ErrorAction SilentlyContinue)) { Add-Result 'stream (needs OBS running)' $true 'skipped: OBS is not running' }
else {
$srcBefore = $null; $stSwapped = $null
try {
    $setup = node $obsTool setup | ConvertFrom-Json
    Add-Result 'stream: OBS test scene collection ready' ([bool]$setup.collection) "before: $($setup.before)"
    Add-Result 'stream: Kopche sees OBS' ([bool](Wait-Until { (Invoke-RestMethod "$test/read?key=obs.connected").value -eq $true } 15000))
    $srcBefore = (Invoke-PcEditor @{ op = 'section'; source = 'obs.sources' }).data
    Wait-Until { (Invoke-PcEditor @{ op = 'section'; source = 'obs.sources' }).data.sources | Where-Object { $_.name -eq 'Test mic' } } 8000 | Out-Null
    foreach ($p in @(@('mic', 'Test mic'), @('camera', 'Test camera'))) { Set-SourceSlot $p[0] $p[1] }

    $st = (Invoke-PcEditor @{ op = 'profile-add'; name = 'E2E stream'; icon = 'videocam' }).data.profileId
    Invoke-PcEditor @{ op = 'profile-update'; profileId = $st; index = 0 } | Out-Null
    $actions = @(@{ do = 'obs.private.talk' }, @{ do = 'obs.camera' }, @{ do = 'system.camera' })
    $names = @('E2E talk', 'E2E cam stream', 'E2E cam all')
    $ids = @()
    for ($i = 0; $i -lt 3; $i++) {
        $r = Invoke-PcEditor @{ op = 'add'; profileId = $st; pageId = 'p1'; key = @{ label = $names[$i]; action = $actions[$i] } }
        if (-not $r.ok) { throw "add key: $($r.error.message)" }
        $ids += $r.data.keyId
    }
    $tab = Wait-Until { Get-Node "profile:$st" } 8000
    if (-not $tab) {
        $shownNow = (Get-Events 0 | Where-Object { $_.kind -eq 'device-settings' -and $_.data.profilesShown } | Select-Object -Last 1).data.profilesShown
        Open-Settings | Out-Null
        if ($shownNow -and @($shownNow -split ',').Count -ge 3) { $stSwapped = @($shownNow -split ',')[-1]; Tap-Node "tab:$stSwapped" | Out-Null; Start-Sleep -Milliseconds 500 }
        Tap-Node "tab:$st" | Out-Null
        Close-Settings
        $tab = Wait-Until { Get-Node "profile:$st" } 8000
    }
    if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null }
    $talk = $ids[0]; $camStream = $ids[1]; $camAll = $ids[2]
    $keysOk = [bool](Wait-Until { (Get-KeyNode $talk) -and (Get-KeyNode $camAll) } 8000)
    Add-Result 'stream: the three keys are on the phone' $keysOk
    if (-not $keysOk) { throw 'test keys not on the phone: nothing is tapped' }

    # Talk: mic muted in OBS, the games group muted in Windows (sticky), then all back.
    $groupBefore = Read-State "audio.group.muted('games')"
    $k = Get-KeyNode $talk; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $on = Wait-Until { (Get-Obs).muted.'Test mic' -and (Read-State "audio.group.muted('games')") -eq $true } 8000
    Add-Result 'talk: OBS mic muted + games muted in Windows' ([bool]$on)
    Add-Result 'talk: key is on' ([bool](Wait-Until { (Get-KeyNode $talk).Desc -match 'look:on' } 6000))
    Save-Screenshot 'stream-talk-on.png'
    $k = Get-KeyNode $talk; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $off = Wait-Until { -not (Get-Obs).muted.'Test mic' -and (Read-State "audio.group.muted('games')") -eq $groupBefore } 8000
    Add-Result 'talk: second tap puts mic and games back' ([bool]$off)

    # Camera on stream: Test camera is in Main and BRB (both shown after setup).
    $k = Get-KeyNode $camStream
    Add-Result 'camera on stream: key on while the camera is shown' ([bool](Wait-Until { (Get-KeyNode $camStream).Desc -match 'look:on' } 6000))
    Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $hidden = Wait-Until { $o = Get-Obs; -not $o.items.Main.'Test camera' -and -not $o.items.BRB.'Test camera' } 8000
    Add-Result 'camera on stream: hidden in every scene' ([bool]$hidden)
    Add-Result 'camera on stream: key off' ([bool](Wait-Until { (Get-KeyNode $camStream).Desc -match 'look:off' } 6000))
    $k = Get-KeyNode $camStream; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $shown = Wait-Until { $o = Get-Obs; $o.items.Main.'Test camera' -and $o.items.BRB.'Test camera' } 8000
    Add-Result 'camera on stream: second tap shows it in every scene' ([bool]$shown)

    # Camera for all apps: the real Windows switch.
    Add-Result 'camera for all apps: on before the test' ((Get-CameraReg) -eq 'Allow') (Get-CameraReg)
    $k = Get-KeyNode $camAll; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $denied = Wait-Until { (Get-CameraReg) -eq 'Deny' -and (Read-State 'system.camera') -eq $false } 10000
    Add-Result 'camera for all apps: Windows switch off' ([bool]$denied)
    Add-Result 'camera for all apps: key off, no Settings window left' ([bool](Wait-Until { (Get-KeyNode $camAll).Desc -match 'look:off' } 6000) -and (Get-SettingsWindows) -eq 0)
    Save-Screenshot 'stream-camera-off.png'
    $k = Get-KeyNode $camAll; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    $allowed = Wait-Until { (Get-CameraReg) -eq 'Allow' -and (Read-State 'system.camera') -eq $true } 10000
    Add-Result 'camera for all apps: second tap turns it back on' ([bool]$allowed)
    Add-Result 'camera for all apps: no Settings window left' ((Get-SettingsWindows) -eq 0)
} catch {
    Add-Result 'stream check ran' $false $_.Exception.Message
} finally {
    if ((Get-CameraReg) -ne 'Allow') {
        # Never leave the camera off: press the switch back (the same way Kopche does), via the key if it still works.
        try { $k = Get-KeyNode $camAll; if ($k) { Invoke-Adb shell input tap $k.X $k.Y | Out-Null; Wait-Until { (Get-CameraReg) -eq 'Allow' } 10000 | Out-Null } } catch { }
        Add-Result 'stream: camera switch is on again' ((Get-CameraReg) -eq 'Allow') (Get-CameraReg)
    }
    [IO.File]::WriteAllText($layoutFile, $stLayout)
    Start-Sleep -Milliseconds 2000
    $r = node $obsTool restore | ConvertFrom-Json
    Wait-Until { (Invoke-PcEditor @{ op = 'section'; source = 'obs.sources' }).data.sources | Where-Object { $_.name -notlike 'Test *' } } 10000 | Out-Null
    if ($srcBefore) { foreach ($s in $srcBefore.slots) { try { Set-SourceSlot $s.id $s.source } catch { } } }
    Add-Result 'stream: OBS is back on its own scene collection' ([bool]$r.restored) $r.restored
    if ($stSwapped) { Open-Settings | Out-Null; Tap-Node "tab:$stSwapped" | Out-Null; Close-Settings }
}
}
} while (Retry-Part) }

if (Want 'tabapps') { Start-Part 'tabapps'; do {
# ---------- M34 Which app opens which tab: a newly paired phone does not follow programs (Off); the PC editor's tab
#            menu "Opens when…" adds a running stand-in program (Windows' Character Map) to the second tab; with the
#            phone on "Switch and stay", bringing it to the front opens that tab on the phone; Undo takes it back. ----------
$fgTool = Join-Path $PSScriptRoot 'foreground.ps1'
$taLayout = [IO.File]::ReadAllText($layoutFile)
$taProf = @(($taLayout | ConvertFrom-Json).profiles)[1]
$browser = $null; $game = $null; $modeWas = $null
$other = $null
try {
    Open-Settings | Out-Null
    $n = Find-Node 'auto-profile:'
    $modeWas = if ($n) { $n.Desc -replace 'auto-profile:', '' }
    if ($true) {
        Add-Result 'tabapps: a newly paired phone does not follow programs (Off)' ($modeWas -eq 'off') "mode=$modeWas"
    }
    $stay = (Tap-Node 'auto-mode:stay') -and [bool](Wait-Until { Get-Node 'auto-profile:stay' } 5000)
    Close-Settings

    $game = Start-Process charmap.exe -PassThru
    [void](Wait-Until { (Get-Process -Id $game.Id -ErrorAction SilentlyContinue).MainWindowHandle -ne 0 } 8000)
    $browser = Start-Browser ((Invoke-RestMethod "$test/editor").url) (Join-Path $out 'browser-profile')
    $wait = 'for (let i = 0; i < 60; i++) { if (COND) return true; await new Promise(r => setTimeout(r, 200)); } return false;'
    [void](Invoke-Js $browser ($wait -replace 'COND', "document.querySelectorAll('#profiles button:not(.add)').length > 1"))
    $open = Invoke-Js $browser (@"
const b = document.querySelectorAll('#profiles button:not(.add)')[1], r = b.getBoundingClientRect();
b.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.x + 5, clientY: r.y + 5 }));
document.getElementById('tab-apps-item').click();
"@ + ($wait -replace 'COND', "document.getElementById('tab-apps').open && document.querySelector('#tab-apps .run[data-app=`"charmap.exe`" i]')"))
    Add-Result 'tabapps: tab menu "Opens when…" lists the program running now' ([bool]$open) $taProf.id
    Invoke-Js $browser "document.querySelector('#tab-apps .run[data-app=`"charmap.exe`" i]').click(); return true;" | Out-Null
    Save-BrowserShot $browser (Join-Path $out '34-tab-apps.png')
    Invoke-Js $browser ("document.getElementById('tab-apps-save').click();" + ($wait -replace 'COND', "!document.getElementById('tab-apps').open")) | Out-Null
    $saved = Wait-Until { $p = @(([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).profiles)[1]; if (@($p.autoSwitch.processes) -contains 'charmap.exe') { $p } } 5000
    Add-Result 'tabapps: Save writes the program to the tab' ([bool]$saved)

    # Start from the first tab, then bring the stand-in program to the front.
    $first = @(($taLayout | ConvertFrom-Json).profiles)[0].id
    $t = Get-Node "profile:$first"; if ($t) { Invoke-Adb shell input tap $t.X $t.Y | Out-Null; Start-Sleep -Milliseconds 600 }
    # A real other window takes the front first (a blank test window; shown twice because the first show of a hidden
    # PowerShell's window stays hidden; found with a real null class: PowerShell would pass $null as ""): minimizing hands the front to the taskbar, which
    # Windows does not announce, so the PC would still see the stand-in in front and its return would be no change.
    if (-not ('K.Front' -as [type])) { Add-Type -Namespace K -Name Front -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);' }
    $frontPid = { $p = 0; [void][K.Front]::GetWindowThreadProcessId([K.Front]::GetForegroundWindow(), [ref]$p); $p }
    $other = Start-Process powershell -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile', '-Command', "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object Windows.Forms.Form; `$f.Text = 'Kopche e2e'; `$f.Show(); `$f.Visible = `$false; `$f.Visible = `$true; [Windows.Forms.Application]::Run(`$f)"
    $otherWin = Wait-Until { $h = [K.Front]::FindWindow([NullString]::Value, 'Kopche e2e'); if ($h -ne [IntPtr]::Zero) { $h } } 15000
    $left = $false
    for ($i = 0; $i -lt 3 -and -not $left; $i++) {
        [K.Front]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [K.Front]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
        [void][K.Front]::SetForegroundWindow([IntPtr]$otherWin)
        $left = [bool](Wait-Until { (& $frontPid) -eq $other.Id } 3000)
    }
    Start-Sleep -Milliseconds 800
    $since = (Invoke-RestMethod "$test/health").lastEvent
    $front = & powershell -NoProfile -File $fgTool -Process charmap
    $ev = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'auto-profile' -and $_.data.profileId -eq $taProf.id -and @($_.data.devices).Count -gt 0 } | Select-Object -Last 1 } 6000
    $evAll = @(Get-Events $since | Where-Object { $_.kind -eq 'auto-profile' } | ForEach-Object { "$($_.data.process)->$($_.data.profileId)/$(@($_.data.devices).Count)" }) -join ' '
    Save-Screenshot '34-tab-opened.png'
    Add-Result 'tabapps: the program in front opens that tab on the phone' ([bool]($stay -and $ev)) "stay=$stay left=$left front=$front events: $evAll"

    Invoke-Js $browser ("document.getElementById('undo').click();" + ($wait -replace 'COND', "true")) | Out-Null
    $undone = Wait-Until { $p = @(([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).profiles)[1]; if (@($p.autoSwitch.processes) -notcontains 'charmap.exe') { $true } } 5000
    Add-Result 'tabapps: Undo takes the program off the tab' ([bool]$undone)
} catch {
    Add-Result 'tabapps check ran' $false $_.Exception.Message
} finally {
    if ($browser) { Stop-Browser $browser }
    if ($game) { Stop-Process -Id $game.Id -Force -ErrorAction SilentlyContinue }
    if ($other) { Stop-Process -Id $other.Id -Force -ErrorAction SilentlyContinue }
    if ($modeWas) { Open-Settings | Out-Null; Tap-Node "auto-mode:$modeWas" | Out-Null; Close-Settings }
}
$restored = (& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $taLayout)
Add-Result 'layout file is back as it was (tabapps)' $restored
if (-not $restored) { [IO.File]::WriteAllText($layoutFile, $taLayout) }
} while (Retry-Part) }

if (Want 'gameptt') { Start-Part 'gameptt'; do {
# ---------- M32 Game push-to-talk: a stand-in "game" (Windows' Character Map, where Pause does nothing) in an e2e app
#            group. The key is held (Windows' own key state) only while that window is in front: paused (amber) while
#            another window is in front, on (green) with the game, let go on Alt+Tab, held again on return, off = up. ----------
function Invoke-PcEditor([hashtable]$fields) {
    $u = (Invoke-RestMethod "$test/editor").url; $base = $u.Substring(0, $u.IndexOf('/edit')); $secret = $u.Substring($u.IndexOf('#') + 1)
    $body = (@{ type = 'editor'; v = 1; id = 'e2e-gp' } + $fields) | ConvertTo-Json -Compress -Depth 6
    Invoke-RestMethod "$base/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $secret } -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
}
function Read-State([string]$expr) { (Invoke-RestMethod "$test/read?key=$([uri]::EscapeDataString($expr))").value }
if (-not ('K.Keys' -as [type])) { Add-Type -Namespace K -Name Keys -MemberDefinition '[DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk); [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);' }
function Test-PauseDown { ([K.Keys]::GetAsyncKeyState(0x13) -band 0x8000) -ne 0 }
function Get-FrontName { $p = 0; [void][K.Keys]::GetWindowThreadProcessId([K.Keys]::GetForegroundWindow(), [ref]$p); try { (Get-Process -Id $p).ProcessName } catch { '' } }
# A minimized window can stay "in front" for Windows when nothing else takes over: check Windows itself agrees.
function Hide-Game { & powershell -NoProfile -File $fgTool -Process charmap -Minimize | Out-Null; [bool](Wait-Until { (Get-FrontName) -ne 'charmap' } 4000) }
function Show-Game { & powershell -NoProfile -File $fgTool -Process charmap | Out-Null; [bool](Wait-Until { (Get-FrontName) -eq 'charmap' } 4000) }
$fgTool = Join-Path $PSScriptRoot 'foreground.ps1'
$groupsFile = Join-Path $env:APPDATA 'Kopche\audio-groups.json'
$groupsCopy = [IO.File]::ReadAllText($groupsFile)
$gpLayout = [IO.File]::ReadAllText($layoutFile)
$game = $null; $gpSwapped = $null
try {
    $g = $groupsCopy | ConvertFrom-Json
    $g.groups | Add-Member -NotePropertyName 'e2e-game' -NotePropertyValue ([pscustomobject]@{ name = @{ en = 'E2E game' }; apps = @('charmap.exe') }) -Force
    [IO.File]::WriteAllText($groupsFile, ($g | ConvertTo-Json -Depth 8))
    Add-Result 'gameptt: the e2e app group is loaded' ([bool](Wait-Until { (Read-State "game.ptt('e2e-game|Pause')") -eq $false } 8000))
    $game = Start-Process charmap.exe -PassThru
    [void](Wait-Until { (Get-Process -Id $game.Id -ErrorAction SilentlyContinue).MainWindowHandle -ne 0 } 8000)
    Start-Sleep -Milliseconds 800   # it takes the front a moment after it opens
    [void](Show-Game)
    Add-Result 'gameptt: the stand-in game is not in front (Windows agrees)' (Hide-Game) (Get-FrontName)

    $gp = (Invoke-PcEditor @{ op = 'profile-add'; name = 'E2E game'; icon = 'sports_esports' }).data.profileId
    Invoke-PcEditor @{ op = 'profile-update'; profileId = $gp; index = 0 } | Out-Null
    $r = Invoke-PcEditor @{ op = 'add'; profileId = $gp; pageId = 'p1'; key = @{ label = 'E2E party'; action = @{ do = 'game.ptt'; group = 'e2e-game'; key = 'Pause' } } }
    if (-not $r.ok) { throw "add key: $($r.error.message)" }
    $ptt = $r.data.keyId
    $tab = Wait-Until { Get-Node "profile:$gp" } 8000
    if (-not $tab) {
        $shownNow = (Get-Events 0 | Where-Object { $_.kind -eq 'device-settings' -and $_.data.profilesShown } | Select-Object -Last 1).data.profilesShown
        Open-Settings | Out-Null
        if ($shownNow -and @($shownNow -split ',').Count -ge 3) { $gpSwapped = @($shownNow -split ',')[-1]; Tap-Node "tab:$gpSwapped" | Out-Null; Start-Sleep -Milliseconds 500 }
        Tap-Node "tab:$gp" | Out-Null
        Close-Settings
        $tab = Wait-Until { Get-Node "profile:$gp" } 8000
    }
    if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null }
    $keyOk = [bool](Wait-Until { Get-KeyNode $ptt } 8000)
    Add-Result 'gameptt: the key is on the phone' $keyOk
    if (-not $keyOk) { throw 'test key not on the phone: nothing is tapped' }

    $k = Get-KeyNode $ptt; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    Add-Result 'gameptt: on with the game not in front = paused (amber)' ([bool](Wait-Until { (Get-KeyNode $ptt).Desc -match 'look:paused' } 6000))
    Add-Result 'gameptt: no key sent to the window in front' (-not (Test-PauseDown))
    Save-Screenshot 'gameptt-paused.png'

    [void](Show-Game)
    Add-Result 'gameptt: game in front -> Pause held' ([bool](Wait-Until { Test-PauseDown } 4000))
    Add-Result 'gameptt: key green (on)' ([bool](Wait-Until { (Get-KeyNode $ptt).Desc -match 'look:on' } 6000))
    Save-Screenshot 'gameptt-on.png'

    [void](Hide-Game)
    Add-Result 'gameptt: game leaves the front -> let go' ([bool](Wait-Until { -not (Test-PauseDown) } 4000))
    Add-Result 'gameptt: key paused again' ([bool](Wait-Until { (Get-KeyNode $ptt).Desc -match 'look:paused' } 6000))
    [void](Show-Game)
    Add-Result 'gameptt: game back in front -> held again' ([bool](Wait-Until { Test-PauseDown } 4000))

    $k = Get-KeyNode $ptt; Invoke-Adb shell input tap $k.X $k.Y | Out-Null
    Add-Result 'gameptt: second tap -> let go, key off' ([bool](Wait-Until { -not (Test-PauseDown) -and (Get-KeyNode $ptt).Desc -match 'look:off' } 6000))
} catch {
    Add-Result 'gameptt check ran' $false $_.Exception.Message
} finally {
    [IO.File]::WriteAllText($layoutFile, $gpLayout)
    [IO.File]::WriteAllText($groupsFile, $groupsCopy)
    if ($game) { Stop-Process -Id $game.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Milliseconds 1500
    Add-Result 'gameptt: Pause is not left down' (-not (Test-PauseDown))
    if ($gpSwapped) { Open-Settings | Out-Null; Tap-Node "tab:$gpSwapped" | Out-Null; Close-Settings }
}
} while (Retry-Part) }

if (Want 'labels') { Start-Part 'labels'; do {
# ---------- M33 Key names that fit: on a test tab, names that were cut before ("Twitch: LoL", "Stream hears") fit
#            (smaller icon / letters); a short name shows instead of the long one; a name that can not fit shows a
#            note in the key form. Label-only keys: tapping them does nothing. ----------
function Invoke-PcEditor([hashtable]$fields) {
    $u = (Invoke-RestMethod "$test/editor").url; $base = $u.Substring(0, $u.IndexOf('/edit')); $secret = $u.Substring($u.IndexOf('#') + 1)
    $body = (@{ type = 'editor'; v = 1; id = 'e2e-lb' } + $fields) | ConvertTo-Json -Compress -Depth 6
    Invoke-RestMethod "$base/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $secret } -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
}
function Get-Label([string]$keyId) { Get-UiNodes | Where-Object { $_.'content-desc' -like "label:${keyId}:*" } | Select-Object -First 1 }
$lbLayout = [IO.File]::ReadAllText($layoutFile)
$lbSwapped = $null
try {
    $lt = (Invoke-PcEditor @{ op = 'profile-add'; name = 'E2E names'; icon = 'label' }).data.profileId
    Invoke-PcEditor @{ op = 'profile-update'; profileId = $lt; index = 0 } | Out-Null
    $ids = @{}
    foreach ($k in @(
        @{ n = 'lol'; key = @{ label = 'Twitch: LoL'; icon = 'live_tv' } },
        @{ n = 'hears'; key = @{ label = 'Stream hears'; icon = 'hearing' } },
        @{ n = 'short'; key = @{ label = 'Twitch: League of Legends'; shortLabel = 'LoL'; icon = 'live_tv' } },
        @{ n = 'long'; key = @{ label = 'Supercalifragilistic party time'; icon = 'celebration' } })) {
        $r = Invoke-PcEditor @{ op = 'add'; profileId = $lt; pageId = 'p1'; key = $k.key }
        if (-not $r.ok) { throw "add key: $($r.error.message)" }
        $ids[$k.n] = $r.data.keyId
    }
    $tab = Wait-Until { Get-Node "profile:$lt" } 8000
    if (-not $tab) {
        $shownNow = (Get-Events 0 | Where-Object { $_.kind -eq 'device-settings' -and $_.data.profilesShown } | Select-Object -Last 1).data.profilesShown
        Open-Settings | Out-Null
        if ($shownNow -and @($shownNow -split ',').Count -ge 3) { $lbSwapped = @($shownNow -split ',')[-1]; Tap-Node "tab:$lbSwapped" | Out-Null; Start-Sleep -Milliseconds 500 }
        Tap-Node "tab:$lt" | Out-Null
        Close-Settings
        $tab = Wait-Until { Get-Node "profile:$lt" } 8000
    }
    if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null }
    if (-not (Wait-Until { Get-KeyNode $ids.long } 8000)) { throw 'test keys not on the phone' }
    Save-Screenshot 'labels.png'
    Add-Result 'labels: "Twitch: LoL" fits (not cut)' ((Get-Label $ids.lol).'content-desc' -like '*:fits') (Get-Label $ids.lol).'content-desc'
    Add-Result 'labels: "Stream hears" fits (not cut)' ((Get-Label $ids.hears).'content-desc' -like '*:fits') (Get-Label $ids.hears).'content-desc'
    $sl = Get-Label $ids.short
    Add-Result 'labels: the short name shows on the key' ($sl.text -eq 'LoL' -and $sl.'content-desc' -like '*:fits') "$($sl.text) $($sl.'content-desc')"
    Add-Result 'labels: a name that can not fit is marked cut' ((Get-Label $ids.long).'content-desc' -like '*:cut') (Get-Label $ids.long).'content-desc'

    # The key form (edit mode: a tap opens the form, never presses the key): full name, short name field, a note when cut.
    $editing = $false
    for ($try = 0; $try -lt 2 -and -not $editing; $try++) {
        if (-not (Get-Node 'edit:banner')) { [void](Open-Settings); [void](Tap-Node 'settings:edit') }
        $editing = [bool](Wait-Until { Get-Node 'edit:banner' } 5000)
    }
    $form = $null
    for ($try = 0; $try -lt 2 -and $editing -and -not $form; $try++) {
        $k = Wait-Until { Get-KeyNode $ids.long } 4000
        if ($k) { Invoke-Adb shell input tap $k.X $k.Y | Out-Null }
        $form = Wait-Until { Get-Node 'edit:short-label' } 6000
    }
    if (-not $form) { Save-Screenshot 'labels-form-fail.png' }
    $note = $form -and (Wait-Until { Get-Node 'edit:name-cut' } 4000)
    Save-Screenshot 'labels-form.png'
    Add-Result 'labels: key form has the short name field and says the name will be cut' ([bool]($form -and $note))
    [void](Tap-In 'edit:cancel' 'editor' 600)
    [void](Wait-Until { -not (Get-Node 'editor') } 5000)   # the first form must be gone before the next key is tapped
    $full = $null
    for ($try = 0; $try -lt 2 -and -not $full; $try++) {
        $k = Wait-Until { Get-KeyNode $ids.short } 4000
        if ($k) { Invoke-Adb shell input tap $k.X $k.Y | Out-Null }
        $full = Wait-Until { Get-UiNodes | Where-Object { $_.text -eq 'Twitch: League of Legends' } | Select-Object -First 1 } 6000
    }
    if (-not $full) { Save-Screenshot 'labels-full-fail.png' }
    $short = Get-UiNodes | Where-Object { $_.text -eq 'LoL' -and $_.class -like '*EditText*' } | Select-Object -First 1
    Add-Result 'labels: the form shows the full name and the short one' ([bool]($full -and $short))
    [void](Tap-In 'edit:cancel' 'editor' 600)
    $done = Get-Node 'edit:done'; if ($done) { Invoke-Adb shell input tap $done.X $done.Y | Out-Null; Start-Sleep -Milliseconds 600 }
} catch {
    Add-Result 'labels check ran' $false $_.Exception.Message
} finally {
    [IO.File]::WriteAllText($layoutFile, $lbLayout)
    Start-Sleep -Milliseconds 1500
    if ($lbSwapped) { Open-Settings | Out-Null; Tap-Node "tab:$lbSwapped" | Out-Null; Close-Settings }
}
} while (Retry-Part) }

if (Want 'settings') { Start-Part 'settings'; do {
# ---------- M17 Settings without Notepad: "Press keys" switched on / off in the PC editor's Settings page -> the phone's
#            action list follows without reconnecting; Restart Kopche -> the phone reconnects by itself; a broken
#            settings.json -> no restart, a message with the line ----------
$settingsFile = Join-Path $env:APPDATA 'Kopche\settings.json'
$settingsCopy = [IO.File]::ReadAllText($settingsFile)
$u = (Invoke-RestMethod "$test/editor").url; $edBase = $u.Substring(0, $u.IndexOf('/edit')); $edSecret = $u.Substring($u.IndexOf('#') + 1)
function Get-PcSettings { Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Headers @{ 'X-Kopche-Editor' = $edSecret } }
function Set-PcRisky([string]$id, [bool]$on) {
    $body = @{ risky = @{ id = $id; on = $on } } | ConvertTo-Json -Compress
    Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $edSecret } -ContentType 'application/json' -Body $body
}
function Get-RiskyOn([string]$id) { [bool]((Get-PcSettings).risky | Where-Object { $_.id -eq $id }).on }
# The "Press keys" row in the phone's action list: icon + name = normal; a third text ("Turned off in the PC settings") = grey.
function Get-ActionRow([string]$id) {
    $row = Get-UiNodes | Where-Object { $_.'content-desc' -eq "action:$id" -and $_.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]' -and [int]$Matches[4] -gt [int]$Matches[2] } | Select-Object -First 1
    if (-not $row) { return $null }
    # A tappable row merges its texts into itself (no child nodes); a grey one keeps them as children.
    $texts = @(@($row) + @($row.SelectNodes('.//node')) | ForEach-Object { $_.text } | Where-Object { $_ })
    [pscustomobject]@{ Normal = ($texts.Count -lt 3); Grey = ($texts.Count -ge 3); Texts = ($texts -join ' / ') }
}
$wasOn = $false
$browser = $null
$pointsBefore = @((Invoke-RestMethod "$test/backups").points | ForEach-Object { $_.id })
$pcChecks = "window.confirm = () => true; const box = () => document.querySelector('[data-risky=""keys.send""]');"
try {
    $wasOn = Get-RiskyOn 'keys.send'
    if ($wasOn) { [void](Set-PcRisky 'keys.send' $false) }   # start from "off" (put back at the end)
    $browser = Start-Browser ($u -replace '/edit(\?[^#]*)?#', '/edit?view=settings#') (Join-Path $out 'browser-profile')
    $wait = 'for (let i = 0; i < 60; i++) { if (COND) return true; await new Promise(r => setTimeout(r, 200)); } return false;'
    $page = Invoke-Js $browser ($pcChecks + ($wait -replace 'COND', "box() && box().checked === false && document.querySelectorAll('#set-risky .risky').length === 6"))
    Add-Result 'settings: the PC editor Settings page shows 6 risky switches, "Press keys" off' ([bool]$page)

    # The phone: edit mode -> new key -> action list, search "keys.send": the row is grey.
    $work = Get-Node 'profile:work'; if ($work) { Invoke-Adb shell input tap $work.X $work.Y | Out-Null; Start-Sleep -Milliseconds 800 }
    [void](Open-Settings)
    $editing = (Tap-Node 'settings:edit') -and (Wait-Until { Get-Node 'edit:banner' } 5000)
    if ($editing -and -not (Get-Node 'add:')) {
        foreach ($tabDesc in @(Get-UiNodes | ForEach-Object { $_.'content-desc' } | Where-Object { $_ -like 'profile:*' })) {
            if (Tap-Node $tabDesc) { Start-Sleep -Milliseconds 800; if (Get-Node 'add:') { break } }
        }
    }
    $list = $editing -and (Tap-In 'add:' 'edit:banner' 1500) -and (Wait-Until { Get-Node 'edit:label' } 8000) -and
            (Tap-In 'edit:action' 'editor' 1500) -and (Wait-Until { Get-Node 'actions:search' } 5000)
    if ($list) {
        $s = Get-Node 'actions:search'; Invoke-Adb shell input tap $s.X $s.Y | Out-Null; Start-Sleep -Milliseconds 300
        # "send" matches only keys.send (a dot would get a space from the keyboard); then hide the keyboard so the row shows.
        Invoke-Adb shell input text 'send' | Out-Null; Start-Sleep -Milliseconds 800
        if ((Invoke-Adb shell dumpsys input_method) -match 'mInputShown=true') { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 800 }
    }
    $row = if ($list) { Wait-Until { $r = Get-ActionRow 'keys.send'; if ($r) { $r } } 6000 500 }
    Add-Result 'settings: on the phone "Press keys" is grey (turned off on the PC)' ([bool]($row -and $row.Grey)) $(if ($row) { $row.Texts })
    Save-Screenshot 'settings-phone-grey.png'

    $session = (@(Invoke-RestMethod "$test/sessions") | Select-Object -First 1).sessionId
    Invoke-Adb logcat -c
    $on = Invoke-Js $browser ($pcChecks + "box().click();" + ($wait -replace 'COND', "box().checked === true"))
    Add-Result 'settings: PC editor switch on (after "Allow?") -> the agent says on' ([bool]($on -and (Get-RiskyOn 'keys.send')))
    $normal = Wait-Until { $r = Get-ActionRow 'keys.send'; if ($r -and $r.Normal) { $r } } 15000 300
    Add-Result 'settings: the phone shows "Press keys" as normal, by itself' ([bool]$normal) $(if ($normal) { $normal.Texts })
    Save-Screenshot 'settings-phone-normal.png'
    Save-BrowserShot $browser (Join-Path $out 'settings-pc-on.png')
    $off = Invoke-Js $browser ($pcChecks + "box().click();" + ($wait -replace 'COND', "box().checked === false"))
    $grey = $off -and (Wait-Until { $r = Get-ActionRow 'keys.send'; if ($r -and $r.Grey) { $r } } 15000 300)
    Add-Result 'settings: switch off (no question) -> grey on the phone again' ([bool]($grey -and -not (Get-RiskyOn 'keys.send')))
    $sameSession = (@(Invoke-RestMethod "$test/sessions") | Select-Object -First 1).sessionId -eq $session
    $noReconnect = -not ((Get-Logcat) -match 'CONN state=connected')
    Add-Result 'settings: ...without reconnecting' ([bool]($sameSession -and $noReconnect)) "session $session"
    Add-Result 'settings: the phone was told both times' ([bool](((Get-Logcat) -split "`n" | Where-Object { $_ -match 'NOTICE code=actions-changed' }).Count -ge 2))
    for ($k = 0; $k -lt 3 -and (Get-Node 'actions:search'); $k++) { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 600 }   # keyboard, then the action list
    [void](Tap-In 'edit:cancel' 'editor' 800)
    $d = Get-Node 'edit:done'; if ($d) { Invoke-Adb shell input tap $d.X $d.Y | Out-Null; Start-Sleep -Milliseconds 600 }

    # Restart Kopche (the tray item's path): a new copy with the same start options; the phone comes back by itself.
    $before = Invoke-RestMethod "$test/process"
    Invoke-Adb logcat -c
    $r = Invoke-RestMethod "$test/restart" -Method Post
    $after = Wait-Until { $p = Invoke-RestMethod "$test/process"; if ($p.pid -ne $before.pid) { $p } } 30000 500
    $sameArgs = $after -and (($after.args | Where-Object { $_ -notin '--restarted-from', "$($before.pid)" }) -join ' ') -eq ($before.args -join ' ')
    Add-Result 'settings: Restart Kopche -> a new copy with the same start options' ([bool]($r.ok -and $sameArgs)) $(if ($after) { $after.args -join ' ' })
    $back = Wait-Until { (Get-Logcat) -match 'CONN state=connected' } 20000 300
    Add-Result 'settings: ...the phone reconnects by itself' ([bool]($back -and (Wait-Until { Get-KeyNode 'mic' } 8000)))
    Add-Result 'settings: ...the open PC editor page still works (same address and secret)' ([bool]((Get-PcSettings).ok))

    # A mistake in settings.json: no restart, the message names the line.
    $good = [IO.File]::ReadAllText($settingsFile)
    $lines = $good -split "`r?`n"
    $i = [Array]::FindIndex($lines, [Predicate[string]] { param($l) $l -match '^\s*"\w+"\s*:\s*[^{\[]+,\s*$' })   # a simple "name": value, line
    $lines[$i] = $lines[$i] -replace ',\s*$', ''
    [IO.File]::WriteAllText($settingsFile, ($lines -join "`r`n"))
    $no = Invoke-RestMethod "$test/restart" -Method Post
    Start-Sleep -Milliseconds 1500
    $still = (Invoke-RestMethod "$test/process").pid -eq $after.pid
    Add-Result 'settings: broken settings.json -> no restart, a message with the line' ([bool](-not $no.ok -and $still -and $no.message -match "line $($i + 2)")) $no.message
    [IO.File]::WriteAllText($settingsFile, $good)
} catch {
    Add-Result 'settings check ran' $false $_.Exception.Message
} finally {
    if ($browser) { Stop-Browser $browser }
    if (Get-Node 'edit:done') { $d = Get-Node 'edit:done'; Invoke-Adb shell input tap $d.X $d.Y | Out-Null }
    try { if ($wasOn) { [void](Set-PcRisky 'keys.send' $true) } } catch { }
    if ([IO.File]::ReadAllText($settingsFile) -ne $settingsCopy) { [IO.File]::WriteAllText($settingsFile, $settingsCopy) }
    Start-Sleep -Milliseconds 3000
    # The test's own restore points go; the person's stay.
    foreach ($p in @((Invoke-RestMethod "$test/backups").points)) { if ($pointsBefore -notcontains $p.id) { Invoke-RestMethod "$test/backups/delete?id=$($p.id)" -Method Post | Out-Null } }
}
Add-Result 'settings: settings.json is back as it was' ([IO.File]::ReadAllText($settingsFile) -eq $settingsCopy)
} while (Retry-Part) }

if (Want 'import') { Start-Part 'import'; do {
# ---------- M21: Import -> "Add to mine" in the PC editor: the first tab of this PC's own export comes in as "Name (2)",
#            reaches the phone; the Undo bar takes it back ----------
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$u = (Invoke-RestMethod "$test/editor").url
$tabsBefore = @(($layoutCopy | ConvertFrom-Json).profiles).Count
$browser = $null
try {
    $browser = Start-Browser ($u -replace '/edit(\?[^#]*)?#', '/edit?view=backups#') (Join-Path $out 'browser-profile')
    $offered = Invoke-Js $browser ('for (let i = 0; i < 150 && (typeof SECRET === "undefined" || !document.querySelector("#bk-import")); i++) await new Promise(r => setTimeout(r, 200)); ' +
        'const h = { "X-Kopche-Editor": SECRET }; const z = await (await fetch("/edit/api/backups/export", { method: "POST", headers: h })).arrayBuffer(); ' +
        'const d = await (await fetch("/edit/api/backups/open?locale=en", { method: "POST", headers: h, body: z })).json(); showImportChoice(d); ' +
        'document.querySelector("#imp-add").click(); await new Promise(r => setTimeout(r, 300)); ' +
        'const tabs = [...document.querySelectorAll("[data-imp-tab]")]; tabs.slice(1).forEach(t => { t.checked = false; t.dispatchEvent(new Event("change")); }); ' +
        'return tabs.length + "|" + document.querySelectorAll("[data-imp-key]:checked").length;')
    Add-Result 'import: "Add to mine" lists the file''s tabs and keys (first tab ticked)' ($offered -match '^[1-9]\d*\|\d+$') $offered
    $said = Invoke-Js $browser 'document.querySelector("#imp-add-go").click(); await new Promise(r => setTimeout(r, 1500)); return document.querySelector("#toast").textContent;'
    $added = Wait-Until { $ps = @(([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).profiles); if ($ps.Count -eq $tabsBefore + 1) { $ps[-1] } } 8000 300
    $addedName = if ($added) { if ($added.name -is [string]) { $added.name } else { $added.name.en } }
    Add-Result 'import: the ticked tab is added as "Name (2)", nothing else changes' ([bool]($added -and $addedName -match ' \(2\)$')) "$addedName · $said"
    Open-Settings | Out-Null
    $onPhone = $added -and [bool](Wait-Until { Find-Node "tab:$($added.id)" } 6000)
    Save-Screenshot '21-import-added.png'
    Close-Settings
    Add-Result 'import: the added tab reaches the phone' ([bool]$onPhone) $(if ($added) { $added.id })
    $undo = Invoke-Js $browser ('for (let i = 0; i < 40 && document.querySelector("#restored").hidden; i++) await new Promise(r => setTimeout(r, 200)); ' +
        'if (document.querySelector("#restored").hidden) return false; document.querySelector("#restored-undo").click(); return true;')
    $gone = $undo -and (Wait-Until { @(([IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json).profiles).Count -eq $tabsBefore } 8000 300)
    Add-Result 'import: the Undo bar takes the added tab back' ([bool]$gone)
} finally {
    if ($browser) { Stop-Browser $browser }
    if ((& $norm ([IO.File]::ReadAllText($layoutFile))) -ne (& $norm $layoutCopy)) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }
}
} while (Retry-Part) }
if (Want 'appaudio') { Start-Part 'appaudio'; do {
# ---------- M23 with the real OBS ("Kopche test" collection): "Create OBS audio sources for me" for a program that is
#            not running, Desktop Audio muted (not deleted); a "Mute on stream" key on the phone mutes only that source
#            (state from OBS); Undo takes it all back ----------
$obsTool = Join-Path $PSScriptRoot 'obs-test.mjs'
$u = (Invoke-RestMethod "$test/editor").url; $edBase = $u.Substring(0, $u.IndexOf('/edit')); $edSecret = $u.Substring($u.IndexOf('#') + 1)
function Invoke-AppAudio([hashtable]$fields) {
    $body = (@{ type = 'editor'; v = 1; id = 'e2e-aa' } + $fields) | ConvertTo-Json -Compress -Depth 6
    Invoke-RestMethod "$edBase/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $edSecret } -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
}
$exe = 'Kopche-e2e-test.exe'   # never running: the source must work for a program that is not there yet
$state = "obs.app.muted('$exe')"
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
if (-not (Get-Process obs64 -ErrorAction SilentlyContinue)) { Add-Result 'appaudio (needs OBS running)' $true 'skipped: OBS is not running' }
else {
try {
    $setup = node $obsTool setup | ConvertFrom-Json
    [void](Wait-Until { (Invoke-RestMethod "$test/read?key=obs.connected").value -eq $true } 15000)
    $before = (Invoke-AppAudio @{ op = 'section'; source = 'obs.appaudio' }).data
    Add-Result 'appaudio: the list has running programs and the ready list' ([bool](@($before.apps | Where-Object { $_.ready }).Count -ge 5 -and @($before.apps | Where-Object { $_.running }).Count -ge 1)) "$(@($before.apps).Count) programs"
    $made = Invoke-AppAudio @{ op = 'section-change'; source = 'obs.appaudio'; change = @{ action = 'create'; apps = @($exe); muteDesktop = $true } }
    $src = Wait-Until { ((Invoke-AppAudio @{ op = 'section'; source = 'obs.appaudio' }).data.apps | Where-Object { $_.exe -eq $exe }).source } 8000 300
    Add-Result 'appaudio: a source is made for a program that is not running' ([bool]($made.ok -and $src)) "$src"
    $desk = Wait-Until { $x = (Invoke-AppAudio @{ op = 'section'; source = 'obs.appaudio' }).data.desktop; if (@($x).Count -gt 0 -and @($x | Where-Object { $_.muted -ne $true }).Count -eq 0) { $x } } 8000 300
    Add-Result 'appaudio: Desktop Audio is muted, not deleted' ([bool]$desk) $(if ($desk) { (@($desk) | ForEach-Object { $_.name }) -join ', ' })
    # The Mic key becomes "Mute on stream" for that program for this test (the file is put back afterwards).
    $l = $layoutCopy.TrimStart([char]0xFEFF) | ConvertFrom-Json
    $l.keys.mic = [pscustomobject]@{ label = 'Stream mute'; icon = 'volume_off'; state = $state; actions = @(@{ do = 'obs.app.mute'; app = $exe }) }
    [IO.File]::WriteAllText($layoutFile, ($l | ConvertTo-Json -Depth 40))
    Show-KeyTab 'mic'
    $off = Wait-Until { $n = Get-KeyNode 'mic'; if ($n -and $n.Desc -like '*look:off*') { $n } } 10000 400
    if ($off) { Invoke-Adb shell input tap $off.X $off.Y | Out-Null }
    $muted = Wait-Until { (Invoke-RestMethod "$test/read?key=$([uri]::EscapeDataString($state))").value -eq $true } 6000 300
    $lookOn = Wait-Until { $n = Get-KeyNode 'mic'; if ($n -and $n.Desc -like '*look:on*') { $n } } 5000 400
    Save-Screenshot '23-mute-on-stream.png'
    Add-Result 'appaudio: a "Mute on stream" tap mutes that OBS source; the key shows it (state from OBS)' ([bool]($off -and $muted -and $lookOn))
    $undo = Invoke-AppAudio @{ op = 'section-change'; source = 'obs.appaudio'; change = @{ action = 'undo' } }
    $gone = Wait-Until { -not ((Invoke-AppAudio @{ op = 'section'; source = 'obs.appaudio' }).data.apps | Where-Object { $_.exe -eq $exe -and $_.source }) } 8000 300
    $deskBack = Wait-Until { $x = (Invoke-AppAudio @{ op = 'section'; source = 'obs.appaudio' }).data.desktop; if (@($x | Where-Object { $_.muted -ne $false }).Count -eq 0) { $true } } 8000 300
    $after = (Invoke-AppAudio @{ op = 'section'; source = 'obs.appaudio' }).data
    Add-Result 'appaudio: Undo removes the source and Desktop Audio is as before' ([bool]($undo.ok -and $gone -and $deskBack)) "undo=$($undo.ok) $($undo.error.message) gone=$([bool]$gone) desktop=$((@($after.desktop) | ForEach-Object { "$($_.name):$($_.muted)" }) -join ',')"
} finally {
    if ((& $norm ([IO.File]::ReadAllText($layoutFile))) -ne (& $norm $layoutCopy)) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }
    try { [void](Invoke-AppAudio @{ op = 'section-change'; source = 'obs.appaudio'; change = @{ action = 'undo' } }) } catch { }
    $null = node $obsTool restore
}
}
} while (Retry-Part) }
if (Want 'pcsettings') { Start-Part 'pcsettings'; do {
# ---------- M20: PC editor Settings page: OBS connection (real OBS reconnects at once), deck port saved for the next start ----------
$settingsFile = Join-Path $env:APPDATA 'Kopche\settings.json'
$settingsCopy = [IO.File]::ReadAllText($settingsFile)
$u = (Invoke-RestMethod "$test/editor").url; $edBase = $u.Substring(0, $u.IndexOf('/edit')); $edSecret = $u.Substring($u.IndexOf('#') + 1)
function Send-PcSetting($body) {
    Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $edSecret } -ContentType 'application/json' -Body ($body | ConvertTo-Json -Compress -Depth 5)
}
function Get-PcSetting { Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Headers @{ 'X-Kopche-Editor' = $edSecret } }
$browser = $null
try {
    $st = Get-PcSetting
    $obsPort = $st.obs.port
    $browser = Start-Browser ($u -replace '/edit(\?[^#]*)?#', '/edit?view=settings#') (Join-Path $out 'browser-profile')
    $shown = Invoke-Js $browser ('for (let i = 0; i < 60; i++) { const h = document.querySelector("#set-obs-host"), p = document.querySelector("#set-port-number"); ' +
        'if (h && p) return h.value + "|" + document.querySelector("#set-obs-port").value + "|" + p.value + "|" + document.querySelector("#set-obs-password").value; await new Promise(r => setTimeout(r, 200)); } return null;')
    Add-Result 'pcsettings: the page shows the OBS address and port and the deck port (password box empty)' ($shown -eq "$($st.obs.host)|$obsPort|$($st.port)|") $shown
    if (Get-Process obs64 -ErrorAction SilentlyContinue) {
        [void](Wait-Until { (Get-PcSetting).obs.status -eq 'connected' } 15000 500)
        [void](Send-PcSetting @{ obs = @{ port = 4999 } })
        $lost = Wait-Until { (Get-PcSetting).obs.status -eq 'not-running' } 8000 300
        [void](Send-PcSetting @{ obs = @{ port = $obsPort } })
        $back = Wait-Until { (Get-PcSetting).obs.status -eq 'connected' } 15000 300
        Add-Result 'pcsettings: a wrong OBS port drops OBS at once, the right one connects again' ([bool]($lost -and $back))
    } else { Add-Result 'pcsettings: OBS reconnect (skipped: OBS is not running)' $true }
    $p2 = Send-PcSetting @{ port = 48333 }
    $p3 = Send-PcSetting @{ port = 48200 }
    Add-Result 'pcsettings: deck port saved for the next start (restart asked), reset to 48200' ([bool]($p2.ok -and $p2.restartNeeded -and $p2.port -eq 48333 -and $p3.port -eq 48200 -and -not $p3.restartNeeded))
} finally {
    if ($browser) { Stop-Browser $browser }
    $same = (& $norm ([IO.File]::ReadAllText($settingsFile))) -eq (& $norm $settingsCopy)
    if (-not $same) { [IO.File]::WriteAllText($settingsFile, $settingsCopy) }
}
} while (Retry-Part) }
if (Want 'offkeys') { Start-Part 'offkeys'; do {
# ---------- M19: a key whose action is turned off on the PC is grey (with a mark); a tap runs nothing and says why;
#            turning the action on in the PC Settings makes it normal at once ----------
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$u = (Invoke-RestMethod "$test/editor").url; $edBase = $u.Substring(0, $u.IndexOf('/edit')); $edSecret = $u.Substring($u.IndexOf('#') + 1)
$edHeaders = @{ 'X-Kopche-Editor' = $edSecret }
function Set-Risky([string]$id, [bool]$on) {
    $body = @{ risky = @{ id = $id; on = $on } } | ConvertTo-Json -Compress
    Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Method Post -Headers $edHeaders -ContentType 'application/json' -Body $body | Out-Null
}
$sendWasOn = [bool]((Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Headers $edHeaders).risky | Where-Object { $_.id -eq 'keys.send' }).on
try {
    if ($sendWasOn) { Set-Risky 'keys.send' $false }
    # The Mic key becomes "mute the mic, then press Win+D" for this test (the file is put back afterwards).
    $l = $layoutCopy | ConvertFrom-Json
    $l.keys.mic = [pscustomobject]@{ label = 'Mic'; icon = 'mic'; actions = @(@{ do = 'audio.mute'; device = 'mic'; mute = 'toggle' }, @{ do = 'keys.send'; keys = 'win+d' }) }
    [IO.File]::WriteAllText($layoutFile, ($l | ConvertTo-Json -Depth 40))
    Show-KeyTab 'mic'
    $grey = Wait-Until { $n = Get-KeyNode 'mic'; if ($n -and $n.Desc -match 'look:unavailable') { $n } } 10000 500
    Add-Result 'offkeys: a key that presses keys (turned off) is grey on the phone' ([bool]$grey) $(if ($grey) { $grey.Desc })
    Save-Screenshot '19-grey-key.png'
    $micBefore = [int](& $micTool)
    $since = (Invoke-RestMethod "$test/health").lastEvent
    if ($grey) { Invoke-Adb shell input tap $grey.X $grey.Y | Out-Null }
    $said = Wait-Until { Get-Events $since | Where-Object { $_.kind -eq 'step-result' -and $_.data.keyId -eq 'mic' -and $_.data.code -eq 'plugin.disabled' } } 5000
    Start-Sleep -Milliseconds 600
    Save-Screenshot '19-grey-tap.png'
    $ran = @(Get-Events $since | Where-Object { $_.kind -eq 'step-resolved' -and $_.data.keyId -eq 'mic' })
    Add-Result 'offkeys: a tap says "turned off" and runs nothing (the mic is not touched)' ([bool]($said -and $ran.Count -eq 0 -and [int](& $micTool) -eq $micBefore))
    Set-Risky 'keys.send' $true
    $normal = Wait-Until { $n = Get-KeyNode 'mic'; if ($n -and $n.Desc -notmatch 'look:unavailable') { $n } } 8000 500
    Add-Result 'offkeys: turned on in the PC Settings -> the key is normal at once' ([bool]$normal) $(if ($normal) { $normal.Desc })
} finally {
    Set-Risky 'keys.send' $sendWasOn
    [IO.File]::WriteAllText($layoutFile, $layoutCopy)
    & $micTool -Mute $micOriginal | Out-Null
}
} while (Retry-Part) }
if (Want 'chat') { Start-Part 'chat'; do {
# ---------- M27: chat tab. No real Twitch (fake mode): the channel is set on the PC Settings page, a chat tab is added,
# made-up lines reach the phone (with a Twitch emote picture the PC fetches once), a deleted message goes away. ----------
$settingsFile = Join-Path $env:APPDATA 'Kopche\settings.json'
$settingsCopy = [IO.File]::ReadAllText($settingsFile)
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
$u = (Invoke-RestMethod "$test/editor").url; $edBase = $u.Substring(0, $u.IndexOf('/edit')); $edSecret = $u.Substring($u.IndexOf('#') + 1)
$edHeaders = @{ 'X-Kopche-Editor' = $edSecret }
function Send-PcEdit($body) {
    Invoke-RestMethod "$edBase/edit/api/editor?locale=en" -Method Post -Headers $edHeaders -ContentType 'application/json' -Body ($body | ConvertTo-Json -Compress -Depth 5)
}
$tabId = $null
# The person may have their own chat tab (a layout has at most one): set it aside for the test, the original file comes
# back at the end. Without this the test would "find" and finally delete the person's own tab.
$ownChat = @(($layoutCopy.TrimStart([char]0xFEFF) | ConvertFrom-Json).profiles | Where-Object { $_.kind -eq 'chat' }).Count -gt 0
if ($ownChat) {
    $l = $layoutCopy | ConvertFrom-Json
    $l.profiles = @($l.profiles | Where-Object { $_.kind -ne 'chat' })
    [IO.File]::WriteAllText($layoutFile, ($l | ConvertTo-Json -Depth 30))
    Start-Sleep -Milliseconds 1500   # the agent reloads the file (300 ms debounce) and the phone gets the new layout
}
try {
    [void](Invoke-RestMethod "$test/chat/fake" -Method Post)
    $set = Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Method Post -Headers $edHeaders -ContentType 'application/json' -Body '{"chat":{"twitch":"https://www.twitch.tv/Kopche_E2E"}}'
    Add-Result 'chat: the PC Settings page takes a twitch.tv link as the channel' ([bool]($set.ok -and $set.chat.twitch -eq 'kopche_e2e')) "$($set.chat.twitch)"

    # On the phone: Settings -> Edit keys -> Tabs -> Add chat tab. The tab shows at the top even when this phone's tabs
    # were picked by hand (part m6 does that), as long as there is room.
    [void](Open-Settings)
    $editing = (Tap-Node 'settings:edit') -and (Wait-Until { Get-Node 'edit:banner' } 5000)
    $tapped = $editing -and (Tap-Node 'edit:tabs') -and (Wait-Until { Get-Node 'tabs' } 4000) -and (Tap-In 'tabs:add-chat' 'tabs' 800)
    $tabId = Wait-Until { $l = [IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json; @($l.profiles | Where-Object { $_.kind -eq 'chat' })[0].id } 8000
    Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 800   # close Tabs
    $done = Get-Node 'edit:done'; if ($done) { Invoke-Adb shell input tap $done.X $done.Y | Out-Null; Start-Sleep -Milliseconds 800 }
    $again = Send-PcEdit @{ type = 'editor'; v = 1; id = 'e2e-chat3'; op = 'profile-add'; name = ''; kind = 'chat' }
    Add-Result 'chat: "Add chat tab" on the phone adds one (only one)' ([bool]($tapped -and $tabId -and -not $again.ok -and $again.error.code -eq 'edit.chat-exists')) "$tabId"

    $tab = Wait-Until { Get-Node "profile:$tabId" } 8000
    Add-Result 'chat: the new chat tab is at the top of the phone' ([bool]$tab)
    if ($tab) { Invoke-Adb shell input tap $tab.X $tab.Y | Out-Null }
    $shown = Wait-Until { Get-Node 'chat status:live' } 8000
    Add-Result 'chat: the phone opens the chat tab (live)' ([bool]$shown) "$($shown.Desc)"

    [void](Invoke-RestMethod "$test/chat" -Method Post -ContentType 'application/json' -Body '{"user":"Viewer_One","text":"Kappa hello from e2e","color":"#1E90FF","emotes":"25:0-4","id":"e2e-1"}')
    [void](Invoke-RestMethod "$test/chat" -Method Post -ContentType 'application/json' -Body '{"user":"Ann","text":"second line","id":"e2e-2"}')
    [void](Invoke-RestMethod "$test/chat" -Method Post -ContentType 'application/json' -Body '{"user":"Bob","text":"waves","me":true,"id":"e2e-3"}')
    $lines = Wait-Until { if ((Get-Node 'chat:line:e2e-1') -and (Get-Node 'chat:line:e2e-3')) { $true } } 8000
    Add-Result 'chat: made-up messages show on the phone' ([bool]$lines)
    $emote = Join-Path $env:APPDATA 'Kopche\cache\emotes\25.png'
    $pic = Wait-Until { if (Test-Path $emote) { $true } } 10000
    Add-Result 'chat: the emote picture is fetched by the PC for the phone' ([bool]$pic) $emote
    Start-Sleep -Milliseconds 800
    Save-Screenshot 'm27-chat.png'

    [void](Invoke-RestMethod "$test/chat" -Method Post -ContentType 'application/json' -Body '{"raw":"@target-msg-id=e2e-2 :tmi.twitch.tv CLEARMSG #kopche_e2e :second line"}')
    $gone = Wait-Until { if (-not (Get-Node 'chat:line:e2e-2') -and (Get-Node 'chat:line:e2e-1')) { $true } } 8000
    Add-Result 'chat: a message deleted on Twitch goes away on the phone' ([bool]$gone)

    $del = Send-PcEdit @{ type = 'editor'; v = 1; id = 'e2e-chat4'; op = 'profile-delete'; profileId = $tabId }
    $off = Wait-Until { if (-not (Get-Node 'chat status:') -and -not (Get-Node "profile:$tabId")) { $true } } 8000
    $status = (Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Headers $edHeaders).chat.status
    Add-Result 'chat: removing the chat tab stops the chat (phone back to keys)' ([bool]($del.ok -and $off -and $status -eq 'off')) $status
    $tabId = $null
} catch {
    Add-Result 'chat check ran' $false $_.Exception.Message
} finally {
    if ($tabId) { try { [void](Send-PcEdit @{ type = 'editor'; v = 1; id = 'e2e-chat5'; op = 'profile-delete'; profileId = $tabId }) } catch {} }
    try { [void](Invoke-RestMethod "$edBase/edit/api/settings?locale=en" -Method Post -Headers $edHeaders -ContentType 'application/json' -Body '{"chat":{"twitch":""}}') } catch {}
    [IO.File]::WriteAllText($settingsFile, $settingsCopy)
    if ($ownChat) { [IO.File]::WriteAllText($layoutFile, $layoutCopy); Start-Sleep -Milliseconds 1500 }
}
$restored = (& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $layoutCopy)
Add-Result 'chat: layout file is back as it was' $restored
if (-not $restored) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }
} while (Retry-Part) }
if (Want 'swipe') { Start-Part 'swipe'; do {
# ---------- M28: swipe left/right past a tab's pages opens the next / previous tab; a phone setting turns it off ----------
function Get-PagerKey { $n = Get-Node 'pager:'; if ($n) { $n.Desc -replace '^pager:', '' } }
function Swipe-Deck([int]$dir) {  # 1 = finger right -> left (next), -1 = left -> right (back)
    $n = Get-Node 'pager:'
    if (-not $n) { return }
    Invoke-Adb shell input swipe ($n.X + 350 * $dir) $n.Y ($n.X - 350 * $dir) $n.Y 250 | Out-Null
    Start-Sleep -Milliseconds 900
}
try {
    Tap-Node 'profile:work' | Out-Null
    $start = Wait-Until { $k = Get-PagerKey; if ($k -like 'work/*') { $k } } 5000
    # Forward until another tab opens (work may have more than one page).
    $last = $start; $next = $null
    for ($i = 0; $i -lt 6 -and -not $next; $i++) {
        Swipe-Deck 1
        $k = Get-PagerKey
        if ($k -and $k -notlike 'work/*') { $next = $k } elseif ($k) { $last = $k }
    }
    Add-Result 'swipe: past the last page opens the next tab' ([bool]($start -and $next -like '*/p1')) "$start .. $last -> $next"
    Swipe-Deck -1
    $back = Get-PagerKey
    Add-Result 'swipe: back from its first page opens the last page of the tab before' ($back -eq $last) "$next -> $back"
    if (-not $back -or $back -notlike 'work/*') { Tap-Node 'profile:work' | Out-Null; Start-Sleep -Milliseconds 800 }

    # Off on the phone: a swipe at the last page of the tab stays there.
    [void](Open-Settings)
    $off = (Tap-Node 'swipe-tabs:true') -and [bool](Wait-Until { Get-Node 'swipe-tabs:false' } 3000)
    Close-Settings
    Tap-Node 'profile:work' | Out-Null; Start-Sleep -Milliseconds 800
    for ($i = 0; $i -lt 6; $i++) { Swipe-Deck 1 }
    $stay = Get-PagerKey
    Add-Result 'swipe: turned off on the phone, swiping stays in the tab' ([bool]($off -and $stay -like 'work/*')) $stay
    Save-Screenshot 'm28-swipe-off.png'
} catch {
    Add-Result 'swipe check ran' $false $_.Exception.Message
} finally {
    [void](Open-Settings)
    if (Find-Node 'swipe-tabs:false') { [void](Tap-Node 'swipe-tabs:false') }
    Close-Settings
}
} while (Retry-Part) }
if (Want 'fullscreen') { Start-Part 'fullscreen'; do {
# ---------- M31: full screen in one move: swipe up / down on the keys, the small button, both can be turned off ----------
function Test-StatusBar { $l = (Invoke-Adb shell dumpsys window) -join "`n"; if ($l -match 'type=statusBars frame=\S+ visible=(true|false)') { $Matches[1] -eq 'true' } }
function Get-FsState { $n = Get-Node 'fullscreen:'; if ($n) { $n.Desc -replace '^fullscreen:', '' } }
function Swipe-Keys([double]$fromShare, [int]$dy) {  # starts at $fromShare of the key area's height, moves $dy px (minus = up)
    $b = @(Get-Boxes 'pager:') | Select-Object -First 1
    if (-not $b) { return }
    $x = [int](($b.L + $b.R) / 2); $y = [int]($b.T + ($b.B - $b.T) * $fromShare)
    Invoke-Adb shell input swipe $x $y $x ($y + $dy) 300 | Out-Null
    Start-Sleep -Milliseconds 1000
}
function Get-Presses([long]$since) { @(Get-Events $since | Where-Object { $_.kind -eq 'press-received' }) }
$fsWas = $null
try {
    Tap-Node 'profile:work' | Out-Null
    [void](Wait-Until { Get-KeyNode 'mic' } 5000)
    $fsWas = Get-FsState
    if ($fsWas -eq 'on') { $n = Get-Node 'fullscreen:'; Invoke-Adb shell input tap $n.X $n.Y | Out-Null; [void](Wait-Until { (Get-FsState) -eq 'off' } 3000) }

    $since = (Invoke-RestMethod "$test/health").lastEvent
    Swipe-Keys 0.5 -500
    $on = [bool](Wait-Until { if ((Get-FsState) -eq 'on' -and (Test-StatusBar) -eq $false) { $true } } 5000)
    Save-Screenshot 'm31-full-on.png'
    Swipe-Keys 0.5 500
    $off = [bool](Wait-Until { if ((Get-FsState) -eq 'off' -and (Test-StatusBar)) { $true } } 5000)
    $p = Get-Presses $since
    Add-Result 'full screen: swipe up turns it on, swipe down off' ($on -and $off) "on=$on off=$off"
    Add-Result 'full screen: the swipe presses no key' ($p.Count -eq 0) (($p | ForEach-Object { $_.data.keyId }) -join ', ')

    Swipe-Keys 0.95 -600   # starts at the bottom edge of the key area: not this gesture
    Add-Result 'full screen: a swipe from the edge does nothing' ((Get-FsState) -eq 'off')

    $n = Get-Node 'fullscreen:off'
    if ($n) { Invoke-Adb shell input tap $n.X $n.Y | Out-Null }
    $bOn = [bool](Wait-Until { if ((Get-FsState) -eq 'on' -and (Test-StatusBar) -eq $false) { $true } } 5000)
    $n = Get-Node 'fullscreen:on'
    if ($n) { Invoke-Adb shell input tap $n.X $n.Y | Out-Null }
    $bOff = [bool](Wait-Until { if ((Get-FsState) -eq 'off' -and (Test-StatusBar)) { $true } } 5000)
    Add-Result 'full screen: the button turns it on and off' ($bOn -and $bOff) "on=$bOn off=$bOff"

    $layout = [IO.File]::ReadAllText($layoutFile) | ConvertFrom-Json
    $chatTab = @($layout.profiles) | Where-Object { $_.kind -eq 'chat' } | Select-Object -First 1
    if ($chatTab -and (Get-Node "profile:$($chatTab.id)")) {
        Tap-Node "profile:$($chatTab.id)" | Out-Null; Start-Sleep -Milliseconds 800
        Swipe-Keys 0.5 -500
        Add-Result 'full screen: no swipe on the chat tab (it scrolls)' ((Get-FsState) -eq 'off')
        Tap-Node 'profile:work' | Out-Null; Start-Sleep -Milliseconds 800
    } else { Add-Result 'full screen: no swipe on the chat tab' $true 'skipped: no chat tab on screen' }

    [void](Open-Settings)
    $sw = (Tap-Node 'full-swipe:true') -and [bool](Wait-Until { Get-Node 'full-swipe:false' } 3000)
    $bt = (Tap-Node 'full-button:true') -and [bool](Wait-Until { Get-Node 'full-button:false' } 3000)
    Close-Settings
    Swipe-Keys 0.5 -500
    Add-Result 'full screen: swipe and button can be turned off' ($sw -and $bt -and (Test-StatusBar) -and -not (Get-Node 'fullscreen:'))
} catch {
    Add-Result 'full screen check ran' $false $_.Exception.Message
} finally {
    [void](Open-Settings)
    if (Find-Node 'full-swipe:false') { [void](Tap-Node 'full-swipe:false') }
    if (Find-Node 'full-button:false') { [void](Tap-Node 'full-button:false') }
    Close-Settings
    if ($fsWas -eq 'on' -and (Get-FsState) -eq 'off') { $n = Get-Node 'fullscreen:off'; Invoke-Adb shell input tap $n.X $n.Y | Out-Null }
}
} while (Retry-Part) }
if (Want 'twitchcat') { Start-Part 'twitchcat'; do {
# ---------- Twitch category picker: typing in "Category (game)" shows Twitch's own names (real Twitch, read-only;
#            needs the Twitch login of this PC), "Choose…" opens the list with a search box. Nothing is saved. ----------
$u = (Invoke-RestMethod "$test/editor").url; $edBase = $u.Substring(0, $u.IndexOf('/edit')); $edSecret = $u.Substring($u.IndexOf('#') + 1)
$ask = @{ type = 'editor'; v = 1; id = 'e2e-tc'; op = 'options'; source = 'twitch.categories'; query = 'fort' } | ConvertTo-Json -Compress
$pc = Invoke-RestMethod "$edBase/edit/api/editor?locale=en" -Method Post -Headers @{ 'X-Kopche-Editor' = $edSecret } -ContentType 'application/json' -Body $ask
$names = @($pc.data.options | ForEach-Object { $_.value })
if ($names.Count -eq 0) { Add-Result 'twitch categories (needs the Twitch login)' $true 'skipped: not logged in to Twitch on this PC' }
else {
$layoutCopy = [IO.File]::ReadAllText($layoutFile)
try {
    Add-Result 'twitch categories: the PC finds them on Twitch as you type' ($names -contains 'Fortnite') (($names | Select-Object -First 4) -join ', ')
    $work = Get-Node 'profile:work'; if ($work) { Invoke-Adb shell input tap $work.X $work.Y | Out-Null; Start-Sleep -Milliseconds 800 }
    [void](Open-Settings)
    $editing = (Tap-Node 'settings:edit') -and (Wait-Until { Get-Node 'edit:banner' } 5000)
    if ($editing -and -not (Get-Node 'add:')) {
        foreach ($tabDesc in @(Get-UiNodes | ForEach-Object { $_.'content-desc' } | Where-Object { $_ -like 'profile:*' })) {
            if (Tap-Node $tabDesc) { Start-Sleep -Milliseconds 800; if (Get-Node 'add:') { break } }
        }
    }
    $form = $editing -and (Tap-In 'add:' 'edit:banner' 1500) -and (Wait-Until { Get-Node 'edit:label' } 8000) -and
            (Tap-In 'edit:action' 'editor' 1500) -and (Tap-Node 'actions:search')
    # The keyboard covers most of a landscape screen (a tap there hits its keys): put it away before tapping below it.
    function Hide-Keyboard { if (((Invoke-Adb shell dumpsys input_method) -join ' ') -match 'mInputShown=true') { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 600 } }
    if ($form) { Invoke-Adb shell input text 'twitch' | Out-Null; Start-Sleep -Milliseconds 800; Hide-Keyboard }   # the action list is long: search it
    $form = $form -and (Tap-In 'action:twitch.stream' 'actions' 1200) -and (Tap-In 'param:category' 'editor' 800)
    if ($form) { Invoke-Adb shell input text 'fort' | Out-Null }
    Start-Sleep -Milliseconds 1500   # Twitch answers in ~0.2 s after the typing stops (0.4 s)
    Hide-Keyboard                    # the suggestions sit under the box: with the keyboard up they are off screen
    # They are drawn under the box, often below the visible part of the form: Tap-In scrolls the form to them.
    $seen = if ($form) { (@(Get-UiNodes | Where-Object { $_.'content-desc' -like 'suggest:*' } | ForEach-Object { "$($_.'content-desc'.Substring(8)) $($_.bounds)" }) -join '; ') } else { 'form not reached' }
    $tapped = $form -and (Tap-In 'suggest:Fortnite' 'editor' 800)
    # The typed text sits on the field's inner node (the label is on the outer one): any node showing it will do.
    $inBox = $tapped -and (Wait-Until { Get-UiNodes | Where-Object { $_.text -eq 'Fortnite' -and $_.'content-desc' -notlike 'suggest:*' } } 3000)
    $after = @(Get-UiNodes | Where-Object { $_.'content-desc' -like 'suggest:*' }).Count   # after a pick the list goes away until you type again
    Save-Screenshot 'twitch-categories.png'
    $box = (Get-UiNodes | Where-Object { $_.text -eq 'Fortnite' } | Select-Object -First 1).text
    Add-Result 'twitch categories: the phone form suggests Twitch names while typing' ($inBox -and $after -eq 0) "seen: $seen | tapped=$tapped box='$box' left=$after"
    Hide-Keyboard
    $list = $form -and (Tap-In 'param:category:choose' 'editor' 1500) -and (Wait-Until { Get-Node 'options:search' } 5000) -and
            (Wait-Until { @(Get-UiNodes | Where-Object { $_.'content-desc' -like 'option:*' }).Count -ge 3 } 8000 400)
    Add-Result 'twitch categories: Choose… opens the list with a search box' ([bool]$list)
} catch {
    Add-Result 'twitch categories check ran' $false $_.Exception.Message
} finally {
    foreach ($open in 'options:', 'actions') { if (Get-Node $open) { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 600 } }
    if (Get-Node 'editor') { [void](Tap-In 'edit:cancel' 'editor' 600) }
    $done = Get-Node 'edit:done'; if ($done) { Invoke-Adb shell input tap $done.X $done.Y | Out-Null; Start-Sleep -Milliseconds 800 }
    Add-Result 'twitch categories: nothing was saved' ((& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $layoutCopy))
    if ((& $norm ([IO.File]::ReadAllText($layoutFile))) -ne (& $norm $layoutCopy)) { [IO.File]::WriteAllText($layoutFile, $layoutCopy) }
}
}
} while (Retry-Part) }
if (Want 'obsback') { Start-Part 'obsback'; do {
# ---------- "Put back OBS" from the tray: the newest point with OBS is offered; OBS open -> "close OBS, Try again";
#            OBS's files come back, the ones before are copied aside. Uses the real OBS folder: a test scene collection
#            file only (the person's own collections are in the point too, written back unchanged) ----------
. (Join-Path $PSScriptRoot 'dialogs.ps1')
$u = (Invoke-RestMethod "$test/editor").url; $edBase = $u.Substring(0, $u.IndexOf('/edit')); $edSecret = $u.Substring($u.IndexOf('#') + 1)
function Invoke-Backups([string]$path, $body = $null) {
    $h = @{ 'X-Kopche-Editor' = $edSecret }
    if ($null -eq $body) { return Invoke-RestMethod "$edBase/edit/api/backups$($path)?locale=en" -Headers $h }
    Invoke-RestMethod "$edBase/edit/api/backups$($path)?locale=en" -Method Post -Headers $h -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json -Compress)))
}
$obsDir = Join-Path $env:APPDATA 'obs-studio'
$obsExe = 'C:\Program Files\obs-studio\bin\64bit\obs64.exe'
$testScene = Join-Path $obsDir 'basic\scenes\Kopche_e2e_putback.json'
$agentPid = (Invoke-RestMethod "$test/process").pid
# Close OBS as a person would (its window's close); taskkill without /F asks every OBS window to close (a hidden one too).
function Close-Obs {
    Get-Process obs64 -ErrorAction SilentlyContinue | ForEach-Object { [void]$_.CloseMainWindow() }
    if (Wait-Until { -not (Get-Process obs64 -ErrorAction SilentlyContinue) } 20000 500) { return $true }
    & taskkill.exe /IM obs64.exe 2>&1 | Out-Null
    [bool](Wait-Until { -not (Get-Process obs64 -ErrorAction SilentlyContinue) } 20000 500)
}
function Start-Obs { Start-Process -FilePath $obsExe -WorkingDirectory (Split-Path $obsExe) -ArgumentList '--disable-shutdown-check' | Out-Null; [bool](Wait-Until { (Get-Process obs64 -ErrorAction SilentlyContinue).MainWindowHandle -ne 0 } 30000 500) }
function Wait-Dialog([string]$text, [int]$ms = 10000) { Wait-Until { $d = Get-ProcessDialog $agentPid; if ($d -and (Get-DialogText $d) -like "*$text*") { $d } } $ms 300 }
$obsWas = [bool](Get-Process obs64 -ErrorAction SilentlyContinue)
$tickWas = $null; $pointId = $null; $started = Get-Date
if (-not (Test-Path $obsExe) -or -not (Test-Path $obsDir)) { Add-Result 'obsback (needs OBS installed)' $true 'skipped: OBS is not installed' }
else {
try {
    $tickWas = (Invoke-Backups '').obs
    if ($obsWas) { [void](Close-Obs) }
    [IO.File]::WriteAllText($testScene, '{ "name": "Kopche e2e putback", "marker": "BEFORE", "sources": [] }')
    [void](Invoke-Backups '/obs' @{ include = $true; streamFolder = $tickWas.streamFolder })
    $p = Invoke-Backups '/save' @{ name = 'e2e put back OBS' }
    $pointId = $p.id
    [IO.File]::WriteAllText($testScene, '{ "name": "Kopche e2e putback", "marker": "CHANGED", "sources": [] }')
    $obsOpen = Start-Obs
    Start-Sleep -Seconds 3

    [void](Invoke-RestMethod "$test/tray-open?item=putback-obs" -Method Post)
    $d = Wait-Dialog 'e2e put back OBS'
    Add-Result 'obsback: the tray offers the newest backup with OBS' ([bool]$d) $(if ($d) { Get-DialogText $d })
    if ($d) { Save-DialogPicture $d (Join-Path $out 'obsback-offer.png'); [void](Invoke-DialogButton $d 'Put back this one') }
    $close = Wait-Dialog 'OBS is open'
    Add-Result 'obsback: while OBS runs it asks to close OBS first (nothing written)' ([bool]($obsOpen -and $close -and ([IO.File]::ReadAllText($testScene) -match 'CHANGED')))
    [void](Close-Obs)
    if ($close) { [void](Invoke-DialogButton $close 'Try again') }
    $done = Wait-Dialog 'OBS is back'
    Add-Result 'obsback: Try again puts OBS back' ([bool]($done -and ([IO.File]::ReadAllText($testScene) -match 'BEFORE'))) $(if ($done) { Get-DialogText $done })
    if ($done) { Save-DialogPicture $done (Join-Path $out 'obsback-done.png'); [void](Invoke-DialogButton $done 'OK') }
    $safety = Get-ChildItem $env:APPDATA -Directory -Filter 'obs-studio-before-restore-*' | Where-Object { $_.CreationTime -ge $started.AddSeconds(-2) }
    $aside = $safety | ForEach-Object { Join-Path $_.FullName 'config\basic\scenes\Kopche_e2e_putback.json' } | Where-Object { Test-Path $_ } | Select-Object -First 1
    Add-Result 'obsback: the OBS files from before are copied aside' ([bool]($aside -and ([IO.File]::ReadAllText($aside) -match 'CHANGED')))
} catch {
    Add-Result 'obsback check ran' $false $_.Exception.Message
} finally {
    foreach ($b in 1..3) { $x = Get-ProcessDialog $agentPid; if ($x) { [void](Close-Dialog $x); Start-Sleep -Milliseconds 500 } }
    Remove-Item $testScene, "$testScene.bak" -ErrorAction SilentlyContinue
    Get-ChildItem $env:APPDATA -Directory -Filter 'obs-studio-before-restore-*' | Where-Object { $_.CreationTime -ge $started.AddSeconds(-2) } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    if ($pointId) { try { [void](Invoke-Backups '/delete' @{ id = $pointId }) } catch { } }
    if ($tickWas) { try { [void](Invoke-Backups '/obs' @{ include = [bool]$tickWas.include; streamFolder = $tickWas.streamFolder }) } catch { } }
    $running = [bool](Get-Process obs64 -ErrorAction SilentlyContinue)
    if ($obsWas -and -not $running) { [void](Start-Obs) } elseif (-not $obsWas -and $running) { [void](Close-Obs) }
}
}
} while (Retry-Part) }
if (Want 'rescue') { Start-Part 'rescue'; do {
# ---------- M18: broken settings.json + layout at start-up -> moved aside, last good copies used, phone works ----------
$cfgDir = Join-Path $env:APPDATA 'Kopche'
$settingsFile = Join-Path $cfgDir 'settings.json'
$settingsCopy = [IO.File]::ReadAllText($settingsFile)
$layoutText = [IO.File]::ReadAllText($layoutFile)
$good = (Test-Path (Join-Path $cfgDir 'last-good\settings.json')) -and (Test-Path (Join-Path $cfgDir 'last-good\layouts\default.json'))
Add-Result 'running Kopche keeps quiet last good copies' $good
Start-Sleep -Milliseconds 1500   # a layout change from the part before is copied after the file watcher's short pause
# Kopche keeps a copy when it READS a file; earlier parts wrote settings.json straight to disk, so the copy can be
# older than the file: what must come back is the last good copy, not the file as it is now.
$goodSettings = if ($good) { [IO.File]::ReadAllText((Join-Path $cfgDir 'last-good\settings.json')) } else { '' }
$goodLayout = if ($good) { [IO.File]::ReadAllText((Join-Path $cfgDir 'last-good\layouts\default.json')) } else { '' }
Stop-Agent
[IO.File]::WriteAllText($settingsFile, "{`n  `"language`": `"en`"`n  `"oops`": 1`n}`n")  # missing comma: line 3
[IO.File]::WriteAllText($layoutFile, '{ "profiles": [ ')
Invoke-Adb logcat -c
$started = Start-Agent
$rs = if ($started) { @((Invoke-RestMethod "$test/health").rescued) } else { @() }
$s = $rs | Where-Object { $_.file -eq 'settings.json' } | Select-Object -First 1
$l = $rs | Where-Object { $_.file -eq 'layouts/default.json' } | Select-Object -First 1
Add-Result 'Kopche starts with a broken settings.json and a broken layout' ([bool]($started -and $s -and $l)) (($rs | ForEach-Object { $_.text }) -join ' | ')
Add-Result 'the message names the line of the mistake' ($s.line -eq 3)
$kept = $s -and $l -and (Test-Path (Join-Path $cfgDir $s.movedTo)) -and (Test-Path (Join-Path $cfgDir $l.movedTo)) -and
        ([IO.File]::ReadAllText((Join-Path $cfgDir $s.movedTo)) -match 'oops')
Add-Result 'broken files are moved aside, not deleted' ([bool]$kept) "$($s.movedTo), $($l.movedTo)"
$back = $s -and $l -and $s.from -eq 'last-good' -and $l.from -eq 'last-good' -and
        ((& $norm ([IO.File]::ReadAllText($settingsFile))) -eq (& $norm $goodSettings)) -and ((& $norm ([IO.File]::ReadAllText($layoutFile))) -eq (& $norm $goodLayout))
Add-Result 'the last good copies are put in their place' ([bool]$back)
$deck = (Wait-Connected 'usb' 20000) -and (Wait-Until { Get-KeyNode 'mic' } 8000)
Add-Result 'the phone reconnects and shows the keys' ([bool]$deck)
Save-Screenshot '18-rescued.png'
# Put everything back as it was and drop the moved-aside copies of this test.
Stop-Agent
[IO.File]::WriteAllText($settingsFile, $settingsCopy); [IO.File]::WriteAllText($layoutFile, $layoutText)
foreach ($r in $rs) { if ($r.movedTo) { Remove-Item (Join-Path $cfgDir $r.movedTo) -ErrorAction SilentlyContinue } }
Invoke-Adb logcat -c
[void](Start-Agent)
[void](Wait-Connected 'usb' 20000)
} while (Retry-Part) }

if (Want 'network') {
# ---------- Wi-Fi fallback ----------
# The Wi-Fi note waits until "Hold for Settings" is gone (Settings opened once), as for a person.
Open-Settings | Out-Null; Close-Settings
Invoke-RestMethod "$test/quit" -Method Post | Out-Null
Stop-Agent
Invoke-Adb reverse --remove-all | Out-Null
Invoke-Adb logcat -c
[void](Start-Agent @('--no-adb'))
# Cold start of the app too, so this also proves "app opened while the PC is only reachable over Wi-Fi".
Invoke-Adb shell am force-stop dev.kopche.deck | Out-Null
Invoke-Adb shell am start -n dev.kopche.deck/.MainActivity | Out-Null
$sw = [Diagnostics.Stopwatch]::StartNew()
$wifi = Wait-Connected 'wifi' 20000
Add-Result 'without USB the deck finds the PC over Wi-Fi' ([bool]$wifi) ("{0:N1} s" -f $sw.Elapsed.TotalSeconds)
$nsd = Wait-Until { (Get-Logcat) -match 'NSD found=' } 8000
Add-Result 'phone sees the PC via mDNS' ([bool]$nsd)
$note = Wait-Until { Get-Node 'note:usb' } 6000
Add-Result 'over Wi-Fi the phone shows the small "Want the cable?" note (M22)' ([bool]$note)
Save-Screenshot '3-wifi.png'

# ---------- USB comes back -> switch ----------
Invoke-Adb logcat -c
Invoke-Adb reverse "tcp:$Port" "tcp:$Port" | Out-Null
$sw.Restart()
$usb = Wait-Connected 'usb' 20000
Add-Result 'deck switches back to USB when available' ([bool]$usb) ("{0:N1} s" -f $sw.Elapsed.TotalSeconds)
Add-Result 'on USB the Wi-Fi note is gone' ([bool](Wait-Until { -not (Get-Node 'note:usb') } 5000))

# ---------- Quit -> grey, back -> reconnect ----------
Invoke-Adb logcat -c
# Measured on the phone's own clock (adb polling itself is too slow to time sub-second events).
$t0 = [double]((Invoke-Adb shell 'date +%s.%N') -join '').Trim()
Invoke-RestMethod "$test/quit" -Method Post | Out-Null
$line = Wait-Until { ((Invoke-Adb logcat -d -v epoch -s Kopche:I) -match 'CONN state=disconnected') | Select-Object -First 1 } 8000 100
$sec = if ($line -and $line.Trim() -match '^(\d+\.\d+)') { [double]$Matches[1] - $t0 } else { 99 }
Add-Result 'keys grey right after Quit (< 2 s)' ($sec -lt 2) ("{0:N2} s" -f $sec)
$off = Wait-Until { $n = Get-KeyNode 'mic'; if ($n.Desc -like '*look:offline*') { $n } } 5000
Add-Result 'key shows "offline" on screen' ([bool]$off)
Save-Screenshot '4-offline.png'
Stop-Agent
Invoke-Adb logcat -c
[void](Start-Agent)
Add-Result 'deck reconnects when the agent is back' ([bool](Wait-Connected 'usb' 15000))

# ---------- revoke -> pairing screen ----------
$dev = @(Get-Devices) | Select-Object -Last 1
Invoke-Adb logcat -c
Invoke-RestMethod "$test/revoke?deviceId=$($dev.deviceId)" -Method Post | Out-Null
$unpaired = Wait-Until { (Get-Logcat) -match 'PAIR state=unpaired reason=revoked' } 5000
Add-Result 'revoked phone goes back to pairing' ([bool]$unpaired)
$msg = Wait-Until { Get-Node 'pair:error:revoked' } 5000
Add-Result 'phone explains it was removed' ([bool]$msg)
Save-Screenshot '5-revoked.png'

}

# ---------- leave the phone paired and connected ----------
if (Want 'network') {   # the network part ended unpaired (revoke)
    Invoke-Adb logcat -c
    Open-PairingLink
    Add-Result 'pairs again' ([bool](Wait-Connected 'usb' 10000))
} else {
    # Ask the PC (a long single-part run can push the phone's "connected" log line out of logcat).
    $still = Wait-Until { @(Invoke-RestMethod "$test/sessions") | Where-Object { $_.transport -eq 'usb' } } 10000
    Add-Result 'phone still paired and connected' ([bool]$still)
}
Save-Screenshot '6-final.png'

& $micTool -Mute $micOriginal | Out-Null

# ---------- summary ----------
Write-Host ''
$results | Format-Table -AutoSize
$failed = @($results | Where-Object Result -eq 'FAIL').Count
$retried = @($results | Where-Object Result -eq 'PASS (2nd try)').Count
if ($retried) { Write-Host "$retried part(s) passed only on the second try (see the table)" -ForegroundColor Yellow }
if ($ownLayout) { [IO.File]::WriteAllText($layoutFile, $ownLayout) }   # the person's own keys back
Write-Host "Screenshots: $out"
if ($failed) { Write-Host "$failed check(s) failed" -ForegroundColor Red; exit 1 }
Write-Host 'ALL PASSED' -ForegroundColor Green
