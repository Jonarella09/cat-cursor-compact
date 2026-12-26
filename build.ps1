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
$expected = 'e1d8044f5d00f1c0006f0295813d237b71497edddcc793c18d0d4234480c85ab'
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $expected) {
    throw 'Supply the unmodified CatCursorCompact-Offline-Setup-x64.zip from v4.0.0.'
}
if ($ReuseApp) {
    if ($KitOnly) { throw 'Use either -ReuseApp or -KitOnly.' }
    $ReuseApp = (Resolve-Path -LiteralPath $ReuseApp).Path
}
$dest = Join-Path $root ('out/' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$kit = Join-Path $dest 'Cat Cursor Offline Kit'
$setup = Join-Path $kit 'Setup'
$runtime = Join-Path $setup 'runtime'
if ($kit.Length -ge 144) { throw 'Clone into a shorter path.' }
New-Item -ItemType Directory -Path $dest | Out-Null
# The verified kit provides the exact .NET runtime, JS dependencies, reference
# material, cursor and notices. Replace all project-owned build products.
[System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $dest)
$manifest = Get-Content -Raw -LiteralPath "$root/setup/v400.json" | ConvertFrom-Json -AsHashtable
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
$local = @('Cat Cursor with dot.exe','App/CatCursorCompact.dll','App/CatCursorCompact.exe',
           'App/CatCursorCompact.runtimeconfig.json','App/CatCursorCompact.deps.json')
foreach ($file in $local) {
    $path = Join-Path $runtime $file
    $manifest[$file] = @((Get-Item -LiteralPath $path).Length, (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant())
}
$total = [long](($manifest.Values | ForEach-Object { $_[0] } | Measure-Object -Sum).Sum)
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$setup/v400.json" -Encoding utf8NoBOM
$prepare = Get-Content -LiteralPath "$setup/prepare.cjs" -Raw
$prepare.Replace('const referenceTotal=1544089107;', "const referenceTotal=$total;").Replace(
    'matched the original 4.0.0 release.', 'matched the local build manifest.') |
    Set-Content -LiteralPath "$setup/prepare.cjs" -Encoding utf8NoBOM
if ($KitOnly) { Write-Host "Offline kit ready in $kit"; return }

if ($ReuseApp) {
    $work = Join-Path $setup 'work'
    $app = New-Item -ItemType Directory -Path "$work/stage/App" -Force
    Set-Content -LiteralPath "$work/kit-version" -Value '4.0.0-1' -Encoding utf8NoBOM -NoNewline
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
