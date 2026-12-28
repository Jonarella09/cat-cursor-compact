param([string]$RuntimeApp="$PSScriptRoot/../stage/App")
$ErrorActionPreference='Stop'
$vswhere=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$install=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$vc=Join-Path $install 'VC\Auxiliary\Build\vcvars64.bat'
Push-Location -LiteralPath $PSScriptRoot
try{
 $bundle=Get-ChildItem -LiteralPath $RuntimeApp -File -Recurse | ForEach-Object {
    $name=[IO.Path]::GetRelativePath($RuntimeApp,$_.FullName).Replace('\','/')
    if($name -notmatch '^[a-zA-Z0-9_.+-]+(/[a-zA-Z0-9_.+-]+)*$'){throw 'Unexpected asset path'}
    [pscustomobject]@{Name=$name;Length=$_.Length}
 } |Sort-Object Name
 $expected=Get-Content "$PSScriptRoot/../setup/names601.json" -Raw|ConvertFrom-Json
 if(Compare-Object ($expected|Where-Object {$_ -like 'App/*'}|ForEach-Object {$_.Substring(4)}) $bundle.Name){throw "Unexpected app inventory"}
 $bundle|ForEach-Object {
    if($_.Name -notmatch '^[a-zA-Z0-9_./+-]+$'){throw 'Unexpected asset name'}
    '{L"'+$_.Name+'",'+$_.Length+'UL},'
 }|Set-Content -LiteralPath Assets.h -Encoding ascii
  $cmd='call "'+$vc+'" >nul && rc /nologo Start.rc && cl /nologo /std:c++20 /MT /O2 /EHsc /W4 /DUNICODE /D_UNICODE /guard:cf Start.cpp Start.res /link user32.lib /INCREMENTAL:NO /DYNAMICBASE /NXCOMPAT /SUBSYSTEM:WINDOWS /OUT:Start.exe'
 & $env:ComSpec /d /c $cmd
 if($LASTEXITCODE){throw "Compilation failed"}
}finally{Pop-Location}

