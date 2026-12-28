#Requires -Version 7.2
param([Parameter(Mandatory)][string]$KitZip,[switch]$KitOnly)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$zip=(Resolve-Path -LiteralPath $KitZip).Path
if((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne 'ce826f15b5f60e246a80fac58b853b4735ae281b249eb7244a59d8c2bec78c12'){
    throw 'Use the original CatCursor-6.0.1-Setup-x64.zip from the 6.0.1 release.'
}
$dest=Join-Path $root ('out/'+[guid]::NewGuid().ToString('N').Substring(0,8))
$null=New-Item -Type Directory $dest
[IO.Compression.ZipFile]::ExtractToDirectory($zip,$dest)
$kit="$dest/Cat Cursor Offline Kit";$setup="$kit/Setup";$stage="$setup/runtime"
$names=Get-Content "$root/setup/names601.json" -Raw|ConvertFrom-Json
$binary="$dest/client"
dotnet publish "$root/src/CatCursorCompact.csproj" -c Release -r win-x64 --self-contained true -o $binary -p:RuntimeFrameworkVersion=10.0.16 -p:SatelliteResourceLanguages=en -p:UseSharedCompilation=false
if($LASTEXITCODE){throw 'Application compilation failed'}
foreach($file in Get-ChildItem $binary -File -Recurse|Where-Object Extension -ne '.pdb'){
    $key='App/'+[IO.Path]::GetRelativePath($binary,$file.FullName).Replace('\','/')
    if($key -notin $names){throw "Unexpected runtime file $key"}
    Copy-Item -LiteralPath $file.FullName -Destination "$stage/$key" -Force
}
& "$root/launcher/Build.ps1" "$stage/App"
& "$root/window/Build.ps1"
Copy-Item "$root/launcher/Start.exe" "$stage/Cat Cursor with dot.exe" -Force
Copy-Item "$root/window/Prepare Cat Cursor.exe" $kit -Force
Copy-Item "$root/packaging/Read me.txt" $stage -Force
Copy-Item "$root/packaging/Start here.txt" $kit -Force
Copy-Item "$root/setup/prepare.cjs" $setup -Force
$manifest=[ordered]@{}
foreach($key in $names){
    $file=Get-Item -LiteralPath "$stage/$key"
    $manifest[$key]=@($file.Length,(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant())
}
if((Get-ChildItem $stage -Recurse -File).Count -ne $names.Count){throw 'Unexpected file count'}
[IO.File]::WriteAllText("$setup/v601.json",($manifest|ConvertTo-Json -Depth 5 -Compress))
if($KitOnly){Write-Output $kit;return}
& "$setup/node.exe" "$setup/prepare.cjs"
if($LASTEXITCODE){throw 'Offline verification failed'}
Write-Output "$kit/Cat Cursor Compact/App"
