#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $KitZip,
    [string] $ReuseApp,
    [switch] $KitOnly
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$zip = (Resolve-Path -LiteralPath $KitZip).Path
$expected = @(
    'a54f6bf8d9e3f5a148d0162bb77cdac38f86399f63c95f84b6864b58b31737d3' # 5.0.1
    'd5ab858f2383147f61c5b1a3fb017ecd135b70f6ee5ee5b3ea0b87b0a37c1d9d' # 5.0.0 Setup 2
    'f8db4101557221f7609eee56950a7ac6b6c0eeb9cf7b290fd94055abb8322d9d' # Original 5.0.0
)
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -notin $expected) {
    throw 'Supply an unmodified offline setup ZIP from v5.0.1 or v5.0.0.'
}
if ($ReuseApp) {
    if ($KitOnly) { throw 'Use either -ReuseApp or -KitOnly.' }
    $ReuseApp = (Resolve-Path -LiteralPath $ReuseApp).Path
}
$dest = Join-Path $root ('out/' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$kit = Join-Path $dest 'Cat Cursor Offline Kit'
$setup = Join-Path $kit 'Setup'
$runtime = Join-Path $setup 'runtime'
# Match the setup output tree, including the longest installed notice.
if ($kit.Length -gt 170) { throw "The output folder path is $($kit.Length) characters (max 170). Clone into a shorter path." }
New-Item -ItemType Directory -Path $dest | Out-Null
# The verified kit provides the exact .NET runtime, JS dependencies, reference
# material, cursor and notices. Replace all project-owned build products.
[System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $dest)
Copy-Item -LiteralPath "$root/packaging/Start here.txt" -Destination $kit -Force
Copy-Item -LiteralPath "$root/packaging/Read me.txt" -Destination $runtime -Force
$manifest = Get-Content -Raw -LiteralPath "$root/setup/v500.json" | ConvertFrom-Json -AsHashtable
Copy-Item "$root/setup/*" -Destination $setup -Recurse -Force
foreach ($project in 'src/CatCursorCompact','maps/FastGenerator') {
    $name = Split-Path $project -Leaf
    $publish = Join-Path $dest $name
    dotnet publish "$root/$project.csproj" -c Release -r win-x64 --self-contained true -o $publish -p:UseAppHost=true -p:RuntimeFrameworkVersion=10.0.16 -p:UseSharedCompilation=false --nologo -v:q
    if ($LASTEXITCODE) { throw "Could not publish $name." }
    $target = if ($name -eq 'FastGenerator') { "$setup/tools" } else { "$runtime/App" }
    foreach ($suffix in '.exe','.dll','.runtimeconfig.json','.deps.json') {
        Copy-Item -LiteralPath "$publish/$name$suffix" -Destination $target -Force
    }
}
& "$root/launcher/Build.ps1" -RuntimeApp "$runtime/App" -Manifest $manifest
& "$root/window/Build.ps1"
Copy-Item -LiteralPath "$root/launcher/Start.exe" -Destination "$runtime/Cat Cursor with dot.exe" -Force
Copy-Item -LiteralPath "$root/window/Prepare Cat Cursor.exe" -Destination $kit -Force

# Only update hashes for the locally built components. All generated art
# and the rest of the runtime must still match the release byte for byte.
$local = @('Read me.txt','Cat Cursor with dot.exe','App/CatCursorCompact.dll','App/CatCursorCompact.exe',
           'App/CatCursorCompact.runtimeconfig.json','App/CatCursorCompact.deps.json')
foreach ($file in $local) {
    $path = Join-Path $runtime $file
    $manifest[$file] = @((Get-Item -LiteralPath $path).Length, (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant())
}
$total = [long](($manifest.Values | ForEach-Object { $_[0] } | Measure-Object -Sum).Sum)
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$setup/v500.json" -Encoding utf8NoBOM
$prepare = Get-Content -LiteralPath "$setup/prepare.cjs" -Raw
($prepare -replace 'const referenceTotal=\d+;', "const referenceTotal=$total;").Replace(
    'matched the 5.0.1 build manifest.', 'matched the local build manifest.') |
    Set-Content -LiteralPath "$setup/prepare.cjs" -Encoding utf8NoBOM
if ($KitOnly) { Write-Host "Offline kit ready in $kit"; return }

if ($ReuseApp) {
    $work = Join-Path $setup 'work'
    $app = New-Item -ItemType Directory -Path "$work/stage/App" -Force
    Set-Content -LiteralPath "$work/kit-version" -Value '5.0.1-1' -Encoding utf8NoBOM -NoNewline
    foreach ($entry in $manifest.Keys) {
        if ($entry -notmatch '^App/[^/]+\.(frames|rig)$') { continue }
        $path = Join-Path $ReuseApp $entry.Substring(4)
        if ((Test-Path -LiteralPath $path -PathType Leaf) -and
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $manifest[$entry][1]) {
            Copy-Item -LiteralPath $path -Destination $app.FullName
        }
    }
}
& "$setup/node.exe" "$setup/prepare.cjs"
if ($LASTEXITCODE) { throw "Preparation failed. See $setup/setup.log" }
Write-Host "Ready in $kit/Cat Cursor Compact"
