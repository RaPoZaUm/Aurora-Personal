# Aurora Personal

A trimmed copy of [Aurora RGB](https://github.com/Aurora-RGB/Aurora) (MIT licensed, based on v384) for a Logitech G915 X setup.

## What changed from upstream

- **Devices:** only `Logitech (RGB.NET)` remains. All other device modules (Corsair, OpenRGB, Razer, SteelSeries, Asus, MSI, Wooting, CoolerMaster, Roccat, Yeelight, Dualshock 4, HP Omen, LightFX, Creative, Drevo, Ducky, Clevo, Uniwill, Bloody, AtmoOrb, UnifiedHID, Vulcan and the legacy Logitech SDK device) were removed, along with their NuGet packages and vendor DLLs. Custom device scripts and plugins still load if added later.
- **Updates:** the auto-updater never runs, so an official release can't overwrite this build. Instead, Aurora checks GitHub once a day and shows a notification (once per version) when official Aurora has a release newer than this fork's base (`UpstreamWatch.BaseVersion`, currently 384), as a cue to review and merge it by hand. Settings → About shows the status, with a Check now button and an on/off option. Bump `BaseVersion` after merging.
- **Fix: keyboard after unlocking.** Upstream shut the Logitech keyboard down on lock but then skipped reconnecting on unlock, because it checked "is it connected?" right after disconnecting it. The unlock handler now reconnects it about 4 seconds after unlocking.
- **Kept as-is:** every game/app profile, hardware sensors, audio visualizer, media info, Razer Chroma and iCUE game-lighting emulation, Logitech Lightsync.
- **Build:** `.github/workflows/personal-build.yml` builds on GitHub's Windows machines and publishes the installer under Releases.
- **Restart devices:** the ↻ button at the bottom of the sidebar (also the tray menu and Settings → Devices) reconnects the keyboard. "Restart devices automatically a few seconds after unlocking Windows" (Settings → Devices, on by default) does it 5 seconds after every unlock. It is the only reconnect after unlocking: logs showed that re-initialising Logitech's SDK inside the running device process finds the keyboard but doesn't reliably bring the lighting back, while a fresh process does.
- **Update watchdog:** if a connected keyboard gets no update for 30 seconds while Windows is unlocked (Settings → Devices shows `0(0) ms`; healthy is about `60(0) ms`), the device process logs `[Update check] ... lighting is stuck` and asks Aurora to restart fully, at most once every 15 minutes (time kept in `%AppData%\Aurora\watchdog-last-restart.txt`). Seen on 2026-10-22: restarting only the device process left the keyboard black, a full restart fixed it. Each connection also logs how many updates reached the keyboard in its first 15 seconds.

## Interface redesign

Built on the `ui-refresh` and `ui-theme` branches (test builds 385.x and 386.x) and merged into `main` on 2026-10-21. The branches are kept for reference; only `main` builds now.

- **Step 1, cleanup:** Settings opens on General; tabs renamed (Devices, Layouts & Game Integrations, Modules & Sensors, Key Mapping, Troubleshooting); the Updates tab is gone (the updater is disabled); headset and mousepad options are hidden; the LightFX patch is folded into a collapsed "Older games" section. Hidden options keep their saved values.
- **Step 2, profiles sidebar:** the sidebar shows names next to icons, has a search box (Esc clears) and three sections: Pinned, Apps & integrations, and a collapsed Other games group. Right-click a profile and choose "Pin to top" to move it into Pinned. On first run the pinned list is seeded with your own custom profiles plus Dota 2 and Dishonored. The « button collapses the sidebar to icons only. The green bar marks the profile lighting the keyboard right now and refreshes every second.
- **Step 2b, sidebar editing:** Desktop is always first. The Edit button ticks several profiles at once to Hide, Unhide, Turn off, Turn on, or Delete (delete only applies to profiles you added yourself), with Select all per section. Right-click → Rename… sets the sidebar name (profiles you add default to the program name instead of "Generic Application"); Change icon… takes an image or a game's .exe. New profiles you add go straight into Pinned.
- **Step 3, layers:** the layers column is wider (270 px). Each layer shows its full name with its type underneath, a swatch of its main colour, and fades when turned off. Lighting-profile names are no longer cut at 24 characters. The layer editor has a cleaner name/type row and three labelled tabs (Effect, Opacity & excluded keys, Conditions) instead of two unlabelled icon buttons that opened blurred overlays.
- **Edit bar:** the edit-mode actions are a single row of icon buttons (hide, unhide, turn off, turn on, delete) with tooltips.
- **Middle column:** sections open and close with a short (0.2 s) animation, the open section's header is blue, and Overview shows a summary of the selected profile (status, whether it is lighting the keyboard now, what starts it, lighting profile, layer counts).

## Windows 11 look

- **Step 4a, groundwork:** the control palette (`Themes/MetroDark/Theme.Colors.xaml`) is retuned to Windows 11 dark greys with the Windows-blue accent and brighter text; buttons, combo boxes and text boxes have 4 px rounded corners. Panels use shared colours from `Themes/Fluent/Fluent.Tokens.xaml` (cards with a thin outline, softer header strips, Segoe UI Variable font) instead of hard-coded blacks. The dark-red window base is gone, and the keyboard-colour tint behind the window is much fainter.
