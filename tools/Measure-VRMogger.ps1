param([ValidateRange(5, 3600)][int]$Seconds = 60)
$ErrorActionPreference = 'Stop'
$app = Get-Process -Name VRMogger | Select-Object -First 1
if (!$app) { throw 'Open VR Mogger before sampling.' }
$startCpu = $app.TotalProcessorTime.TotalSeconds
$maxWorking = $app.WorkingSet64
$maxPrivate = $app.PrivateMemorySize64
$clock = [Diagnostics.Stopwatch]::StartNew()
while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
    Start-Sleep -Seconds 1
    $app.Refresh()
    if ($app.HasExited) { throw 'VR Mogger exited during the sample.' }
    $maxWorking = [Math]::Max($maxWorking, $app.WorkingSet64)
    $maxPrivate = [Math]::Max($maxPrivate, $app.PrivateMemorySize64)
}
$cpu = $app.TotalProcessorTime.TotalSeconds - $startCpu
[pscustomobject]@{
    SampleSeconds = [Math]::Round($clock.Elapsed.TotalSeconds, 1)
    CpuSeconds = [Math]::Round($cpu, 3)
    AverageCpuPercentOfOneCore = [Math]::Round(100 * $cpu / $clock.Elapsed.TotalSeconds, 2)
    PeakSampledWorkingSetMiB = [Math]::Round($maxWorking / 1MB, 2)
    PeakSampledPrivateMiB = [Math]::Round($maxPrivate / 1MB, 2)
}
