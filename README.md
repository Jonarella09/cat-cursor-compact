# Cat Cursor Compact

**5.0.0 Direct · Windows 11 x64**

A little cat follows the pointer, reaches for clicks and settles down when you stop moving. Pick one of 17 coats, paint your own in Coat Studio or switch back to the Windows cursor in selected apps.

[**Download for Windows · Setup 2**](https://github.com/Jonarella09/cat-cursor-compact/releases/download/v5.0.0/CatCursor-5.0.0-Setup2-x64.zip) · [Try the coat preview](https://jonarella09.github.io/cat-cursor-compact/) · [Release notes](https://github.com/Jonarella09/cat-cursor-compact/releases/tag/v5.0.0) · [Build from source](BUILDING.md)

**Setup 2 fixes a problem with long folder paths.** If you already run 5.0.0, you’re up to date. If installation stopped, extract the new ZIP to a fresh folder. Choose **Open log** on the error screen for details.

## New in 5.0.0

- **Palette previews.** Open **Coat Studio → Coat pattern** or **Try a palette** to see all five colors beside each name before choosing.
- **Start with Windows.** In **Movement**, turn on **Start with Windows** to launch after sign-in for your account. The setting remembers your cursor dot preference. You can turn it off at any time.

## Install

1. Download **CatCursor-5.0.0-Setup2-x64.zip** (95.6 MB). The Windows executables are unsigned. Check the SHA-256 digest against the release notes.
2. Choose **Extract All** and use a new writable folder. We recommend 3 GB free on that drive. The kit builds the animation data locally.
3. Run **Prepare Cat Cursor.exe**, select **Start** and let it finish verifying the files.
4. Exit any previous copy from the tray. In **Cat Cursor Compact**, open **Cat Cursor with dot.exe**. To keep the Windows pointer, open **App/CatCursorCompact.exe**.

## Update and keep your cat

Save and close Coat Studio. Right-click the tray icon and choose **Updates → Check now**.

- **Update now** replaces the app in place, keeps the previous folder for rollback and restarts the cursor. Leave the app running and allow 4 GB free.
- **Download ZIP** opens the download in your browser on earlier versions. Follow the installation steps above. Accept the transfer prompt when it appears.

Keep the previous folder until you have checked your coat, settings and app rules. To bring a painted coat to another PC, copy **App/My cat.json** from your old folder and select it under **Updates → Import coat**.

Automatic checks contact GitHub for stable major releases. You can turn them off under **Updates**. Installation starts only when you choose it.

## Source

The [Windows app](src), [launchers](launcher), [setup window](window), [coat map generator](maps), [preparation scripts](setup) and [website](docs) are here. The [Setup 2 tag](https://github.com/Jonarella09/cat-cursor-compact/tree/v5.0.0-setup.2) includes the updated installer for 5.0.0. Building also requires its Windows setup ZIP for runtime and animation dependencies.

Original cat and motion reference by [@bitan_builds](https://cat-cursor-xi.vercel.app/#play). See the offline kit for third-party notices.
