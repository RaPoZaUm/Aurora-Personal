# Aurora Personal

> **Unofficial personal fork.** This is not the official Aurora app and is not affiliated with, endorsed by or supported by the [Aurora-RGB](https://github.com/Aurora-RGB) project or its contributors. For the official app, go to **[github.com/Aurora-RGB/Aurora](https://github.com/Aurora-RGB/Aurora)**. Please don't report problems with this fork to the official project.

Aurora Personal is a trimmed build of [Aurora RGB](https://github.com/Aurora-RGB/Aurora), based on upstream v384, that I maintain for my own Logitech keyboard. It is shared as-is in case it is useful to someone else.

## What's different from upstream

- **Logitech only.** Every device module except `Logitech (RGB.NET)` is removed, with its packages and vendor DLLs. Custom device scripts and plugins still load.
- **No auto-updater.** Official releases can't overwrite this build. Instead, Aurora checks once a day and shows a notification when official Aurora has a newer release, so it can be merged by hand.
- **Fluent-style interface.** Windows 11 dark palette and rounded controls, a profiles sidebar with names, search, pinning and bulk editing, a clearer layer list and layer editor, and a reorganised Settings window.
- **Unlock watchdog.** The keyboard is reconnected a few seconds after unlocking Windows (upstream skipped this), there's a manual **Restart devices** button, and if the keyboard stops receiving updates for 10 seconds Aurora restarts itself (at most once every 15 minutes).
- **Stability fixes.** Lost frame signals between Aurora and its device process, an audio deadlock that froze all lighting, a crash when restarting devices, and Dota 2 updates rejected while spectating.
- **Kept:** all game and app profiles, hardware sensors, the audio visualizer, media info, Razer Chroma and iCUE game-lighting emulation, and Logitech Lightsync.

The full list, with the reasoning behind each change, is in [PERSONAL.md](PERSONAL.md).

## Getting a build

Builds are made by GitHub Actions ([`personal-build.yml`](.github/workflows/personal-build.yml)) on every change to `main` and published on the [Releases](../../releases) page as an installer (`Aurora-setup-v384.N.exe`) and a zip. Versions are `384.<build number>`: 384 is the upstream version this fork is based on.

The builds are not code-signed, so Windows SmartScreen may warn on first run.

## Known limitations

- **Logitech devices only.** Other brands won't be detected. Use the [official Aurora](https://github.com/Aurora-RGB/Aurora/releases) for them.
- **Tested on one setup** (a Logitech G915 X on Windows 11). Other Logitech devices should work through RGB.NET but haven't been tried.
- **It replaces official Aurora.** The installer uses the same install folder and settings folder (`%AppData%\Aurora`) as the official app, so don't run both. Back up `%AppData%\Aurora` before switching.
- **Behind upstream.** Upstream fixes and new game profiles arrive only when I merge them by hand.
- **Diagnostic logging.** Some temporary `[Diag]` logging is still in place while the unlock issue is investigated.
- **Personal project.** Issues are welcome but there's no support commitment, and features outside my own setup are unlikely to be added.

## Credits and licence

Aurora was created by Anton Pupkov and is developed by the [Aurora-RGB contributors](https://github.com/Aurora-RGB/Aurora#contributors-). All credit for Aurora itself goes to them; this fork only trims and changes it. The original project README, including the contributor list, is kept in [readme/UPSTREAM-README.md](readme/UPSTREAM-README.md).

This fork is released under the same [MIT licence](LICENSE) as upstream. The original copyright notice is kept unchanged. Third-party components keep their own licences (for example [ColorBox](Project-Aurora/ColorBox/LICENSE.txt)).

"Aurora" and its logo belong to the Aurora-RGB project and are used here only to identify where this fork comes from.
