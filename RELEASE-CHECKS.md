# Cat Cursor Compact 6.0.2 release checks

## Start and Windows Search

- Interactive setup verifies the app before registering a per-user Start menu shortcut. The update worker waits for the final location. The app checks the shortcut once per launch on a separate thread.
- The link test exercises first setup, a matching shortcut without a rewrite, a missing link, an existing older path, a missing older path, an explicit opt-out, re-enabling and a conflicting shortcut. It runs in an isolated folder.
- Eight setup cases cover the interactive and update paths, repeated installation, incomplete or modified downloads and protection of existing folders.
- Upgrade fixtures cover 5.0.1 and 6.0.1. The installer and updater preserve the existing data layout. The 6.0.1 kit still supplies the binary dependencies for a source rebuild.
- Windows controls Search results. Script policy, restricted Start folders, a conflicting link or a slow catalog refresh can affect discovery. Check with Get-StartApps and with a real search after the upgrade.
- Follow up on managed and redirected Windows profiles, a second physical PC and system search policies. Keep the earlier hardware and motion checklist below.

## 6.0.1 release baseline

## Scope and evidence

This pass covered the Windows 11 x64 client, settings, tray, setup, updates and the upgrade from the public 5.0.1 layout. Coat Studio editing and a new companion behavior system remain outside this release pass. The installer bundles the desktop runtime and 52 animation banks. Setup verifies 341 files, then moves the verified folder into place. It no longer builds the animation banks on the recipient’s PC.

| Area | Result on the test PC |
| --- | --- |
| Setup and packaging | Clean ZIP extraction, offline verification, C++ setup window and launcher checks passed. The source rebuild produced a verified kit. Seven setup tests passed, including damaged and incomplete files, a second launch, and refusing to overwrite an installation. |
| Version and delivery | The public 5.0.1 client code accepted the 6.0.1 release fixture, opened the actual ZIP, ran preparation and staged all 341 files. A separate test rejected malformed paths and release records. |
| Personal data | Tested transfer from 5.0.1 and 6.0.0 fixtures, saved coats, favorites, rotation, app rules, startup options, pointer color, backup and restore. Cleanup preserved personal, modified and unlisted files. A regression test checks all three old coat maps. |
| Settings and tray | Reviewed both themes. Exercised keyboard controls, size limits, shape and outline controls, profile switches, theme settings, tray actions, search and Windows shortcut fixtures. |
| Pointer and motion | Checked 64 pointer mode combinations, text input notifications, idle, waking, click and drag transitions, menu fixtures, scroll reversals, gestures, precision mode and hidden pointer handling. |
| Display and memory | Checked monitor edges, hidden windows, renderer switching, composition and fallback paths. Tora and custom coats released cached pixel pages after fading and resumed. |
| Alerts | Simulated major versions, optional important fixes, manual patch checks, opt-out, suppression after restart, withdrawn releases and download actions. |

The release suite passed 35 distinct Windows test invocations, plus keyboard and numeric slider checks and the seven setup cases. The test input uses synthetic data. No live install was overwritten.

## Timing

One hidden-window run per build on the same PC. The harness draws an arc for three seconds per target, always starting at 60 Hz. Times include rendering and scheduling. The test cannot measure physical scanout or the full compositor cost.

| Target | Preview 14 Quality | 6.0.1 | 6.0.1 p95 gap |
| ---: | ---: | ---: | ---: |
| 60 Hz | 56.96 Hz | 56.94 Hz | 17.22 ms |
| 72 Hz | 71.99 Hz | 71.99 Hz | 14.33 ms |
| 120 Hz | 120.01 Hz | 120.00 Hz | 8.79 ms |
| 144 Hz | 144.02 Hz | 144.02 Hz | 7.47 ms |

The separate four-second idle test counted 545 and 546 distinct tail poses out of 576 possible for Black and Orange. The earlier test held only 512 samples and measured the lower-frequency base pose. We updated the measurement and kept the animation engine unchanged.

## Follow-up checklist

- [ ] Repeat the first 60 Hz sample after warmup and with a randomized rate order. Trace the first long gap before changing the renderer. Measure CPU, GPU and desktop composition separately.
- [ ] Run a complete live 5.0.1 restart and rollback on a second Windows 11 PC. Check personal settings, links, painted coats and the old folder after an interrupted update.
- [ ] Test Intel and AMD integrated graphics, battery mode, display hot-plug, mixed scaling, lock and unlock, remote sessions, multi-monitor full-screen playback and restored pointer visibility.
- [ ] Test keyboard-only navigation and screen readers at larger text sizes. Check text editing across browsers, password fields, input methods, legacy menus and full-screen applications.
- [ ] Investigate a smaller update download and code signing. Confirm artwork redistribution permissions before broader distribution.

## Companion design for a future release

Give each walk a destination, an activity and a return path. Pick destinations from visible work areas and taskbar edges. Avoid active menus, text fields, presentation windows and excluded apps. Keep a short memory of routes and effects so the cat can vary what it does. Let energy, curiosity and affection influence pauses and choices. Preserve the current heading, paw phase and tail motion when the user interrupts. Stop on input, on lock or when rules hide the cat. Use a single wake deadline while resting.

Test the design with recorded paths and a repeatable random seed. Track repeated routes, missed pointer handoffs, active time, frame gaps and power use. Ship it behind the existing opt-in control only after long sessions and mixed-display tests.
