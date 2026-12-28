#Requires -Version 7.2
param([Parameter(Mandatory)][string]$App)
$ErrorActionPreference='Stop'
$appDir=(Resolve-Path -LiteralPath $App).Path
$exe=Join-Path $appDir 'CatCursorCompact.exe'
if(!(Test-Path $exe -PathType Leaf)){throw 'Pass the App folder from the prepared test build.'}
$results=New-Item -Type Directory "$PSScriptRoot/Checks/$([guid]::NewGuid().ToString('N'))"
$folders=@('behavior','center','dotui','rotation','tools','tray','link','migration','library','profiles','surprise')
$basic=@('text','pointer','hiddeninput','dot','sizes','profiles','personality','gesture','fade','release','installer','inventory','motion','turn','popup','reading','dirty','idle','pacing','cache','composition','direct','warp','ui')
$failures=@()
foreach($group in 'basic','folders'){
    foreach($name in $(if($group -eq 'basic'){$basic}else{$folders})){
        $path=Join-Path $results.FullName "$group-$name"
        $arguments="--$name-test"
        if($group -eq 'folders'){
            $null=New-Item -Type Directory $path
            $arguments+=' "'+$path+'"'
        }
        $job=Start-Process $exe -ArgumentList $arguments -WorkingDirectory $appDir -WindowStyle Hidden -PassThru -RedirectStandardOutput "$path.log" -RedirectStandardError "$path.err"
        if(!$job.WaitForExit(155000)){$job.Kill();throw "Timeout in $name"}
        if($job.ExitCode){$failures+="$group-$name"}
        Write-Output "$group $name $($job.ExitCode)"
    }
}
Write-Output $results.FullName
if($failures.Count){throw "Failed checks $failures"}
