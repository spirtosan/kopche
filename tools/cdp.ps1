<#
.SYNOPSIS
  Tiny Chrome DevTools Protocol client for the e2e test (Windows PowerShell 5.1 compatible): opens a page in a hidden
  Chrome or Edge, runs JavaScript in it and takes screenshots. Dot-source it: . tools\cdp.ps1
#>

Add-Type -AssemblyName System.Web.Extensions

function Start-Browser([string]$url, [string]$profileDir, [int]$port = 9333) {
    $exe = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $exe) { throw 'Chrome or Edge not found' }
    $proc = Start-Process -FilePath $exe -PassThru -ArgumentList @('--headless=new', '--disable-gpu', "--remote-debugging-port=$port",
        "--user-data-dir=`"$profileDir`"", '--window-size=1500,900', '--no-first-run', "`"$url`"")
    $target = $null
    for ($i = 0; $i -lt 50 -and -not $target; $i++) {
        Start-Sleep -Milliseconds 200
        try { $target = (Invoke-RestMethod "http://127.0.0.1:$port/json") | Where-Object { $_.type -eq 'page' } | Select-Object -First 1 } catch { }
    }
    if (-not $target) { throw 'browser did not start' }
    $ws = New-Object System.Net.WebSockets.ClientWebSocket
    $ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, [Threading.CancellationToken]::None).Wait()
    [pscustomobject]@{ Process = $proc; Socket = $ws; NextId = 0 }
}

function Invoke-Cdp($b, [string]$method, [hashtable]$params = @{}) {
    $b.NextId++
    $id = $b.NextId
    $json = @{ id = $id; method = $method; params = $params } | ConvertTo-Json -Depth 10 -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($json)
    $b.Socket.SendAsync((New-Object ArraySegment[byte] -ArgumentList @(, $bytes)), 'Text', $true, [Threading.CancellationToken]::None).Wait()
    $buf = New-Object byte[] 1048576
    while ($true) {
        $ms = New-Object IO.MemoryStream
        do {
            $r = $b.Socket.ReceiveAsync((New-Object ArraySegment[byte] -ArgumentList @(, $buf)), [Threading.CancellationToken]::None).Result
            $ms.Write($buf, 0, $r.Count)
        } while (-not $r.EndOfMessage)
        $text = [Text.Encoding]::UTF8.GetString($ms.ToArray())
        # PS 5.1's ConvertFrom-Json chokes on very big strings (screenshots): pick the id out by hand first.
        if ($text -notmatch ('^\{"id":' + $id + ',')) { continue }
        if ($text.Length -gt 2000000) {
            $s = New-Object Web.Script.Serialization.JavaScriptSerializer; $s.MaxJsonLength = [int]::MaxValue
            return $s.DeserializeObject($text)
        }
        return $text | ConvertFrom-Json
    }
}

# Runs JavaScript in the page (an async function body) and returns its result as a plain value.
function Invoke-Js($b, [string]$js) {
    $r = Invoke-Cdp $b 'Runtime.evaluate' @{ expression = "(async () => { $js })()"; awaitPromise = $true; returnByValue = $true }
    if ($r.result.exceptionDetails) { throw "page script failed: $($r.result.exceptionDetails.exception.description)" }
    $r.result.result.value
}

function Save-BrowserShot($b, [string]$path) {
    $r = Invoke-Cdp $b 'Page.captureScreenshot' @{ format = 'png' }
    $data = if ($r -is [System.Collections.IDictionary]) { $r['result']['data'] } else { $r.result.data }
    [IO.File]::WriteAllBytes($path, [Convert]::FromBase64String($data))
}

function Stop-Browser($b) {
    try { $b.Socket.Dispose() } catch { }
    try { Stop-Process -Id $b.Process.Id -Force -ErrorAction Stop } catch { }
    Get-CimInstance Win32_Process -Filter "Name='chrome.exe' OR Name='msedge.exe'" |
        Where-Object { $_.CommandLine -like '*remote-debugging-port=9333*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
