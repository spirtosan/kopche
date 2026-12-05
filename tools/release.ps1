<#
.SYNOPSIS
  Builds the release files into artifacts\release:
    Kopche-PC-<version>-win-x64.zip   the Windows app (no .NET install needed) + user guide + licenses
    Kopche-Phone-<version>.apk        the Android app (signed when the KOPCHE_KEYSTORE* variables are set)
  Used by .github/workflows/release.yml and locally. Windows PowerShell 5.1 compatible.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 0.1.0
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [switch]$SkipPhone
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts\release'
$work = Join-Path $out 'work'
Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work | Out-Null

function Invoke-Checked([scriptblock]$cmd, [string]$what) {
    & $cmd
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit $LASTEXITCODE)" }
}

# ---- PC app: one self-contained exe + the CPU temperature helper (also one exe) ----
$pc = Join-Path $work 'Kopche'
$single = @('-c', 'Release', '-r', 'win-x64', '--self-contained', '-p:PublishSingleFile=true',
    '-p:EnableCompressionInSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', "-p:Version=$Version", '--nologo')
Invoke-Checked { dotnet publish (Join-Path $root 'agent\src\Kopche.Sensors') @single -o (Join-Path $pc 'sensors') } 'Sensors publish'
Invoke-Checked { dotnet publish (Join-Path $root 'agent\src\Kopche.Agent') @single -o $pc } 'Agent publish'
Get-ChildItem $pc -Recurse -Filter *.pdb | Remove-Item
Remove-Item (Join-Path $pc 'Kopche.Sensors.runtimeconfig.json') -ErrorAction SilentlyContinue  # left over from the agent build
foreach ($f in 'LICENSE', 'THIRD-PARTY-NOTICES.md') { Copy-Item (Join-Path $root $f) $pc }
$guide = Join-Path $root 'docs\guide'
if (Test-Path $guide) { Copy-Item -Recurse $guide (Join-Path $pc 'guide') }
$zip = Join-Path $out "Kopche-PC-$Version-win-x64.zip"
Compress-Archive -Path $pc -DestinationPath $zip
"PC:    $zip  ($([math]::Round((Get-Item $zip).Length / 1MB)) MB)"

# ---- Phone app ----
if (-not $SkipPhone) {
    if (-not $env:JAVA_HOME) { $env:JAVA_HOME = 'C:\Program Files\Android\Android Studio\jbr' }
    Push-Location (Join-Path $root 'android')
    try { Invoke-Checked { .\gradlew.bat assembleRelease "-PkopcheVersion=$Version" -q --console=plain } 'Phone build' }
    finally { Pop-Location }
    $apkDir = Join-Path $root 'android\app\build\outputs\apk\release'
    $apk = Get-ChildItem $apkDir -Filter *.apk | Where-Object { $_.Name -notlike '*unsigned*' } | Select-Object -First 1
    if (-not $apk) { $apk = Get-ChildItem $apkDir -Filter *.apk | Select-Object -First 1; Write-Warning 'Phone app is NOT signed (KOPCHE_KEYSTORE not set)' }
    $dest = Join-Path $out "Kopche-Phone-$Version.apk"
    Copy-Item $apk.FullName $dest
    "Phone: $dest  ($([math]::Round($apk.Length / 1MB, 1)) MB)"
}
Remove-Item -Recurse -Force $work
