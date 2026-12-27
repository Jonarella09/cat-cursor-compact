# Cat Cursor Compact

**5.0.1 Direct · Windows 11 x64**

A little cat follows the pointer, reaches for clicks and settles down when you stop moving. Pick one of 17 coats, paint your own in Coat Studio or switch back to the Windows cursor in selected apps.

[**Download 5.0.1 for Windows · 95.7 MB**](https://github.com/Jonarella09/cat-cursor-compact/releases/download/v5.0.1/CatCursor-5.0.1-Setup-x64.zip) · [Try the coat preview](https://jonarella09.github.io/cat-cursor-compact/) · [Release notes](https://github.com/Jonarella09/cat-cursor-compact/releases/tag/v5.0.1) · [Build from source](BUILDING.md)

## What changed in 5.0.1

Windows could treat the transparent overlay as a full-screen app and turn on Do Not Disturb. The overlay now stays smaller than the display, even at the edges. When the cat hides while you type, it no longer asks Windows to activate or reorder windows.

**Upgrading from 5.0.0?** Download the ZIP above. In 5.0.0 and earlier, **Updates → Check now** only offers major releases and skips this patch.

## Install

1. Save and close Coat Studio if it’s open. Download **CatCursor-5.0.1-Setup-x64.zip**. The Windows executables are unsigned. Check the SHA-256 digest against the release notes.
2. Choose **Extract All** and use a new writable folder. We recommend 3 GB free on that drive. The kit builds the animation data locally.
3. Run **Prepare Cat Cursor.exe**, select **Start** and let it finish verifying the files. If setup stops, choose **Open log** for details.
4. Exit any previous copy from the tray. In **Cat Cursor Compact**, open **Cat Cursor with dot.exe**. To keep the Windows pointer, open **App/CatCursorCompact.exe**.

## Keep your cat

Accept the transfer prompt if offered. Keep your previous folder until you’ve checked your coat, preferences, app rules and **Movement → Start with Windows**. To import a painted coat manually, choose **Updates → Import coat** and select **App/My cat.json** from the old folder.

## Future updates

From 5.0.1, **Updates → Check now** shows the latest stable release with a short changelog. Choose **Install fix** for patches, **Update now** for feature releases or **Upgrade now** for a new major version. Automatic alerts remain major-only. Save and close Coat Studio first.

The official updater verifies the ZIP, transfers your coat and settings and checks the restart before reclaiming old program files. Keep **Installed files.json** beside the **App** folder. Modified files and personal files stay in the previous folder. Manually downloaded ZIPs and separate installations stay untouched.

## Source

The [Windows app](src), [launchers](launcher), [setup window](window), [coat map generator](maps), [preparation scripts](setup) and [website](docs) are here. To build [5.0.1](https://github.com/Jonarella09/cat-cursor-compact/tree/v5.0.1), you also need a Windows setup ZIP for the runtime and animation dependencies.

Original cat and motion reference by [@bitan_builds](https://cat-cursor-xi.vercel.app/#play). See the offline kit for third-party notices.
