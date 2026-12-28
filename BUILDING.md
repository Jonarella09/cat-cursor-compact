# Build and check 6.0.2

Use Windows 11 x64, PowerShell 7.2 or later, the .NET 10 SDK and Visual Studio C++ x64 build tools with a Windows SDK. Start from a short, writable path. Restore requires access to NuGet or a populated package cache.

Use 6.0.1 as the verified input for the animation and runtime files. Download the [original 6.0.1 kit](https://github.com/Jonarella09/cat-cursor-compact/releases/download/v6.0.1/CatCursor-6.0.1-Setup-x64.zip). The build checks its SHA-256 before extracting it. Run the following in the repository root.

```powershell
./build.ps1 -KitZip "$HOME/Downloads/CatCursor-6.0.1-Setup-x64.zip"
```

The script compiles the managed client, the C++ launcher and the setup window. It reuses the native renderer libraries, prepared animation banks, supporting data, notices and setup runtime from the verified kit. These inputs require the kit even when rebuilding from the source archive. The build pins .NET 10.0.16 x64. Compiler timestamps can change binary hashes. Each build writes a matching manifest to its own copy.

For a kit without running preparation, append `-KitOnly`. Each run creates a new directory under `out`. The setup script checks the published files and moves the verified directory into place on the same volume. Older updaters expect `Setup/node.exe` and `Setup/prepare.cjs`. The installed application uses neither. Old preparation sources remain under `legacy5` for reference. Use the v5.0.1 tag to rebuild that release.

## Run the release checks

Use a disposable copy from the build. Pass the path printed at the end. The Node tests can use the bundled setup runtime.

```powershell
./test.ps1 -App 'D:/work/out/example/Cat Cursor Offline Kit/Cat Cursor Compact/App'
node --test tests/setup.cjs
```

The Windows checks exercise settings, transfer, cleanup and animation with hidden test windows and local fixtures. The release tests simulate GitHub feeds. The setup tests cover repeated setup, incorrect hashes, incomplete files and an existing install. Keep live settings and private artwork out of the repository. See [the release checklist](RELEASE-CHECKS.md) for scope and limitations.
