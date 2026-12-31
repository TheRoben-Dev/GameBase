<#
Installs the program on this PC the way a user would, uses it, updates it and removes it again, and fails
loudly at the first thing that is not as it should be. Made for a throwaway Windows runner in CI: it really
installs into the current user's folders and really removes the program's data at the end.

  -Packages   folder with release\<product>.App-<channel>-Setup.exe (made by tools/package.sh)
  -Feed       folder with a release list and packages of a HIGHER version, to update to
  -Shots      folder for the screenshots the UI takes on the way
  -PresentMon PresentMon's console program, when there is one: the frame rate readout is then tried on the UI itself
#>
param([Parameter(Mandatory)] [string] $Packages, [Parameter(Mandatory)] [string] $Feed, [Parameter(Mandatory)] [string] $Shots,
    # The installer of the first preview, which was published as "GameMode". When given, it is installed first, and
    # installing this version must take over its settings and remove it.
    [string] $Former = '',
    [string] $PresentMon = '')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$props = Get-Content (Join-Path $PSScriptRoot '..\Directory.Build.props') -Raw
$product = [regex]::Match($props, '<ProductName>(.*?)</ProductName>').Groups[1].Value
$version = [regex]::Match($props, '<Version>([0-9][^<]*)</Version>').Groups[1].Value
$root = Join-Path $env:LOCALAPPDATA "$product.App"
$data = Join-Path $env:LOCALAPPDATA $product
$roaming = Join-Path $env:APPDATA $product
$program = Join-Path $root "current\$product.Host.exe"
$shortcut = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\$product.lnk"
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$product.App"
$Shots = (New-Item -ItemType Directory -Force $Shots).FullName

function Say([string] $text) {
    Write-Host $text
    if ($env:CI_REPORT) { Add-Content -Path $env:CI_REPORT -Value $text }
}
function Check([bool] $condition, [string] $what) {
    if (-not $condition) { ShowLogs; throw "NOT as expected: $what" }
    Write-Host "  ok: $what"
}
function ShowLogs {
    $logs = Join-Path $data 'logs'
    if (-not (Test-Path $logs)) { return }
    Get-ChildItem $logs -Filter '*host*.jsonl' | Sort-Object LastWriteTime | Select-Object -Last 2 | ForEach-Object {
        Write-Host "---- $($_.Name)"
        Get-Content $_.FullName | Select-Object -Last 60 | Write-Host
    }
}
# Runs the installed Host and waits for it. It has no console, so its output goes to files.
function RunHost([string[]] $arguments, [int] $seconds = 120, [string] $typed = $null) {
    $out = Join-Path $env:TEMP ("gm-out-" + [guid]::NewGuid().ToString('N') + ".txt")
    $quoted = $arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $parameters = @{ FilePath = $program; PassThru = $true; RedirectStandardOutput = $out; RedirectStandardError = "$out.err" }
    if ($typed) {
        # What the program reads from its standard input, as a file.
        Set-Content -Path "$out.in" -Value $typed -Encoding ascii
        $parameters.RedirectStandardInput = "$out.in"
    }
    if ($quoted) { $parameters.ArgumentList = $quoted }
    $process = Start-Process @parameters
    $null = $process.Handle  # without this, PowerShell forgets the exit code
    if (-not $process.WaitForExit($seconds * 1000)) {
        Get-Process | Where-Object { $_.ProcessName -like "$product.*" } | Stop-Process -Force
        ShowLogs
        throw "The Host was still running after $seconds s: $arguments"
    }
    $text = ((Get-Content $out -Raw -ErrorAction SilentlyContinue) + (Get-Content "$out.err" -Raw -ErrorAction SilentlyContinue))
    return [pscustomobject]@{ Code = $process.ExitCode; Text = "$text".Trim() }
}
# While an update is being installed the program may be missing for a moment. That is not an error here.
function InstalledVersion { try { if (Test-Path $program) { (RunHost @('--version') 30).Text } else { '' } } catch { '' } }
function Running { @(Get-Process | Where-Object { $_.ProcessName -like "$product.*" }) }
function WaitUntil([scriptblock] $condition, [int] $seconds) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 500 }
    return [bool](& $condition)
}
function LastLog { Get-ChildItem (Join-Path $data 'logs') -Filter '*host*.jsonl' | Sort-Object LastWriteTime | Select-Object -Last 1 | Get-Content -Raw }
function UiArgs([string] $script, [string] $folder, [string[]] $more = @()) {
    $list = @('--fixed-fps', '60', '--', '--script', $script, '--shots', (Join-Path $Shots $folder)) + $more
    return $list | ForEach-Object { '--ui-arg'; $_ }
}
function Pictures([string] $folder) { @(Get-ChildItem (Join-Path $Shots $folder) -Filter '*.png' -ErrorAction SilentlyContinue | Where-Object Length -gt 10000) }
function SetFlags([hashtable] $flags) {
    New-Item -ItemType Directory -Force $data | Out-Null
    @{ flags = $flags } | ConvertTo-Json | Set-Content -Path (Join-Path $data 'config.json') -Encoding utf8
}

# ---------------------------------------------------------------- the first preview, under its former name
$formerName = 'GameMode'
$formerRoot = Join-Path $env:LOCALAPPDATA "$formerName.App"
$formerData = Join-Path $env:LOCALAPPDATA $formerName
if ($Former) {
    Check (-not (Test-Path $formerRoot)) "the former program is not installed before the test"
    $old = Start-Process $Former -ArgumentList '--silent' -PassThru
    $null = $old.Handle
    Check ($old.WaitForExit(300000) -and $old.ExitCode -eq 0) "the installer of the first preview finished (code $($old.ExitCode))"
    Check (Test-Path (Join-Path $formerRoot "current\$formerName.Host.exe")) "the first preview is installed under its former name"
    Start-Sleep -Seconds 5
    Get-Process | Where-Object { $_.ProcessName -like "$formerName.*" } | Stop-Process -Force
    # What a user of that version has: an answer to the update question and a UI setting.
    New-Item -ItemType Directory -Force $formerData | Out-Null
    @{ flags = @{ 'update.check' = 'off' } } | ConvertTo-Json | Set-Content -Path (Join-Path $formerData 'config.json') -Encoding utf8
    '{ "textScale": 1.15 }' | Set-Content -Path (Join-Path $formerData 'ui.json') -Encoding utf8
}

# ---------------------------------------------------------------- install
$setup = Get-ChildItem (Join-Path $Packages 'release') -Filter '*-Setup.exe' | Select-Object -First 1
Check ($null -ne $setup) "an installer was built"
Check (-not (Test-Path $root)) "nothing is installed before the test"
Write-Host "Installing $($setup.Name) ($([math]::Round($setup.Length / 1MB)) MB)"
$started = Get-Date
$install = Start-Process $setup.FullName -ArgumentList '--silent' -PassThru
$null = $install.Handle
Check ($install.WaitForExit(300000)) "the installer finished within five minutes"
Check ($install.ExitCode -eq 0) "the installer ended without an error (code $($install.ExitCode))"
Check (Test-Path $program) "the Host is at $program"
Check (Test-Path (Join-Path $root "current\$product.Watchdog.exe")) "the Watchdog is installed next to it"
Check (Test-Path (Join-Path $root "current\ui\$product.Ui.exe")) "the UI is installed in its folder"
Check (Test-Path $shortcut) "there is a Start menu entry"
Check (-not (Test-Path (Join-Path ([Environment]::GetFolderPath('Desktop')) "$product.lnk"))) "there is no desktop icon"
Check (Test-Path $uninstallKey) "Windows lists the program under installed apps"
Say "Installer: silent install took $([math]::Round(((Get-Date) - $started).TotalSeconds)) s; program, Watchdog, UI, Start menu entry and uninstall entry are there"

if ($Former) {
    Check ((Get-Content (Join-Path $data 'config.json') -Raw) -match '"update\.check":\s*"off"') "the former copy's answer to the update question was taken over"
    Check ((Get-Content (Join-Path $data 'ui.json') -Raw) -match '1\.15') "the former copy's UI settings were taken over"
    Check (WaitUntil { -not (Test-Path $formerRoot) } 90) "the former program is gone from $formerRoot"
    Check (-not (Test-Path (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\$formerName.lnk"))) "its Start menu entry is gone"
    Check (-not (Test-Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$formerName.App")) "Windows no longer lists it under installed apps"
    Check (WaitUntil { -not (Test-Path $formerData) } 30) "its data folder is gone"
    Check (Test-Path $program) "this version is still installed after the former one removed itself"
    Say "Former name: the first preview (GameMode 0.1.0) was installed, then this version; its settings were taken over and it was removed, with nothing left behind"
    Remove-Item (Join-Path $data 'config.json'), (Join-Path $data 'ui.json') -Force
}

# The installer starts the program when it is done. If it did so here, ask that copy to leave.
if (WaitUntil { @(Running).Count -gt 0 } 12) {
    Say "Installer: started the program after installing (processes: $((Running | ForEach-Object ProcessName | Sort-Object -Unique) -join ', '))"
    Start-Sleep -Seconds 8
    $leave = RunHost @('--leave') 60
    Write-Host "  --leave said: $($leave.Text)"
    Check (WaitUntil { @(Running).Count -eq 0 } 40) "the copy the installer started has ended"
} else {
    Say "Installer: did not start the program after a silent install"
}

# ---------------------------------------------------------------- the installed program by itself
$shown = RunHost @('--version')
Check ($shown.Text -eq "$product $version") "--version prints '$product $version' (printed: '$($shown.Text)')"

$selfTest = RunHost @('--self-test', '--with-explorer') 180
Write-Host $selfTest.Text
Check ($selfTest.Code -eq 0) "the installed copy passes its self-test, including closing and restoring Explorer with the installed Watchdog"
Say "Installed copy: self-test passed, with Explorer closed and restored once by the installed Watchdog"

# The Steam key's path through the installed program: the store for secrets is asked, and Steam itself is asked
# about a key that is none. Up to 1.0.1 no key could be kept on Windows, and nothing here went near it.
$status = RunHost @('--steam-status')
Check ($status.Code -eq 0 -and $status.Text -match 'No Steam key is kept') "--steam-status answers that no key is kept (code $($status.Code): '$($status.Text)')"
$refused = RunHost @('--steam-sign-in', '76561197960287930') 60 '0123456789ABCDEF0123456789ABCDEF'
Check ($refused.Code -eq 1 -and $refused.Text -match 'did not accept this key|could not be reached|not answering') "a made-up Steam key is refused by Steam itself, or Steam is not reachable from here (code $($refused.Code): '$($refused.Text)')"
Say "Installed copy: a made-up Steam key, asked of Steam's real service: $($refused.Text)"
$status = RunHost @('--steam-status')
Check ($status.Text -match 'No Steam key is kept') "nothing was kept of the refused key"

# ---------------------------------------------------------------- first start, as from the Start menu
$first = RunHost (UiArgs 'preview' 'first-start') 240
Write-Host $first.Text
Check ($first.Code -eq 0) "a start with the real UI ends cleanly after the script leaves (code $($first.Code))"
$log = LastLog
Check ($log -match '"ui\.started"') "the Host started the installed UI"
Check ($log -match '"session\.unguarded".*"safe-mode"') "the session ran in safe mode, as every session does until the full one is chosen"
Check ($log -notmatch '"ui\.ended-early"') "the UI did not end before its time"
Check (@(Pictures 'first-start').Count -ge 3) "the UI drew and saved its pictures ($(@(Pictures 'first-start').Count))"
$config = Get-Content (Join-Path $data 'config.json') -Raw
Check ($config -match '"update\.check":\s*"off"') "the answer 'no' to the update question was saved"
Check ($log -notmatch '"update\.(found|none|check-failed)"') "nothing was looked up before or after that answer"
Say "Installed copy: started its UI on this runner, entered and left a safe-mode session, saved $(@(Pictures 'first-start').Count) screenshots; the update question was answered 'no' and nothing was looked up"

# ---------------------------------------------------------------- the demo
$demo = RunHost (@('--demo') + (UiArgs 'tour' 'demo')) 300
Write-Host $demo.Text
Check ($demo.Code -eq 0) "the demo runs its whole tour and ends cleanly (code $($demo.Code))"
Check (@(Pictures 'demo').Count -ge 15) "the tour saved all its pictures ($(@(Pictures 'demo').Count))"
Say "Installed copy: the demo ran the whole tour with $(@(Pictures 'demo').Count) screenshots"

# ---------------------------------------------------------------- the controller
# The engine is handed button presses the way a controller's driver hands them over. No controller is plugged in here.
$pad = RunHost (@('--demo') + (UiArgs 'pad' 'pad')) 300
Write-Host $pad.Text
Check ($pad.Code -eq 0 -and (Test-Path (Join-Path $Shots 'pad\pad-passed.txt'))) "D-pad, A, B and Start move, start, open the quick menu, close the game and leave (code $($pad.Code))"
Say "Installed copy: controller buttons sent through the engine's input path did their jobs (D-pad, A, B, Start)"

# ---------------------------------------------------------------- every screen, and a first start
# While the UI walks through its screens, a second copy of the Host measures the UI's frame rate with PresentMon,
# found where a user would put it. Nothing here fails if it can't be measured: what happened is written down.
$frames = $null
$framesOut = Join-Path $env:TEMP 'gm-frames.txt'
if ($PresentMon) {
    $tools = New-Item -ItemType Directory -Force (Join-Path $data 'tools')
    Copy-Item $PresentMon $tools.FullName
    # Both ways of reading PresentMon, one after the other, each for eight seconds.
    $both = "`"$program`" --frames $product.Ui.exe --for 8 --read stdout > `"$framesOut`" 2>&1 & `"$program`" --frames $product.Ui.exe --for 8 --read file >> `"$framesOut`" 2>&1"
    $frames = Start-Process -FilePath $env:ComSpec -ArgumentList @('/d', '/s', '/c', "`"$both`"") -PassThru -WindowStyle Hidden
    $null = $frames.Handle
}
$screens = RunHost (@('--demo') + (UiArgs 'screens' 'screens')) 420
if ($frames) {
    if (-not $frames.WaitForExit(90000)) { Stop-Process -Id $frames.Id -Force }
    $said = @(Get-Content $framesOut -ErrorAction SilentlyContinue)
    $said | Select-Object -Last 14 | Write-Host
    $measured = @($said | Where-Object { $_ -match '^frames: [0-9.]+ fps' })
    if ($measured.Count -gt 0) { Say "Installed copy: PresentMon, found in the tools folder, measured the running UI: $($measured[-1]) (in $($measured.Count) of 16 seconds; $((@($said | Where-Object { $_ -match '^frames: (measured in|nothing was measured)' })) -join ' / '))" }
    else { Say "Installed copy: the frame rate of the UI was NOT measured here: $(if ($said.Count) { (@($said | Where-Object { $_ -match 'PresentMon named' }) + $said[-1]) -join ' / ' } else { 'no output' })" }
    Remove-Item (Join-Path $data 'tools') -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host $screens.Text
Check ($screens.Code -eq 0 -and (Test-Path (Join-Path $Shots 'screens\screens-passed.txt'))) "the library, a game's page, collections, friends, downloads, settings and the menu from home each did their job (code $($screens.Code))"
Say "Installed copy: the scripted walk through every screen passed all its checks, with $(@(Pictures 'screens').Count) screenshots"

$stores = RunHost (@('--demo') + (UiArgs 'stores' 'stores')) 300
Write-Host $stores.Text
Check ($stores.Code -eq 0 -and (Test-Path (Join-Path $Shots 'stores\stores-passed.txt'))) "the store picker, match corrections, an added program and the stores' rows in Settings each did their job (code $($stores.Code))"
Say "Installed copy: the scripted walk through several stores passed all its checks, with $(@(Pictures 'stores').Count) screenshots"

$hidden = RunHost (@('--demo') + (UiArgs 'hidden' 'hidden')) 300
Write-Host $hidden.Text
Check ($hidden.Code -eq 0 -and (Test-Path (Join-Path $Shots 'hidden\hidden-passed.txt'))) "hiding a game, the PIN before the hidden games and showing the game again each did their job (code $($hidden.Code))"
Say "Installed copy: the scripted walk through hiding a game and the PIN passed all its checks, with $(@(Pictures 'hidden').Count) screenshots"

$typing = RunHost (@('--demo') + (UiArgs 'typing' 'typing')) 300
Write-Host $typing.Text
Check ($typing.Code -eq 0 -and (Test-Path (Join-Path $Shots 'typing\typing-passed.txt'))) "a simulated launcher that asks for a name got it from the on-screen keyboard and started the game (code $($typing.Code))"
Say "Installed copy: writing for a simulated launcher with the on-screen keyboard passed all its checks, with $(@(Pictures 'typing').Count) screenshots"

$setup = RunHost (@('--demo', '--sim-update', '--sim-steam', '--sim-session-choice') + (UiArgs 'setup' 'setup')) 300
Write-Host $setup.Text
Check ($setup.Code -eq 0 -and (Test-Path (Join-Path $Shots 'setup\setup-passed.txt'))) "a first start shows the setup, takes the answers and does not show it again (code $($setup.Code))"
Say "Installed copy: the first-time setup ran through welcome, the way out, updates and Steam"

# ---------------------------------------------------------------- an update that was tampered with
$newer = (Get-ChildItem $Feed -Filter 'releases.*.json' | Select-Object -First 1 | Get-Content -Raw | ConvertFrom-Json).Assets | Sort-Object { [version]$_.Version } | Select-Object -Last 1
Check ([version]$newer.Version -gt [version]$version) "the test feed offers a newer version ($($newer.Version))"
$bad = Join-Path $env:TEMP 'gm-feed-tampered'
Remove-Item $bad -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item $Feed $bad -Recurse
Get-ChildItem $bad -Filter '*.nupkg' | ForEach-Object {
    # Same size, different content: what a damaged or replaced download looks like.
    $stream = [IO.File]::Open($_.FullName, 'Open', 'ReadWrite')
    $stream.Position = [long]($stream.Length / 2)
    $stream.Write([byte[]](1..64), 0, 64)
    $stream.Dispose()
}
SetFlags @{ 'update.check' = 'on'; 'update.source' = $bad }
$tampered = RunHost (UiArgs 'preview' 'tampered-update' @('--wait-update')) 300
Write-Host $tampered.Text
Check ($tampered.Code -eq 0) "the program still starts and leaves normally (code $($tampered.Code))"
$log = LastLog
Check ($log -match '"update\.found"') "the newer version was found in the tampered feed"
Check ($log -match '"update\.download-failed"') "the tampered package was refused"
Check ($log -notmatch '"update\.ready"') "it was never marked ready"
Start-Sleep -Seconds 15
Check ((RunHost @('--version')).Text -eq "$product $version") "the installed version is still $version"
Say "Update: a package whose content does not match its checksum was refused, and version $version stayed installed"

# ---------------------------------------------------------------- a good update
SetFlags @{ 'update.check' = 'on'; 'update.source' = (Resolve-Path $Feed).Path }
$update = RunHost (UiArgs 'preview' 'update' @('--wait-update')) 300
Write-Host $update.Text
Check ($update.Code -eq 0) "the program leaves normally with an update waiting (code $($update.Code))"
$log = LastLog
Check ($log -match '"update\.ready"') "the newer version was downloaded and checked"
Check ($log -match '"host\.update-handed-over"') "it was handed over for installation only when the Host ended"
$wanted = "$product $($newer.Version)"
$started = Get-Date
Start-Sleep -Seconds 5
Check (WaitUntil { @(Running).Count -eq 0 -and (InstalledVersion) -eq $wanted } 120) "after leaving, the installed version is $($newer.Version) (it says: '$(InstalledVersion)')"
Check (Test-Path $shortcut) "the Start menu entry is still there"
Check ((Get-Content (Join-Path $data 'config.json') -Raw) -match 'update\.check') "the user's settings survived the update"
Check (@(Running).Count -eq 0) "the update did not start the program again"
Say "Update: version $($newer.Version) was found, downloaded, checked and installed after the Host ended ($([math]::Round(((Get-Date) - $started).TotalSeconds)) s after leaving); settings kept, program not restarted"
$again = RunHost (UiArgs 'preview' 'after-update') 240
Check ($again.Code -eq 0) "the updated version starts its UI and leaves cleanly (code $($again.Code))"

# ---------------------------------------------------------------- uninstall
# Two things a session can leave when the program is removed in the middle of one: the copy of a power plan that the
# processor limit works on, and a tool still running out of the data folder. Both are made here by hand.
$limitedPlan = '8dddab0c-5a2c-4794-943a-37b7050e3444'
$activePlan = if ((powercfg /getactivescheme) -match '([0-9a-fA-F-]{36})') { $Matches[1] } else { $null }
$planMade = $false
if ($activePlan) {
    powercfg /duplicatescheme $activePlan $limitedPlan | Out-Null
    $planMade = [bool]((powercfg /list) -match $limitedPlan)
}
$toolsFolder = New-Item -ItemType Directory -Force (Join-Path $data 'tools')
$tool = Join-Path $toolsFolder.FullName 'LongTool.exe'
Copy-Item (Join-Path $env:WINDIR 'System32\PING.EXE') $tool
$toolRun = Start-Process -FilePath $tool -ArgumentList @('-n', '600', '127.0.0.1') -PassThru -WindowStyle Hidden
$null = $toolRun.Handle
Start-Sleep -Milliseconds 500
Check (-not $toolRun.HasExited) "a tool started out of the data folder is running before the uninstall"

$quiet = (Get-ItemProperty $uninstallKey).QuietUninstallString
Check (-not [string]::IsNullOrWhiteSpace($quiet)) "Windows knows how to uninstall it quietly"
Write-Host "Uninstalling with: $quiet"
cmd /c $quiet
Check (WaitUntil { -not (Test-Path $root) } 120) "the program folder is gone"
Check (-not (Test-Path $shortcut)) "the Start menu entry is gone"
Check (-not (Test-Path $uninstallKey)) "Windows no longer lists the program"
if (Test-Path $data) { Get-ChildItem $data -Recurse -Force | ForEach-Object { Write-Host "  left behind: $($_.FullName)" } }
Check (-not (Test-Path $data)) "the data folder with settings and logs is gone"
if (Test-Path $roaming) { Get-ChildItem $roaming -Recurse -Force | ForEach-Object { Write-Host "  left behind: $($_.FullName)" } }
Check (-not (Test-Path $roaming)) "the UI's own folder is gone"
$toolLog = Join-Path $env:LOCALAPPDATA "velopack\velopack_$product.App.log"
Check (WaitUntil { -not (Test-Path $toolLog) } 60) "the installer tool's own log is gone too"
Check (@(Running).Count -eq 0) "none of its processes is running"
Check (@(Get-Process explorer -ErrorAction SilentlyContinue).Count -gt 0) "Explorer is running"
Check ($toolRun.WaitForExit(15000)) "the tool that ran out of the data folder was ended"
if ($planMade) { Check (-not ((powercfg /list) -match $limitedPlan)) "the processor limit's copy of a power plan is gone from Windows' list" }
if ($activePlan) { Check ((powercfg /getactivescheme) -match $activePlan) "the power plan in use is the one from before" }
Say "Uninstall: program folder, Start menu entry, uninstall entry, settings, logs, the UI's folder and the installer tool's log are all gone; a tool running out of the data folder was ended; the processor limit's plan copy $(if ($planMade) { 'was removed' } else { 'could not be made here, so its removal was not seen' }); Explorer is running"

# ---------------------------------------------------------------- the portable package
# The same program as a folder: unpacked, run and deleted again, with nothing installed. Its settings, library and
# logs belong into "data" inside that folder, not into the user's folders (which the uninstall above just emptied).
$portableZip = Get-ChildItem (Join-Path $Packages 'release') -Filter '*-Portable.zip' | Select-Object -First 1
Check ($null -ne $portableZip) "the packages contain a portable zip"
$portable = Join-Path $env:TEMP "portable-$product"
if (Test-Path $portable) { Remove-Item $portable -Recurse -Force }
Expand-Archive -Path $portableZip.FullName -DestinationPath $portable
$installedProgram = $program; $installedData = $data
$program = Join-Path $portable "current\$product.Host.exe"
$data = Join-Path $portable 'data'
try {
    Check (Test-Path $program) "the portable folder holds the program"
    Check (Test-Path (Join-Path $portable '.portable')) "the portable folder holds the marker that tells the program it is one"
    $portableVersion = (RunHost @('--version') 30).Text
    Check ($portableVersion -match [regex]::Escape($version)) "the portable program says it is version $version (it said: $portableVersion)"
    $portableDemo = RunHost (@('--demo') + (UiArgs 'tour' 'portable')) 300
    Write-Host $portableDemo.Text
    Check ($portableDemo.Code -eq 0) "the portable program ran the demo with its UI and ended by itself (code $($portableDemo.Code))"
    Check (@(Pictures 'portable').Count -gt 0) "the portable program's UI drew its screens"
    Check (@(Get-ChildItem (Join-Path $data 'logs') -Filter '*.jsonl' -ErrorAction SilentlyContinue).Count -gt 0) "its logs are in the data folder beside it"
    Check (-not (Test-Path $installedData)) "it made no data folder in the user's local application data"
    Check (-not (Test-Path $uninstallKey)) "nothing was added to Windows' list of installed apps"
    Check (-not (Test-Path $shortcut)) "nothing was added to the Start menu"
    Check (@(Running).Count -eq 0) "none of its processes is running afterwards"
    $leftInRoaming = Test-Path $roaming
    Remove-Item $portable -Recurse -Force
    Check (-not (Test-Path $portable)) "the portable folder can be deleted as a whole"
    Say "Portable package: unpacked, ran the demo with $(@(Pictures 'portable').Count) screenshots, kept settings and logs in its own data folder, added nothing to Windows' app list or the Start menu, and was deleted as a whole. The UI engine's own folder in the roaming application data was $(if ($leftInRoaming) { 'created (compiled shaders; it stays behind)' } else { 'not created' })"
    if ($leftInRoaming) { Remove-Item $roaming -Recurse -Force -ErrorAction SilentlyContinue }
}
finally { $program = $installedProgram; $data = $installedData }
