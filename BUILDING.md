# Build 5.0.0 Direct

Use a short writable checkout path on Windows 11 x64. You need PowerShell 7.2 or newer, the .NET 10 SDK, Visual Studio 2022 Build Tools with Desktop development with C++ and a Windows SDK. Allow several GB for the runtime, intermediate data and output. The first .NET restore may need NuGet access. The tested SDK is 10.0.100 with the 10.0.16 runtime packs.

## Build inputs

Download [CatCursor-5.0.0-Setup2-x64.zip](https://github.com/Jonarella09/cat-cursor-compact/releases/download/v5.0.0/CatCursor-5.0.0-Setup2-x64.zip) and leave it zipped. The build checks its SHA-256 before extraction. It also accepts the original unmodified 5.0.0 kit.

```
d5ab858f2383147f61c5b1a3fb017ecd135b70f6ee5ee5b3ea0b87b0a37c1d9d
```

This repository contains the desktop app, updater, Coat Studio, both native programs, coat map generator and the setup scripts. It depends on the **5.0.0 kit** for the versioned Node and .NET runtimes, canvas module, original motion reference, bundled rig script, dot cursor and notices. Those dependencies are kept in the release download. The public source archive alone cannot produce a runnable cursor.

## Compile and prepare a new copy

Run in PowerShell from the repository root. Change the ZIP path to match your machine.

```powershell
./build.ps1 -KitZip "$HOME/Downloads/CatCursor-5.0.0-Setup2-x64.zip"
```

Each run creates a new folder under `out`. It compiles both C# projects and the C++ launcher and preparation window. The preparation script generates the frame banks, rigs, paint coordinates and coat maps, verifies the 392 prepared files and tests the launcher with `--check`. It leaves the desktop cursor alone.

- For a faster rebuild, append `-ReuseApp 'D:/Cats/Cat Cursor Compact/App'`. Only matching .frames and .rig files pass the release hash check. The coat maps are regenerated. Personal settings, saved designs, rules and executables are excluded from reuse.
- To build just the setup kit, append `-KitOnly`. Run **Prepare Cat Cursor.exe** in the resulting **Cat Cursor Offline Kit** folder to prepare the app later.
- Native compiler timestamps may change. The build writes checksums for locally compiled files into the output kit. The checked-in [release manifest](setup/v500.json) stays unchanged. Changes to animation output require a deliberate update to the relevant reference hashes.

## Test offline setup

Run `node --test tests/setup.cjs` with Node 22.20.0 or use the supplied
`Setup/node.exe`. These tests use simulated Windows paths and free space.
They cover a 150-character folder, the 170-character limit for this build,
resume credit, and failures before the first write.

For a release check, extract the full ZIP into a new writable folder with
a 150-character path including the kit name. Run **Prepare Cat Cursor.exe**
and check that **Setup/setup.log** records the volume, free bytes, phases,
launcher result and all 392 matching files. Use **Open log** after an error.
Review paths in the log before sharing it.

## Test a prepared build

Pass the new copy's **App** directory to the test runner. This example selects the latest build.

```powershell
$latest = Get-ChildItem ./out -Directory | Sort-Object Name -Descending | Select-Object -First 1
./test.ps1 -App (Join-Path $latest.FullName 'Cat Cursor Offline Kit/Cat Cursor Compact/App')
```

The 25 offline checks cover update selection, migration and rollback, input, rendering, presets, painting and UI. Use an interactive Windows desktop for the rendering tests. Logs and test images go to `Checks`. A failed check returns an error. The release fixture simulates GitHub responses.

## Sign-in and updates

In builds with **Movement → Start with Windows**, the switch controls a single per-user Windows Run entry. It points to the quoted path of the current app and includes `--dot` when the dot is enabled. Startup applies after sign-in. Windows can separately disable the entry under Settings → Apps → Startup.

Direct updates replace the app at the original path. A fresh copy in a different folder can offer to transfer the registered copy’s data and sign-in setting. Keep the original until you have verified the new one. Declining leaves the registration unchanged. Importing a coat alone does not enable startup. Saved designs and settings stay on the PC.

The migration test uses a simulated Run entry, exercises both dot modes, stages a folder swap and rollback with a painted coat, and verifies relocation to a folder with spaces. For a release check, confirm the per-user entry on a Windows test account and check that the app opens after signing in.

## Website

[docs/index.html](docs/index.html) runs as a static page. Its six coat previews use the 26 frames and 720 ms timing of the first trick in [CatScene.cs](src/CatScene.cs). The head icons come from [Coats.cs](src/Coats.cs). The Fraunces typeface is distributed under the [SIL Open Font License](docs/Fraunces-OFL.txt).

For a new major release, update the release links, version, file size, digest and setup guidance in the site and README together.
