# Changelog

## 1.7.0-beta.7

- Add a Mog Mode switch beside the game picker on Display. Switch immediately with the saved default or restore every active display, without saving edits.
- Keep the switch in sync with the tray, hotkey, automatic sessions and restoration. Indicate an incomplete restore and let the user retry.

## 1.7.0-beta.6

- Ask Windows 11 to round the dashboard and dialog corners in Low, Balanced, High and Custom. Windows manages the frame and keeps snapped and maximized windows square.
- Check the Windows corner preference where available and sample idle redraws in every profile, both open and minimized.

## 1.7.0-beta.5

- Place the live automation status at the top left of the workspace, opposite the theme and window buttons. Move page titles and the game selector to a separate row.
- Center the studio credit beside Close and Save changes in a shorter footer.
- Give monitor and mode fields their full displayed height. Align game settings on wide screens, stack them in narrow windows and increase spacing between actions throughout the dashboard.

## 1.7.0-beta.4

- Combine theme and window controls in a draggable header. Refresh the dashboard typography, section icons, spacing and game preview.
- Add a static headset illustration to High. Keep local game artwork overrides and provide a switch to prefer Steam art.
- Add opt-in temporary disconnection of selected secondary displays for game sessions. Protect the primary and game targets. Recover the arrangement on final exit and prompt after an interruption.
- Keep display choices local and skip all layout changes during ten-second mode tests.

## 1.7.0-beta.3

- Move the game picker to the header, refresh the light and OLED themes, and compare resolutions with a scaled display diagram when game artwork is unavailable.
- Reuse one process scan across monitor profiles and the optional media watcher. Reuse the native entry buffer and skip decoding names with unrelated initials. Active games still use their existing process handles.
- Reduce work when opening a settings page and refreshing the list of supported modes.

## 1.7.0-beta.2

- Replace the four labeled accent buttons with 16 rectangular swatches. A checkmark identifies the selection. The palette supports keyboard navigation, hover names, and named radio buttons for assistive technology.

## 1.7.0-beta.1

- Show a dismissible, two-step welcome on the first dashboard and remember the choice independently of settings and recovery.
- Show matching, color-coded readiness and actionable details in the dashboard and tray. Recheck monitors after Windows device changes.
- Present game resolution, refresh and pixel count together. Align settings switches, refine dark and light surfaces and simplify game entry.

## 1.6.0-beta.1

- Open the dashboard on installation and manual launch. A second launch brings the existing window forward. Saving applies edits and stays on the current page.
- Use a wider default window, corrected picker alignment, a sun/moon pill and a Custom profile with four independent artwork and motion options.
- Choose resolution and refresh separately, set a monitor for each game, and pin monitor modes to the tray. Each target has its own restore timer and crash recovery file.
- Import selected SteamVR games across Steam libraries and choose local banners and logos.
- Preview imported settings before saving and check published releases on demand.
- Opt in to title-and-artist posts from Windows media sessions in the VRChat chatbox.

## 1.5.0-beta.1

- Update an existing installation in its registered folder, stage the replacement executable, preserve settings and startup, and relaunch after an interactive upgrade. Compatible running versions respond to the installer and can wait for a game to finish or an open draft to close.
- Try the default mode or a per-game override for ten seconds on the selected monitor. Confirm to keep that desktop mode or let the captured mode return. Record recovery information before touching the display.
- Introduce an OLED-black workspace, sun/moon button, switch-style settings, and short on-demand transitions. Choose Low, Balanced, or High in Appearance. Low bypasses game artwork and animation entirely.

## 1.4.0-beta.1

- Fix loading existing settings, game-specific modes and pending display recovery on Windows .NET Framework 4.8. Existing files use the same format.
- Theme the native Windows caption and retain standard window controls, snapping and resizing. Add the VR Mogger visor icon to the app, tray and setup.
- Reflow navigation into tabs on narrow windows, stack display controls when needed, and keep the save controls and single-line studio credit in the footer.
- Use a graphite and mint default, readable custom accents, and a static branded fallback when game artwork is unavailable.

## 1.3.0-beta.1

- Add Steam hero artwork and small logos to the selected game's display preview. Prefer local assets, downsize downloaded art, and cap retained cache data at 8 MiB.
- Match browsed Steam games by installation manifest. Support exact title lookup, explicit App ID linking, offline artwork and an accent-colored fallback.
- Add any-color accents, one-click artwork color matching, contrast-aware text, and a skippable two-stop tour. Automatically configure a supported primary-display mode for VRChat and Beat Saber on a clean install.
- Use native process snapshots while waiting, then lightweight handle checks during a match. Release artwork when leaving the preview.
- Include a separate Windows resource sampler.

## 1.2.0-beta.1

- Organize the native dashboard into Display, Games, and Preferences, with persistent dark and light themes.
- Compare a driver-reported desktop mode with the selected Mog Mode in a read-only wireframe preview, including a pixel count comparison and a headset flyby.
- Assign optional per-game modes and add VRChat or Beat Saber with one click. Keep the entering mode through overlapping games and capture the restore delay at session start.
- Read existing configurations and keep manual switching on the default mode.

## 1.1.0-beta.1

- Choose one connected desktop monitor; retain its identity and never substitute another display if it disconnects.
- Choose game and custom desktop modes from driver-reported lists.
- Capture the actual desktop mode before every session; retain the configurable custom desktop option.
- Save recovery information before switching. Restore on normal exit and offer recovery on next launch after an unfinished session.
- Retain failed restorations and retry with a delay; do not mark failed mode changes as successful.
- Keep manual restoration in effect until matching games close; add an automation pause control.
- Report settings, recovery, startup, and hotkey errors instead of silently claiming success.
- Preserve v1 settings on upgrade, with case-insensitive game deduplication.
- Add version metadata, an app icon, a per-user installer, portable packaging, and automated Windows regression tests.

## 1.0 prototype

The owner-tested single-file C# build supported primary-display switching, trigger programs, custom modes, restore delay, startup options, a tray menu, and Ctrl+Alt+F9. The exact uploaded source is preserved in the Git history before the beta implementation.
