#Requires -Version 7.2
param([Parameter(Mandatory)][string]$App)
$ErrorActionPreference = 'Stop'
$appDir = (Resolve-Path -LiteralPath $App).Path
$exe = Join-Path $appDir 'CatCursorCompact.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Pass the App directory from the prepared test build.' }
$results = (New-Item -ItemType Directory -Path "$PSScriptRoot/Checks/$(Get-Date -Format yyyyMMdd-HHmmss)").FullName
$tests = @('installer','tora','center','colors','dot','migration','popup','seated','tray','release',
           'sizes','gesture','motion','reading','play','identity','dirty','direct','warp','studio',
           'coverage','templates','coat','surprise','ui')
$failed = @()
foreach ($test in $tests) {
    $arguments = "--$test-test"
    if ($test -in 'tora','seated','migration','coverage','templates','identity','surprise','colors','coat','studio','center','tray') {
        $arguments += ' "' + $results + '"'
    }
    if ($test -eq 'ui') { $arguments += ' "' + $results + '\App rules.png"' }
    $run = Start-Process $exe -WorkingDirectory $appDir -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput "$results/$test.txt" -RedirectStandardError "$results/$test.err"
    if (!$run.WaitForExit(90000)) {
        $run.Kill()
        throw "Timeout running $test. See $results"
    }
    if ($run.ExitCode -ne 0) {
        $failed += $test
        Write-Warning "$test failed. See $results/$test.err"
    } else { Write-Host "$test passed" }
}
if ($failed.Count) { throw "Failed checks: $($failed -join ', ')" }
Write-Host "All $($tests.Count) checks passed. See $results"
