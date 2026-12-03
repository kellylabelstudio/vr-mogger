# Runs only on an isolated GitHub Actions Windows machine. Never runs as part of a local build.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Installer smoke tests require an isolated GitHub Actions runner.' }
$repoPath = Split-Path $PSScriptRoot -Parent
$installPath = Join-Path $env:RUNNER_TEMP ('VRMogger-install-test-' + [guid]::NewGuid().ToString('N'))
$setupPath = Join-Path $repoPath 'dist\VRMogger-1.7.0-beta.2-Setup.exe'
$base32 = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry32)
$uninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\VRMogger'
$runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
$existingInstall = $base32.OpenSubKey($uninstallKey)
if ($null -ne $existingInstall) { $existingInstall.Dispose(); throw 'Refusing to overwrite an existing VR Mogger installation.' }
$existingRun = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($runKey)
if ($null -ne $existingRun) {
    try { if ($null -ne $existingRun.GetValue('VRMogger')) { throw 'Refusing to overwrite an existing VR Mogger startup entry.' } }
    finally { $existingRun.Dispose() }
}
$dataPath = Join-Path $env:APPDATA 'VRMogger'
$marker = Join-Path $dataPath 'installer-smoke-marker.txt'
New-Item $dataPath -ItemType Directory -Force | Out-Null
Set-Content $marker 'Retain user settings and recovery data on uninstall.'
try {
    $install = Start-Process $setupPath -ArgumentList "/S /D=$installPath" -Wait -PassThru
    if ($install.ExitCode -ne 0) { throw "Installer exited $($install.ExitCode)." }
    $installedExe = Join-Path $installPath 'VRMogger.exe'
    if (-not (Test-Path $installedExe)) { throw 'Installed executable missing.' }
    if ((Get-FileHash $installedExe).Hash -ne (Get-FileHash (Join-Path $repoPath 'bin\VRMogger.exe')).Hash) { throw 'Installed executable differs from the tested build.' }
    $registered = $base32.OpenSubKey($uninstallKey)
    if ($null -eq $registered) { throw 'Per-user uninstall registration missing.' }
    try {
        if ($registered.GetValue('InstallLocation') -ne $installPath) { throw 'InstallLocation does not match the chosen directory.' }
        if ($registered.GetValue('UninstallString') -ne ('"' + (Join-Path $installPath 'Uninstall.exe') + '"')) { throw 'The registered uninstall command is not correctly quoted.' }
    }
    finally { $registered.Dispose() }
    # Use the legacy switch to verify upgrades also remove their own startup entry.
    $startup = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($runKey)
    try { $startup.SetValue('VRMogger', ('"' + $installedExe + '" /minimized')) }
    finally { $startup.Dispose() }
    # Seed an existing registration, startup command and options. Exercise a legacy
    # busy instance, then the actual installed app's graceful-exit handshake.
    $config = Join-Path $dataPath 'config.ini'
    $recovery = Join-Path $dataPath 'recovery.ini'
    if ((Test-Path $config) -or (Test-Path $recovery)) { throw 'Expected an unused test profile.' }
    $settings = "Version=4`nDisplayId64=dGVzdA==`nTriggers=`nStartMinimized=True`nDebugLog=True`nAccent=AC72E4`nAutostart=True`n"
    [IO.File]::WriteAllText($config, $settings)
    try {
        $legacy = [Threading.Mutex]::new($false, 'VRMogger_SingleInstance')
        try {
            $busy = Start-Process $setupPath -ArgumentList '/S' -Wait -PassThru
            if ($busy.ExitCode -eq 0) { throw 'Silent setup replaced a busy legacy copy.' }
            if ((Get-FileHash $installedExe).Hash -ne (Get-FileHash (Join-Path $repoPath 'bin\VRMogger.exe')).Hash) { throw 'Busy upgrade changed the executable.' }
        }
        finally { $legacy.Dispose() }

        Add-Type -Name VRMoggerSmokeWindow -Namespace Testing -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
private static extern System.IntPtr FindWindow(string className, string caption);
public static System.IntPtr FindUpdateEndpoint() {
    // Pass a native NULL class filter. PowerShell converts $null to an empty string for a string argument.
    return FindWindow(null, "VRMogger.UpdateEndpoint.1");
}
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr SendMessageTimeout(System.IntPtr hwnd, uint message, System.IntPtr wp, System.IntPtr lp, uint flags, uint ms, out System.IntPtr result);
'@
        $old = Start-Process $installedExe -ArgumentList '--minimized' -PassThru
        try {
            $ready = [IntPtr]::Zero
            $clock = [Diagnostics.Stopwatch]::StartNew()
            while ($clock.Elapsed.TotalSeconds -lt 15 -and -not $old.HasExited -and $ready.ToInt64() -ne 1) {
                $hwnd = [Testing.VRMoggerSmokeWindow]::FindUpdateEndpoint()
                if ($hwnd -ne [IntPtr]::Zero) {
                    $null = [Testing.VRMoggerSmokeWindow]::SendMessageTimeout($hwnd,0x8053,[IntPtr]::Zero,[IntPtr]::Zero,2,500,[ref]$ready)
                }
                Start-Sleep -Milliseconds 100
            }
            if ($old.HasExited) { throw "Installed app exited with code $($old.ExitCode) before the idle handshake." }
            if ($ready.ToInt64() -ne 1) {
                $old.Refresh()
                $details = $old.MainWindowTitle
                if ($old.MainWindowHandle -ne [IntPtr]::Zero) {
                    Add-Type -AssemblyName UIAutomationClient
                    $window = [System.Windows.Automation.AutomationElement]::FromHandle($old.MainWindowHandle)
                    $labels = $window.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
                    $details = ($labels | ForEach-Object { $_.Current.Name }) -join ' '
                }
                throw "Installed app did not acknowledge idle. Endpoint $hwnd, response $ready, window '$details'."
            }
            $upgrade = Start-Process $setupPath -ArgumentList '/S' -Wait -PassThru
            $stopped = $old.WaitForExit(5000)
            if ($upgrade.ExitCode -ne 0 -or -not $stopped) {
                $debugLog = Join-Path $dataPath 'debug.log'
                if (Test-Path $debugLog) { Get-Content $debugLog -Tail 12 | Write-Host }
                if (-not $stopped) {
                    $old.Refresh()
                    Write-Host "Previous app window: $($old.MainWindowTitle)"
                    $probe = [IntPtr]::Zero
                    $endpoint = [Testing.VRMoggerSmokeWindow]::FindUpdateEndpoint()
                    if ($endpoint -ne [IntPtr]::Zero) {
                        $sent = [Testing.VRMoggerSmokeWindow]::SendMessageTimeout($endpoint,0x8053,[IntPtr]1,[IntPtr]::Zero,2,700,[ref]$probe)
                        Write-Host "Direct shutdown probe: sent=$sent response=$probe stopped=$($old.WaitForExit(3000))"
                    }
                }
                throw "Graceful upgrade failed: setup exit $($upgrade.ExitCode), previous process exited $stopped."
            }
        }
        finally { if (-not $old.HasExited) { $old.Kill(); $old.WaitForExit() }; $old.Dispose() }
        if ([IO.File]::ReadAllText($config) -cne $settings) { throw 'Upgrade rewrote existing settings.' }
        if ((Get-FileHash $installedExe).Hash -ne (Get-FileHash (Join-Path $repoPath 'bin\VRMogger.exe')).Hash) { throw 'Upgrade did not install the tested executable.' }
        $startup = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($runKey)
        try { if ($startup.GetValue('VRMogger') -ne ('"' + $installedExe + '" /minimized')) { throw 'Upgrade changed startup registration.' } }
        finally { $startup.Dispose() }
    }
    finally { if (Test-Path $config) { Remove-Item $config -Force } }
    $uninstall = Start-Process (Join-Path $installPath 'Uninstall.exe') -ArgumentList '/S' -Wait -PassThru
    if ($uninstall.ExitCode -ne 0) { throw "Uninstaller exited $($uninstall.ExitCode)." }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-Path $installedExe) -and $watch.Elapsed.TotalSeconds -lt 15) { Start-Sleep -Milliseconds 200 }
    if (Test-Path $installedExe) { throw 'Uninstaller did not remove the program.' }
    $remaining = $base32.OpenSubKey($uninstallKey)
    if ($null -ne $remaining) { $remaining.Dispose(); throw 'Uninstall registration was not removed.' }
    $startup = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($runKey)
    if ($null -ne $startup) {
        try { if ($null -ne $startup.GetValue('VRMogger')) { throw 'The matching startup entry was not removed.' } }
        finally { $startup.Dispose() }
    }
    if (-not (Test-Path $marker)) { throw 'Uninstall unexpectedly deleted AppData settings.' }
    'PASS Installer: per-user install, exact executable, safe upgrade, preserved settings and startup, uninstall registration, startup removal, and retained AppData.' | Tee-Object -FilePath (Join-Path $repoPath 'bin\installer-test-results.txt')
}
finally {
    $base32.Dispose()
    if (Test-Path $marker) { Remove-Item $marker -Force }
    if (Test-Path $installPath) { Remove-Item $installPath -Recurse -Force }
}
