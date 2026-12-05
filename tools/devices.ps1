<#
.SYNOPSIS
  Lists connected Android phones (USB or wireless adb) with model, Android version, SDK, screen and battery.
.EXAMPLE
  powershell -File tools\devices.ps1
  powershell -File tools\devices.ps1 -Json
#>
param([switch]$Json)

$ErrorActionPreference = 'Stop'

function Find-Adb {
    $cmd = Get-Command adb -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
    $p = Join-Path $sdk 'platform-tools\adb.exe'
    if (Test-Path $p) { return $p }
    throw 'adb not found. Install Android platform-tools or set ANDROID_HOME.'
}

$adb = Find-Adb
$lines = & $adb devices -l | Select-Object -Skip 1 | Where-Object { $_.Trim() -ne '' }

$result = foreach ($line in $lines) {
    $parts = $line -split '\s+'
    $serial = $parts[0]
    $state = $parts[1]
    if ($state -ne 'device') {
        [pscustomobject]@{ Serial = $serial; State = $state; Manufacturer = ''; Model = ''; Android = ''; Sdk = ''; Screen = ''; Battery = '' }
        continue
    }
    $prop = { param($n) (& $adb -s $serial shell getprop $n).Trim() }
    $size = ((& $adb -s $serial shell wm size) -join ' ') -replace '.*?(\d+x\d+)\s*$', '$1'
    $level = ((& $adb -s $serial shell dumpsys battery) | Select-String 'level:' | Select-Object -First 1) -replace '.*level:\s*', ''
    [pscustomobject]@{
        Serial       = $serial
        State        = $state
        Manufacturer = & $prop 'ro.product.manufacturer'
        Model        = & $prop 'ro.product.model'
        Android      = & $prop 'ro.build.version.release'
        Sdk          = & $prop 'ro.build.version.sdk'
        Screen       = $size
        Battery      = "$level%"
    }
}

if (-not $result) { Write-Host 'No phones connected. Plug one in (USB debugging on) or use tools\wireless.ps1.'; exit 0 }
if ($Json) { $result | ConvertTo-Json -Depth 3 } else { $result | Format-Table -AutoSize }
