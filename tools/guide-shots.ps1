<#
.SYNOPSIS
  Takes the user guide's screenshots (docs/guide/<lang>/img) from a clean demo setup, never from the person's own keys.
  Windows PowerShell 5.1 compatible.

  - Starts the debug agent with its own fresh settings folder and --demo (fake song, no OBS, PC name "My PC",
    dry run: pressing keys changes nothing on this PC). Adds a few live tiles through the PC editor API.
  - Phone (adb serial from -Serial or tools\e2e.local.json): app cleared, language set per guide language, paired with
    the demo agent, full screen; screenshots of the "Hold for Settings" hint, the deck, settings, edit mode, key form, tabs, Save restore point, the chat tab (made-up chat).
  - PC editor in a hidden browser: overview + a key form with steps + the Restore points list.
  - At the end the phone is paired again with the normal agent (same as tools\e2e.ps1), which keeps running.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\guide-shots.ps1                 # en, bg, ru
  powershell -ExecutionPolicy Bypass -File tools\guide-shots.ps1 -Lang en -SkipBuild
#>
param(
    [string]$Serial = '',
    [string[]]$Lang = @('en', 'bg', 'ru'),
    [switch]$SkipBuild,
    [switch]$SkipObs   # leave OBS alone (no "Keep things off stream" pictures)
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Serial) { $Serial = (Get-Content (Join-Path $PSScriptRoot 'e2e.local.json') -Raw | ConvertFrom-Json).serial }
$agentDir = Join-Path $root 'agent\src\Kopche.Agent\bin\Debug\net10.0-windows10.0.19041.0'
$agentExe = Join-Path $agentDir 'Kopche.Agent.exe'
$apk = Join-Path $root 'android\app\build\outputs\apk\debug\app-debug.apk'
$demoDir = Join-Path $root 'artifacts\guide-demo'
$test = 'http://127.0.0.1:48201/test'
$pkg = 'dev.kopche.deck'
Add-Type -AssemblyName System.Drawing
. (Join-Path $PSScriptRoot 'cdp.ps1')
. (Join-Path $PSScriptRoot 'dialogs.ps1')

$adb = (Get-Command adb -ErrorAction SilentlyContinue).Source
if (-not $adb) { $adb = Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe' }
function Invoke-Adb { $ErrorActionPreference = 'Continue'; & $adb -s $Serial @args 2>&1 | ForEach-Object { "$_" } }
function Wait-Until([scriptblock]$cond, [int]$timeoutMs = 8000, [int]$stepMs = 250) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) { try { $r = & $cond; if ($r) { return $r } } catch { }; Start-Sleep -Milliseconds $stepMs }
    $null
}
function Get-Node([string]$prefix) {
    Invoke-Adb shell uiautomator dump /sdcard/kopche-ui.xml | Out-Null
    [xml]$xml = (& $adb -s $Serial exec-out cat /sdcard/kopche-ui.xml) -join ''
    $n = $xml.SelectNodes('//node') | Where-Object { $_.'content-desc' -like "$prefix*" -and $_.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]' -and [int]$Matches[3] -gt [int]$Matches[1] } | Select-Object -First 1
    if (-not $n -or $n.bounds -notmatch '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') { return $null }
    [pscustomobject]@{ X = [int](([int]$Matches[1] + [int]$Matches[3]) / 2); Y = [int](([int]$Matches[2] + [int]$Matches[4]) / 2) }
}
function Tap([string]$prefix, [int]$waitMs = 800) {
    $n = Wait-Until { Get-Node $prefix } 6000
    if (-not $n) { throw "not on screen: $prefix" }
    Invoke-Adb shell input tap $n.X $n.Y | Out-Null; Start-Sleep -Milliseconds $waitMs
}
function Tap-Scroll([string]$prefix, [string]$container, [int]$waitMs = 800) {  # scrolls a list until the control shows
    for ($i = 0; $i -lt 20; $i++) {   # down first, then back up (the list may already be scrolled past it)
        $n = Get-Node $prefix
        if ($n) { Invoke-Adb shell input tap $n.X $n.Y | Out-Null; Start-Sleep -Milliseconds $waitMs; return }
        $c = Get-Node $container
        $dy = if ($i -lt 10) { 250 } else { -250 }
        if ($c) { Invoke-Adb shell input swipe $c.X ($c.Y + $dy) $c.X ($c.Y - $dy) 300 | Out-Null }
        Start-Sleep -Milliseconds 700
    }
    throw "not found: $prefix"
}
function Hold([string]$prefix) {
    $n = Wait-Until { Get-Node $prefix } 6000
    Invoke-Adb shell input swipe $n.X $n.Y $n.X $n.Y 900 | Out-Null; Start-Sleep -Milliseconds 900
}

# Phone screenshot → cropped (system bars, when given) and scaled to at most 1400 px wide.
function Save-Phone([string]$file, [switch]$Pair, [switch]$TopBar, [switch]$Full) {  # -Full: full screen is on (no status bar to cut)
    $raw = "$file.raw.png"
    cmd /c "`"$adb`" -s $Serial exec-out screencap -p > `"$raw`""
    $top = 0; $right = 0; $bottom = 0
    if ($TopBar) {  # just the deck's top bar and the first keys under it (status bar cut off)
        $i = [Drawing.Image]::FromFile($raw); $h = $i.Height; $i.Dispose()
        $top = if ($Full) { 0 } else { 130 }; $bottom = [math]::Max(0, $h - $top - 560)
    }
    if ($Pair) {  # status bar, nav bar and everything from the list of found PCs (it shows the network address) down
        $i = [Drawing.Image]::FromFile($raw); $land = $i.Width -gt $i.Height; $i.Dispose()
        if ($land) { $top = 130; $right = 380; $bottom = 430 } else { $top = 130; $bottom = 1500 }
    }
    Save-Scaled $raw $file $top $right $bottom
    Remove-Item $raw
}
function Save-Scaled([string]$src, [string]$dest, [int]$top = 0, [int]$right = 0, [int]$bottom = 0) {
    $img = [Drawing.Image]::FromFile($src)
    try {
        $w = $img.Width - $right; $h = $img.Height - $top - $bottom
        $scale = [math]::Min(1.0, 1400.0 / $w)
        $bmp = New-Object Drawing.Bitmap ([int]($w * $scale)), ([int]($h * $scale))
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = 'HighQualityBicubic'
        $g.DrawImage($img, (New-Object Drawing.Rectangle 0, 0, $bmp.Width, $bmp.Height), (New-Object Drawing.Rectangle 0, $top, $w, $h), 'Pixel')
        $g.Dispose(); $bmp.Save($dest, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    } finally { $img.Dispose() }
}

function Stop-Agent { Get-Process Kopche.Agent -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 800 }
function Start-Agent([string[]]$extra) {
    Start-Process -FilePath $agentExe -ArgumentList (@('--test', '--no-autostart') + $extra) -WorkingDirectory $agentDir | Out-Null
    if (-not (Wait-Until { (Invoke-RestMethod "$test/health").ok } 20000)) { throw 'agent did not start' }
}
function Pair-Phone {
    Invoke-Adb shell pm clear $pkg | Out-Null
    Invoke-Adb shell am start -n "$pkg/.MainActivity" | Out-Null
    [void](Wait-Until { Get-Node 'pair:scan' } 10000)
    $uri = (Invoke-RestMethod "$test/pairing" -Method Post).uri
    Invoke-Adb shell "am start -a android.intent.action.VIEW -d '$uri' $pkg" | Out-Null
    if (-not (Wait-Until { Get-Node 'key:' } 20000)) { throw 'phone did not connect' }
}
function Invoke-Editor($url, [hashtable]$msg) {
    $secret = $url.Split('#')[1]; $base = $url.Split('/')[0..2] -join '/'
    $body = $msg + @{ type = 'editor'; v = 1; id = "g-$([guid]::NewGuid().ToString('N').Substring(0, 6))" } | ConvertTo-Json -Depth 8 -Compress
    Invoke-RestMethod "$base/edit/api/editor" -Method Post -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType 'application/json' -Headers @{ 'X-Kopche-Editor' = $secret }
}

# ---------- build + demo agent ----------
Stop-Agent
if (-not $SkipBuild) {
    & dotnet build (Join-Path $root 'agent\src\Kopche.Agent') -c Debug --nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'agent build failed' }
    if (-not $env:JAVA_HOME) { $env:JAVA_HOME = 'C:\Program Files\Android\Android Studio\jbr' }
    Push-Location (Join-Path $root 'android'); & .\gradlew.bat assembleDebug -q --console=plain; $code = $LASTEXITCODE; Pop-Location
    if ($code -ne 0) { throw 'app build failed' }
    Invoke-Adb install -r $apk | Out-Null
}
Remove-Item -Recurse -Force $demoDir -ErrorAction SilentlyContinue
Start-Agent @('--config', "`"$demoDir`"", '--demo')
$editorUrl = (Invoke-RestMethod "$test/editor").url
# Live tiles in the free squares of the first page (the phone battery tile follows once the phone is paired).
$tileIds = @{}
$tileNames = @{  # the tile names in each guide language
    bg = @{ Clock = 'Часовник'; Timer = 'Таймер'; Counter = 'Брояч'; CPU = 'Процесор'; Battery = 'Батерия' }
    ru = @{ Clock = 'Часы'; Timer = 'Таймер'; Counter = 'Счётчик'; CPU = 'Процессор'; Battery = 'Батарея' }
}
foreach ($k in @(
    @{ label = 'Clock'; icon = 'schedule'; action = @{ do = 'tile.clock' } },
    @{ label = 'Timer'; icon = 'timer'; action = @{ do = 'timer.toggle'; minutes = 5 } },
    @{ label = 'Counter'; icon = 'add_circle'; action = @{ do = 'counter.add' } },
    @{ label = 'CPU'; icon = 'memory'; action = @{ do = 'tile.pc'; show = 'cpu' } })) {
    $r = Invoke-Editor $editorUrl @{ op = 'add'; profileId = 'work'; pageId = 'p1'; key = $k }
    if ($r.ok) { $tileIds[$k.label] = $r.data.keyId } else { Write-Warning "tile $($k.label): $($r.error.message)" }
}
$oldLocales = ((Invoke-Adb shell cmd locale get-app-locales $pkg) -join '') -replace '.*\[(.*)\].*', '$1'
function Set-PhoneLanguage([string]$l) {
    Invoke-Adb shell cmd locale set-app-locales $pkg --locales $l | Out-Null
    Invoke-Adb shell am force-stop $pkg | Out-Null
    Invoke-Adb shell input keyevent KEYCODE_WAKEUP | Out-Null
    Invoke-Adb shell am start -n "$pkg/.MainActivity" | Out-Null
}
function Image-Dir([string]$l) { $d = Join-Path $root "docs\guide\$l\img"; New-Item -ItemType Directory -Force $d | Out-Null; $d }

# ---- 1. the pairing screen in each language (unpaired app); cut above the PC's network address ----
Invoke-Adb shell pm clear $pkg | Out-Null
foreach ($l in $Lang) {
    Set-PhoneLanguage $l
    [void](Wait-Until { Get-Node 'pair:scan' } 10000); Start-Sleep 2
    Save-Phone (Join-Path (Image-Dir $l) 'phone-pair.png') -Pair
}

# ---- 2. pair once, full screen (no system bars in the pictures), add the phone battery tile ----
$uri = (Invoke-RestMethod "$test/pairing" -Method Post).uri
Invoke-Adb shell "am start -a android.intent.action.VIEW -d '$uri' $pkg" | Out-Null
if (-not (Wait-Until { Get-Node 'key:mic' } 20000)) { throw 'phone did not connect to the demo agent' }
$deviceId = @(Invoke-RestMethod "$test/devices" | ForEach-Object { $_ })[-1].deviceId
$r = Invoke-Editor $editorUrl @{ op = 'add'; profileId = 'work'; pageId = 'p1'; key = @{ label = 'Battery'; icon = 'battery_full'; action = @{ do = 'tile.battery'; phone = $deviceId } } }
if ($r.ok) { $tileIds['Battery'] = $r.data.keyId } else { Write-Warning "battery tile: $($r.error.message)" }
# Restore points for the backups page: the tile changes above made an automatic "Before editing" point; add a named one.
function Invoke-Backups($url, [string]$path, $body) {
    $secret = $url.Split('#')[1]; $base = $url.Split('/')[0..2] -join '/'
    Invoke-RestMethod "$base/edit/api/backups$path" -Method Post -Body ([Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json -Compress))) -ContentType 'application/json' -Headers @{ 'X-Kopche-Editor' = $secret }
}
Start-Sleep 3   # the automatic point is made 1.5 s after the last change
$namedPoint = (Invoke-Backups $editorUrl '/save' @{ name = 'Before the tournament' }).id
$pointNames = @{ en = 'Before the tournament'; bg = 'Преди турнира'; ru = 'Перед турниром' }
# "Hold for Settings" shows until Settings opens once: picture it in each language first. The Hold below opens
# Settings, so every other deck picture is without it (as people see it from then on).
foreach ($l in $Lang) {
    Set-PhoneLanguage $l
    if (-not (Wait-Until { Get-Node 'hint:settings' } 20000)) { throw "no settings hint ($l)" }
    Start-Sleep 2
    Save-Phone (Join-Path (Image-Dir $l) 'phone-hint.png') -TopBar
}
Hold 'status:'
Tap-Scroll 'dedicated-full:false' 'settings'
Invoke-Adb shell input keyevent 4 | Out-Null

foreach ($l in $Lang) {
    $img = Image-Dir $l
    Write-Host "== $l"
    foreach ($name in @($tileIds.Keys)) {
        $label = if ($tileNames[$l]) { $tileNames[$l][$name] } else { $name }
        [void](Invoke-Editor $editorUrl @{ op = 'update'; keyId = $tileIds[$name]; key = @{ label = $label } })
    }
    Set-PhoneLanguage $l
    if (-not (Wait-Until { Get-Node 'key:mic' } 20000)) { throw "deck did not come back ($l)" }
    Start-Sleep 2
    Save-Phone (Join-Path $img 'phone-deck.png')
    Save-Phone (Join-Path $img 'phone-fullscreen.png') -TopBar -Full   # M31: the full screen button next to the gear
    Hold 'status:'; Start-Sleep 1
    Save-Phone (Join-Path $img 'phone-settings.png')
    Tap-Scroll 'settings:edit' 'settings' 1200
    Save-Phone (Join-Path $img 'phone-edit.png')
    Tap 'key:mic ' 1500
    Save-Phone (Join-Path $img 'phone-key-form.png')
    Tap-Scroll 'edit:cancel' 'editor'
    # M33: a name too long for the key -> the form says so in orange (the demo Mic key gets a long name for a moment).
    $demoLayout = Join-Path $demoDir 'layouts\default.json'; $layoutBefore = [IO.File]::ReadAllText($demoLayout)
    $longName = @{ en = 'Microphone for meetings and calls'; bg = 'Микрофон за срещи и разговори'; ru = 'Микрофон для встреч и звонков' }[$l]
    [void](Invoke-Editor $editorUrl @{ op = 'update'; keyId = 'mic'; key = @{ label = $longName } })
    Start-Sleep 2
    Tap 'key:mic ' 1500
    if (-not (Wait-Until { Get-Node 'edit:name-cut' } 5000)) { throw "long-name note not shown ($l)" }
    Save-Phone (Join-Path $img 'phone-long-name.png')
    Tap-Scroll 'edit:cancel' 'editor'
    [IO.File]::WriteAllText($demoLayout, $layoutBefore)
    if (-not (Wait-Until { Get-Node 'key:mic' } 10000)) { throw "deck did not come back after the long name ($l)" }
    Start-Sleep 2
    Tap 'edit:tabs' 1200
    Save-Phone (Join-Path $img 'phone-tabs.png')
    Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 800
    Tap 'edit:done'
    # Settings -> Save restore point (the dialog with its optional name)
    Hold 'status:'; Start-Sleep 1
    Tap-Scroll 'settings:restore-point' 'settings' 1200
    Save-Phone (Join-Path $img 'phone-restore-point.png')
    Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 800
    [void](Invoke-Backups $editorUrl '/rename' @{ id = $namedPoint; name = $pointNames[$l] })

    # ---- PC editor (the phone's model name is shown as just "Phone") ----
    $url = $editorUrl -replace '/edit(\?lang=[a-z]+)?#', "/edit?lang=$l#"
    $b = Start-Browser $url (Join-Path $env:TEMP 'kopche-guide-browser')
    try {
        $plain = 'for (let i = 0; i < 50 && !document.querySelector("#grid-view [data-key]"); i++) await new Promise(r => setTimeout(r, 200));' +
            # The page redraws the list every second: keep renaming.
            'const plain = () => document.querySelectorAll("select option").forEach(o => { if (!o.textContent.startsWith("Phone ")) o.textContent = o.textContent.replace(/^.*?(\(\d+×\d+\))/, "Phone $1"); });' +
            'plain(); setInterval(plain, 20); await new Promise(r => setTimeout(r, 300)); return true;'
        [void](Invoke-Js $b $plain)
        Start-Sleep 1
        Save-BrowserShot $b (Join-Path $img 'pc-editor.png')
        [void](Invoke-Js $b 'document.querySelector("#grid-view [data-key=start_work]").click(); await new Promise(r => setTimeout(r, 1200)); return true;')
        Save-BrowserShot $b (Join-Path $img 'pc-key-form.png')
        # M34: tab menu -> "Opens when…" on the second tab (the demo's "running now" list is fixed: Discord, Fortnite, Chrome, OBS)
        [void](Invoke-Js $b 'document.querySelector("#cancel").click(); const t = document.querySelectorAll("#profiles button:not(.add)")[1], r = t.getBoundingClientRect(); t.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, cancelable: true, clientX: r.x + 5, clientY: r.y + 5 })); document.getElementById("tab-apps-item").click(); for (let i = 0; i < 30 && !document.querySelector("#tab-apps .run"); i++) await new Promise(r => setTimeout(r, 200)); await new Promise(r => setTimeout(r, 400)); return true;')
        Save-BrowserShot $b (Join-Path $img 'pc-tab-apps.png')
        [void](Invoke-Js $b 'document.getElementById("tab-apps-cancel").click(); return true;')
        [void](Invoke-Js $b 'document.querySelector("#cancel").click(); document.querySelector("#bk-btn").click(); for (let i = 0; i < 30 && !document.querySelector("#bk-list .point"); i++) await new Promise(r => setTimeout(r, 200)); await new Promise(r => setTimeout(r, 400)); return true;')
        Save-BrowserShot $b (Join-Path $img 'pc-restore-points.png')
        # M21: Import -> "Add to mine" with the demo's own export (every tab name is taken, so the result would say "(2)")
        [void](Invoke-Js $b 'const h = { "X-Kopche-Editor": SECRET }; const z = await (await fetch(`/edit/api/backups/export?locale=${LANG}`, { method: "POST", headers: h })).arrayBuffer(); const r = await (await fetch(`/edit/api/backups/open?locale=${LANG}`, { method: "POST", headers: h, body: z })).json(); showImportChoice(r); showImportTabs(r); const k = document.querySelectorAll("[data-imp-key]"); if (k.length > 2) k[2].checked = false; const g = document.querySelectorAll("[data-imp-tab]"); if (g.length > 1) { g[g.length - 1].checked = false; g[g.length - 1].dispatchEvent(new Event("change")); } document.querySelector("#bk-import-box").scrollIntoView(); await new Promise(r => setTimeout(r, 500)); return true;')
        Save-BrowserShot $b (Join-Path $img 'pc-import-add.png')
        [void](Invoke-Js $b 'closeImport(); return true;')
    } finally { Stop-Browser $b }
}

# ---- 3b. Settings page + tray menu, in each language: the language is set on the Settings page and Kopche restarted
#          (the same Restart Kopche people use), so the tray speaks it too. "Press keys" on, to show a switch that is on.
function Invoke-Settings($url, $body) {
    $secret = $url.Split('#')[1]; $base = $url.Split('/')[0..2] -join '/'
    Invoke-RestMethod "$base/edit/api/settings?locale=en" -Method Post -Body ([Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json -Compress))) -ContentType 'application/json' -Headers @{ 'X-Kopche-Editor' = $secret }
}
[void](Invoke-Settings $editorUrl @{ risky = @{ id = 'keys.send'; on = $true } })
# Tray → Backups → Put back OBS…: a restore point saved by hand with "Include OBS scenes and settings" on (demo folder only).
function Invoke-DemoBackups([string]$path, $body) {
    $secret = $editorUrl.Split('#')[1]; $base = $editorUrl.Split('/')[0..2] -join '/'
    Invoke-RestMethod "$base/edit/api/backups$path" -Method Post -Body ([Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json -Compress))) -ContentType 'application/json' -Headers @{ 'X-Kopche-Editor' = $secret }
}
$obsPoint = $null
if (Test-Path (Join-Path $env:APPDATA 'obs-studio')) {
    [void](Invoke-DemoBackups '/obs' @{ include = $true })
    $obsPoint = (Invoke-DemoBackups '/save' @{}).id
}
$plainPhone = 'for (let i = 0; i < 50 && !document.querySelector("#grid-view [data-key]"); i++) await new Promise(r => setTimeout(r, 200));' +
    'const plain = () => document.querySelectorAll("select option").forEach(o => { if (!o.textContent.startsWith("Phone ")) o.textContent = o.textContent.replace(/^.*?(\(\d+×\d+\))/, "Phone $1"); });' +
    'plain(); setInterval(plain, 20); await new Promise(r => setTimeout(r, 300)); return true;'
foreach ($l in $Lang) {
    $img = Image-Dir $l
    foreach ($name in @($tileIds.Keys)) {   # tile names in this language, as in the pictures above
        $label = if ($tileNames[$l]) { $tileNames[$l][$name] } else { $name }
        [void](Invoke-Editor $editorUrl @{ op = 'update'; keyId = $tileIds[$name]; key = @{ label = $label } })
    }
    [void](Invoke-Settings $editorUrl @{ language = $l })
    [void](Invoke-RestMethod "$test/dry-run?on=false" -Method Post)   # the picture shows the tick as people have it
    $old = (Invoke-RestMethod "$test/process").pid
    [void](Invoke-RestMethod "$test/restart" -Method Post)
    if (-not (Wait-Until { (Invoke-RestMethod "$test/process").pid -ne $old } 30000 500)) { throw "Kopche did not restart ($l)" }
    [void](Wait-Until { @(Invoke-RestMethod "$test/sessions").Count -gt 0 } 15000 500)   # the phone is back: "1 deck connected"
    [void](Invoke-RestMethod "$test/dry-run?on=false" -Method Post)
    $trayPic = "$test/tray-picture?path=$([uri]::EscapeDataString((Join-Path $img 'pc-tray-menu.png')))"
    if (-not (Wait-Until { (Invoke-RestMethod $trayPic -Method Post).ok } 15000 500)) { throw "no tray picture ($l)" }   # the tray icon comes a moment after the server
    if ($obsPoint) {
        $agentPid = (Invoke-RestMethod "$test/process").pid
        [void](Invoke-RestMethod "$test/tray-open?item=putback-obs" -Method Post)
        $d = Wait-Until { Get-ProcessDialog $agentPid } 10000 300
        if (-not $d) { throw "no Put back OBS dialog ($l)" }
        Start-Sleep -Milliseconds 600
        Save-DialogPicture $d (Join-Path $img 'pc-obs-putback.png')
        [void](Close-Dialog $d)
    }
    [void](Invoke-RestMethod "$test/dry-run?on=true" -Method Post)
    $url = $editorUrl -replace '/edit(\?lang=[a-z]+)?#', "/edit?lang=$l&view=settings#"
    $b = Start-Browser $url (Join-Path $env:TEMP 'kopche-guide-browser')
    try {
        [void](Invoke-Js $b $plainPhone)   # the phone is shown as just "Phone", as in the other pictures
        [void](Invoke-Js $b 'for (let i = 0; i < 50 && document.querySelectorAll("#set-risky .risky").length < 6; i++) await new Promise(r => setTimeout(r, 200)); await document.fonts.ready; await new Promise(r => setTimeout(r, 600)); return true;')
        Save-BrowserShot $b (Join-Path $img 'pc-settings.png')
        # M22: the USB cable part, as on a PC without adb (the page is told "missing", so no folder path is shown)
        [void](Invoke-Js $b 'drawUsb({ status: "missing", terms: "https://developer.android.com/studio/releases/platform-tools" }); document.querySelector("#set-usb-title").scrollIntoView(); await new Promise(r => setTimeout(r, 400)); return true;')
        Save-BrowserShot $b (Join-Path $img 'pc-usb.png')
    } finally { Stop-Browser $b }
}
[void](Invoke-Settings $editorUrl @{ language = 'auto' })   # the demo setup as it was (used from the next start)
if ($obsPoint) { [void](Invoke-DemoBackups '/delete' @{ id = $obsPoint }); [void](Invoke-DemoBackups '/obs' @{ include = $false }) }

# ---- 5. M22: the "Connected over Wi-Fi" note: the cable route is taken away, the deck finds the PC over Wi-Fi ----
$reverses = @(Invoke-Adb reverse --list | ForEach-Object { if ($_ -match '(tcp:\d+)\s+(tcp:\d+)') { ,@($Matches[1], $Matches[2]) } })
try {
    Invoke-Adb reverse --remove-all | Out-Null
    foreach ($l in $Lang) {
        foreach ($name in @($tileIds.Keys)) {   # tile names in this language
            $label = if ($tileNames[$l]) { $tileNames[$l][$name] } else { $name }
            [void](Invoke-Editor $editorUrl @{ op = 'update'; keyId = $tileIds[$name]; key = @{ label = $label } })
        }
        Set-PhoneLanguage $l
        if (-not (Wait-Until { Get-Node 'note:usb' } 30000 700)) { Write-Warning "no Wi-Fi note ($l)"; continue }
        Start-Sleep 1
        Save-Phone (Join-Path (Image-Dir $l) 'phone-usb-note.png')
    }
} finally {
    foreach ($r in $reverses) { Invoke-Adb reverse $r[0] $r[1] | Out-Null }
}

# ---- 6. M27: the chat tab with a made-up chat (no real Twitch), and the PC Settings page's Chat part ----
$chatLines = @{
    en = @{ a = 'Kappa that was so close!'; b = 'What keyboard do you use?'; c = 'gg wp'; d = 'love the streams'; e = 'is cheering' }
    bg = @{ a = 'Kappa на косъм беше!'; b = 'Каква клавиатура ползвате?'; c = 'Браво, добра игра'; d = 'обичам стриймовете'; e = 'ръкопляска' }
    ru = @{ a = 'Kappa было на волоске!'; b = 'Какая у вас клавиатура?'; c = 'gg, хорошая игра'; d = 'обожаю стримы'; e = 'аплодирует' }
}
function Send-Chat($body) {
    Invoke-RestMethod "$test/chat" -Method Post -Body ([Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json -Compress))) -ContentType 'application/json' | Out-Null
}
try {
    [void](Invoke-RestMethod "$test/chat/fake" -Method Post)
    [void](Invoke-Settings $editorUrl @{ chat = @{ twitch = 'my_channel' } })
    $chatTab = (Invoke-Editor $editorUrl @{ op = 'profile-add'; name = ''; kind = 'chat' }).data.profileId
    foreach ($l in $Lang) {
        $img = Image-Dir $l
        foreach ($name in @($tileIds.Keys)) {   # tile names in this language (the PC picture shows them)
            $label = if ($tileNames[$l]) { $tileNames[$l][$name] } else { $name }
            [void](Invoke-Editor $editorUrl @{ op = 'update'; keyId = $tileIds[$name]; key = @{ label = $label } })
        }
        $t = $chatLines[$l]
        Send-Chat @{ raw = ':tmi.twitch.tv CLEARCHAT #my_channel' }   # this language's lines only
        Send-Chat @{ user = 'Mia_Plays'; color = '#FF69B4'; text = $t.a; emotes = '25:0-4' }
        Send-Chat @{ user = 'NightOwl'; text = $t.b }
        Send-Chat @{ user = 'sk8r_tom'; color = '#1E90FF'; text = $t.c }
        $sys = 'Leo_77 subscribed for 6 months!' -replace ' ', '\s'
        Send-Chat @{ raw = "@display-name=Leo_77;login=leo_77;msg-id=resub;system-msg=$sys;id=g-sub-$l;tmi-sent-ts=1 :tmi.twitch.tv USERNOTICE #my_channel :$($t.d)" }
        Send-Chat @{ user = 'Grandpa_Gamer'; color = '#9ACD32'; text = $t.e; me = $true }
        Set-PhoneLanguage $l
        if (-not (Wait-Until { Get-Node "profile:$chatTab" } 20000)) { Write-Warning "no chat tab ($l)"; continue }
        Tap "profile:$chatTab" 1000
        if (-not (Wait-Until { Get-Node 'chat status:live lines:5' } 10000)) { Write-Warning "chat not shown ($l)" }
        Start-Sleep 2   # the emote picture
        Save-Phone (Join-Path $img 'phone-chat.png')

        $url = $editorUrl -replace '/edit(\?lang=[a-z]+)?#', "/edit?lang=$l&view=settings#"
        $b = Start-Browser $url (Join-Path $env:TEMP 'kopche-guide-browser')
        try {
            [void](Invoke-Js $b $plainPhone)
            [void](Invoke-Js $b 'for (let i = 0; i < 50 && !document.querySelector("#set-chat-status"); i++) await new Promise(r => setTimeout(r, 200)); drawUsb({ status: "missing", terms: "https://developer.android.com/studio/releases/platform-tools" }); document.querySelector("#set-chat-title").scrollIntoView(); await document.fonts.ready; await new Promise(r => setTimeout(r, 500)); return true;')
            Save-BrowserShot $b (Join-Path $img 'pc-chat-settings.png')
        } finally { Stop-Browser $b }
    }
} catch { Write-Warning "Chat pictures: $($_.Exception.Message)" }
finally {
    if ($chatTab) { [void](Invoke-Editor $editorUrl @{ op = 'profile-delete'; profileId = $chatTab }) }
    [void](Invoke-Settings $editorUrl @{ chat = @{ twitch = '' } })
}

# ---- 4. "Keep things off stream": the same demo with OBS on its test scene collection (tools\obs-test.mjs) ----
$obsTool = Join-Path $PSScriptRoot 'obs-test.mjs'
$privNames = @{
    en = @('Private', 'Private chat', 'Work call', 'Cough', 'Stream hears', 'Talk', 'Cam on stream', 'Camera', 'Party')
    bg = @('Лично', 'Личен разговор', 'Служебен', 'Кашлица', 'Стриймът чува', 'Разговор', 'Камера стрийм', 'Камера', 'Отбор')
    ru = @('Лично', 'Личный разговор', 'Рабочий звонок', 'Кашель', 'Стрим слышит', 'Разговор', 'Камера в стриме', 'Камера', 'Команда')
}
if ($SkipObs) { Write-Host '-SkipObs: no Private pictures' }
elseif (-not (Get-Process obs64 -ErrorAction SilentlyContinue)) { Write-Warning 'OBS is not running: no Private pictures' }
else {
    $null = node $obsTool setup
    Stop-Agent
    Start-Agent @('--config', "`"$demoDir`"", '--demo-obs')
    $editorUrl = (Invoke-RestMethod "$test/editor").url
    try {
        if (-not (Wait-Until { (Invoke-Editor $editorUrl @{ op = 'section'; source = 'obs.sources' }).data.sources | Where-Object { $_.name -eq 'Test mic' } } 20000)) { throw 'OBS test sources not seen' }
        foreach ($p in @(@('mic', 'Test mic'), @('discord', 'Test Discord'), @('game', 'Test game'), @('music', 'Test music'), @('camera', 'Test camera'), @('overlay', 'Private sign'))) {
            [void](Invoke-Editor $editorUrl @{ op = 'section-change'; source = 'obs.sources'; change = @{ action = 'set'; slot = $p[0]; source = $p[1] } })
        }
        [void](Invoke-Editor $editorUrl @{ op = 'section-change'; source = 'obs.scenes'; change = @{ action = 'set'; slot = 'brb'; scene = 'BRB' } })
        $privTab = (Invoke-Editor $editorUrl @{ op = 'profile-add'; name = 'Private'; icon = 'visibility_off' }).data.profileId
        [void](Invoke-Editor $editorUrl @{ op = 'profile-update'; profileId = $privTab; index = 0 })
        $privIds = @()
        foreach ($k in @(@{ icon = 'voice_over_off'; action = @{ do = 'obs.private.chat' } }, @{ icon = 'work'; action = @{ do = 'obs.private.call' } },
                         @{ icon = 'front_hand'; action = @{ do = 'obs.private.hold' } }, @{ icon = 'hearing'; action = @{ do = 'obs.stream.hears' } },
                         # M30 stream keys (not tapped here: "Camera for all apps" would switch the real Windows camera)
                         @{ icon = 'record_voice_over'; action = @{ do = 'obs.private.talk' } }, @{ icon = 'videocam'; action = @{ do = 'obs.camera' } },
                         @{ icon = 'photo_camera'; action = @{ do = 'system.camera' } },
                         # M32 Game push-to-talk: the demo's own copy sees "Fortnite" in front and sends no key
                         @{ icon = 'mic'; action = @{ do = 'game.ptt' } })) {
            $privIds += (Invoke-Editor $editorUrl @{ op = 'add'; profileId = $privTab; pageId = 'p1'; key = ($k + @{ label = 'x' }) }).data.keyId
        }
        foreach ($l in $Lang) {
            $img = Image-Dir $l; $n = $privNames[$l]
            [void](Invoke-Editor $editorUrl @{ op = 'profile-update'; profileId = $privTab; name = $n[0] })
            for ($i = 0; $i -lt $privIds.Count; $i++) { [void](Invoke-Editor $editorUrl @{ op = 'update'; keyId = $privIds[$i]; key = @{ label = $n[$i + 1] } }) }
            Set-PhoneLanguage $l
            # Open the Private tab (the phone may come back on another tab, e.g. the chat tab of section 6).
            if (-not (Wait-Until { Get-Node "key:$($privIds[3]) " } 6000)) {
                if (Wait-Until { Get-Node "profile:$privTab" } 15000) { Tap "profile:$privTab" 1200 }
            }
            if (-not (Wait-Until { Get-Node "key:$($privIds[3]) " } 20000)) { throw "Private tab not on the phone ($l)" }
            Start-Sleep 1
            Tap "key:$($privIds[0]) " 2500   # Private chat on: OBS test collection only
            Save-Phone (Join-Path $img 'phone-private.png')
            Tap "key:$($privIds[0]) " 2000   # and off again
            # M23: OBS setup -> Program sounds for the stream (the "running now" list is a fixed demo one); nothing is created
            Hold 'status:'; Start-Sleep 1
            Tap-Scroll 'settings:obs' 'settings' 1500
            Tap-Scroll 'app-sounds:open' 'obs-scenes' 1500
            [void](Wait-Until { Get-Node 'app:Discord.exe' } 15000)   # the list loads from OBS first ("Loading…")
            Tap 'app:Discord.exe' 400; Tap 'app:Spotify.exe' 600
            Save-Phone (Join-Path $img 'phone-app-sounds.png')
            # Back closes one window at a time; stop as soon as the deck shows (one Back too many would leave the app).
            for ($k = 0; $k -lt 3 -and -not (Get-Node "key:$($privIds[3]) "); $k++) { Invoke-Adb shell input keyevent 4 | Out-Null; Start-Sleep -Milliseconds 1000 }
            Invoke-Adb shell am start -n "$pkg/.MainActivity" | Out-Null   # in case it did
            if (-not (Wait-Until { Get-Node "key:$($privIds[3]) " } 8000)) { throw "deck did not come back after the Program sounds picture ($l)" }
            # M32 (after Program sounds: the taps must not come before that window): Party (Game push-to-talk) on = green; Talk on = Party waits (amber, pause badge); both off again
            Tap "key:$($privIds[7]) " 2000
            Save-Phone (Join-Path $img 'phone-game-ptt.png')
            Tap "key:$($privIds[4]) " 2500
            Save-Phone (Join-Path $img 'phone-game-ptt-talk.png')
            Tap "key:$($privIds[4]) " 2000
            Tap "key:$($privIds[7]) " 1500
            $url = $editorUrl -replace '/edit(\?lang=[a-z]+)?#', "/edit?lang=$l#"
            $b = Start-Browser $url (Join-Path $env:TEMP 'kopche-guide-browser')
            try {
                [void](Invoke-Js $b $plain)
                [void](Invoke-Js $b 'for (let i = 0; i < 50 && document.querySelector("#obs-btn").hidden; i++) await new Promise(r => setTimeout(r, 200)); document.querySelector("#obs-btn").click(); for (let i = 0; i < 30 && !document.querySelector("#obs-src .slot"); i++) await new Promise(r => setTimeout(r, 200)); document.querySelector("#obs-src-title").scrollIntoView(); await new Promise(r => setTimeout(r, 500)); return true;')
                Save-BrowserShot $b (Join-Path $img 'pc-obs-sources.png')
                # M23: "Create OBS audio sources for me" opened, two programs ticked (not created)
                [void](Invoke-Js $b 'document.querySelector("#obs-app-open").click(); for (let i = 0; i < 30 && !document.querySelector("#obs-app input[data-app]"); i++) await new Promise(r => setTimeout(r, 200)); for (const a of ["Discord.exe", "Spotify.exe"]) { const c = document.querySelector(`#obs-app input[data-app="${a}"]`); if (c && !c.checked) c.click(); } document.querySelector("#obs-app-title").scrollIntoView(); await new Promise(r => setTimeout(r, 500)); return true;')
                Save-BrowserShot $b (Join-Path $img 'pc-obs-apps.png')
                # M32: the Game push-to-talk key's form (group + the game's key)
                [void](Invoke-Js $b ('document.querySelector("#obs-close") && document.querySelector("#obs-close").click(); closeObs(); for (let i = 0; i < 30 && !document.querySelector("#grid-view [data-key=' + $privIds[7] + ']"); i++) await new Promise(r => setTimeout(r, 200)); document.querySelector("#grid-view [data-key=' + $privIds[7] + ']").click(); await new Promise(r => setTimeout(r, 1200)); document.querySelector("#f-action-desc").scrollIntoView(); await new Promise(r => setTimeout(r, 400)); return true;'))
                Save-BrowserShot $b (Join-Path $img 'pc-game-ptt.png')
                [void](Invoke-Js $b 'document.querySelector("#cancel").click(); return true;')
                # M20: the Settings page's OBS connection, Start with Windows and deck port (OBS really connected here)
                [void](Invoke-Js $b 'document.querySelector("#set-btn").click(); for (let i = 0; i < 50 && !(document.querySelector("#set-obs-status") && document.querySelector("#set-obs-status").dataset.status === "connected"); i++) await new Promise(r => setTimeout(r, 200)); drawUsb({ status: "missing", terms: "https://developer.android.com/studio/releases/platform-tools" }); document.querySelector("#set-obs-title").scrollIntoView(); await new Promise(r => setTimeout(r, 500)); return true;')
                Save-BrowserShot $b (Join-Path $img 'pc-settings-more.png')
            } finally { Stop-Browser $b }
        }
    } catch {
        Write-Warning "Private pictures: $($_.Exception.Message)"
        Save-Phone (Join-Path $root 'artifacts\guide-shots-failed.png')   # what the phone showed (not a guide picture)
    }
    finally { $null = node $obsTool restore }
}

# ---------- back to normal: the person's own agent and pairing ----------
Stop-Agent
Invoke-Adb shell cmd locale set-app-locales $pkg --locales "$oldLocales" | Out-Null
Start-Agent @()
$model = ((Invoke-Adb shell getprop ro.product.model) -join '').Trim()
$devs = Invoke-RestMethod "$test/devices"
foreach ($d in $devs) { if ($d.model -like "*$model") { Invoke-RestMethod "$test/revoke?deviceId=$($d.deviceId)" -Method Post | Out-Null } }
Pair-Phone
Write-Host 'Done: screenshots in docs\guide\<lang>\img; the phone is paired with this PC again.'
