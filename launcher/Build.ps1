param([string]$RuntimeApp="$PSScriptRoot/../stage/App", [hashtable]$Manifest)
$ErrorActionPreference='Stop'
$vswhere=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$install=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$vc=Join-Path $install 'VC\Auxiliary\Build\vcvars64.bat'
Push-Location -LiteralPath $PSScriptRoot
try{
 $bundle=Get-ChildItem -LiteralPath $RuntimeApp -File |Where-Object {$_.Extension -in '.rig','.bin','.frames','.cur' -or $_.Name -in 'CatCursorCompact.exe','CatCursorCompact.dll','CatCursorCompact.deps.json','CatCursorCompact.runtimeconfig.json','hostfxr.dll','hostpolicy.dll','coreclr.dll','System.Windows.Forms.dll','System.Private.CoreLib.dll'}|Sort-Object Name
 if($Manifest){
    # These files will be baked on the target machine after the launcher is built.
    $bundle=@($bundle)+@($Manifest.Keys | Where-Object {$_ -match '^App/[^/]+\.(frames|rig|bin)$'} | ForEach-Object {
        [pscustomobject]@{Name=$_.Substring(4);Length=$Manifest[$_][0]}
    })
    $bundle=$bundle|Sort-Object Name
 }
 if($bundle.Count -ne 122){throw "Incomplete application $($bundle.Count)"}
 $bundle|ForEach-Object {
    if($_.Name -notmatch '^[a-zA-Z0-9_.-]+$'){throw 'Unexpected asset name'}
    '{L"'+$_.Name+'",'+$_.Length+'UL},'
 }|Set-Content -LiteralPath Assets.h -Encoding ascii
  $cmd='call "'+$vc+'" >nul && rc /nologo Start.rc && cl /nologo /std:c++20 /MT /O2 /EHsc /W4 /DUNICODE /D_UNICODE /guard:cf Start.cpp Start.res /link user32.lib /INCREMENTAL:NO /DYNAMICBASE /NXCOMPAT /SUBSYSTEM:WINDOWS /OUT:Start.exe'
 & $env:ComSpec /d /c $cmd
 if($LASTEXITCODE){throw "Compilation failed"}
}finally{Pop-Location}

