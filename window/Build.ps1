param([switch]$Test)
$ErrorActionPreference='Stop'
$vswhere=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$install=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$vc=Join-Path $install 'VC\Auxiliary\Build\vcvars64.bat'
$savedTemp,$savedTmp=$env:TEMP,$env:TMP
Push-Location -LiteralPath $PSScriptRoot
try{
 $env:TEMP=$env:TMP=$PSScriptRoot
 $output=if($Test){"fixture\WindowTest.exe"}else{"Prepare Cat Cursor.exe"}
 $define=if($Test){"/DTEST_UI"}else{""}
 $cmd='call "'+$vc+'" >nul && rc /nologo Prepare.rc && cl /nologo /utf-8 /std:c++20 /MT /O2 /EHsc /W4 /DUNICODE /D_UNICODE '+$define+' /guard:cf Prepare.cpp Prepare.res /link user32.lib gdi32.lib shell32.lib /INCREMENTAL:NO /DYNAMICBASE /NXCOMPAT /SUBSYSTEM:WINDOWS /OUT:"'+$output+'"'
 & $env:ComSpec /d /c $cmd
 if($LASTEXITCODE){throw "Compilation failed"}
}finally{$env:TEMP,$env:TMP=$savedTemp,$savedTmp;Pop-Location}
