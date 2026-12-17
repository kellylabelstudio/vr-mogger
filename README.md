# VR MOGGER

A Windows tray app that applies a resolution and refresh rate per game and monitor. Each monitor restores its own desktop after its last watched game closes.

**Kelly Label Studio × MK2XX2 · MIT licensed · Free beta**

## Beta status

Version **1.7.0-beta.7** adds a **Mog Mode** switch at the top right of **Display**. Turn it on to use the saved default immediately. Turn it off to restore all active displays, including any screens disconnected by Mog Mode. The preview selection and unsaved edits stay separate.

VR Mogger requests native Windows 11 rounded corners for the dashboard and app dialogs in every visual profile. Windows keeps the edges square when maximized, snapped or running in a virtual machine. The app sets this preference once per window handle. It adds no animation, polling or background rendering.

To see the headset artwork, select **Appearance → Visual profile → High** and choose **Save changes**. Balanced remains the default. A fresh install or the first dashboard opened after upgrading from a version before 1.7 offers **Take the quick tour** and **I’ll look around myself**. Either choice is remembered locally. You can replay the tour from Appearance.

## Use it

1. For an installed copy, run the new Setup EXE and select **Update**. Setup uses the registered folder and retains settings, pending recovery, and Windows startup registration. A running 1.4 or earlier build needs a one-time tray **Exit**. Future compatible builds can close automatically when idle, wait for a session to finish, and protect open edits. Keep the installer open while it waits. Setup reopens the app after an interactive upgrade.
2. For a portable copy, exit the old app and replace its EXE with the file from the Portable folder.
3. On a clean install, VR Mogger selects the primary monitor, enables VRChat and Beat Saber, and saves a supported mode. It prefers 1280 × 720 at 60 Hz and falls back to the current desktop mode. You can take the two-step tour or skip it immediately. If the monitor cannot be configured, the dashboard opens for setup.
4. Launch either game when ready. After the last matching game for a monitor closes, that monitor starts its restore delay. Use **Display** to choose a different monitor or default mode, **Games** for individual overrides, and **Preferences** for restoration and startup options. Choose **Save changes** after editing.

Use **Only trigger when SteamVR is running** if you want to avoid triggering for desktop-mode VRChat while SteamVR is closed. This checks SteamVR processes; it does not detect whether a headset is worn or which runtime a game actually uses.

The **Mog Mode** switch and **Ctrl+Alt+F9** perform the same action. The switch follows the tray, running games and restore delay. A manual session stays on until you restore it. Turning the switch off keeps the desktop restored for games already running on each monitor. Future launches still switch automatically. A centered switch means restoration is pending. Check the monitor connection and click again to retry. The tray also provides **Pause automation**, **Switch**, **Restore**, and **Settings**.

In **Games**, choose a target monitor or inherit the default. The resolution picker filters the adjacent refresh-rate picker to combinations offered by the driver. Games on different monitors switch and restore independently. Games sharing one monitor keep its first active mode until all of them close. If two games start together on the same monitor, list order breaks the tie. Secondary targets restore their captured mode. Pin a supported mode under **Display → Pin to tray**, then save.

### Other displays

On an extended desktop, open **Display → Other displays**. Choose the secondary screens to turn off in Mog Mode, select **Done**, then **Save changes**. All screens stay on by default. Saving and ten-second mode tests leave the layout alone. The preference stays on this PC.

When the first automatic or manual session starts, VR Mogger asks Windows to disconnect only the selected screens. Windows can move their open windows. A monitor may go into standby after losing its signal. Its power button and brightness settings are unchanged. The primary, default, active and assigned game monitors stay on. Mirrored layouts and screens without a stable identity are skipped.

VR Mogger requests the original arrangement back when the last session ends, including its restore delay. Pause, **Restore desktop now** and a normal tray exit also request restoration. If the PC restarts or the app stops unexpectedly, a marker prompts you to restore the Windows saved arrangement on relaunch. This can differ from a temporary layout. Cancel leaves recovery pending and blocks automatic switching. Reconnect missing displays and try **Restore desktop now** or use **Win+P → Extend** to recover manually.

**Games → Import from Steam** reads Steam’s installed manifests across local libraries when clicked. It lists recognized VR titles first. Use **Show other installed Steam games** for a title missing from SteamVR’s index. For an unfamiliar game, choose its actual executable in the game folder. Check the selections and save.

**Compare desktop** flips the preview between the current Windows mode and the selected game's draft mode. Its percentage compares desktop pixels per frame. **Artwork → Play headset flyby** sends a miniature headset across the banner. Both actions run entirely inside the preview. Switch themes in the upper right and choose **Save changes** to keep your preference.

**Test this mode** under Display temporarily applies the selected default mode to the target monitor. **Test game mode** under Games tries the selected game's override or inherited default. **Revert now**, closing the confirmation, or its ten-second timeout restores the desktop captured just before the test. **Keep on desktop** leaves the tested desktop mode in effect. Save changes separately to commit your game profile. An active session or pending recovery takes priority over starting a test.

## Automation status

| Label | Meaning |
| --- | --- |
| Green check · Ready | Automation is watching for configured games. |
| Red dash · Not ready | Automation is paused, all configured monitors are unavailable, or a game check or display switch failed. |
| Yellow exclamation · Action required | Setup needs attention, the watch list is empty, one of several monitors is missing, or a saved desktop could not be restored. |
| Blue ring · Session activity | A game mode, manual mode, test or restore delay is active. The label describes which. |

The upper left of the main area shows the status and, when there is room, the reason beside it. Hover over the badge or open the tray menu to read the full message in a narrow window. The status colors are independent of the selected accent. Windows monitor changes and the Refresh button update connection status.

## Artwork and appearance

The sun and moon switch between OLED black and light themes. Drag an empty part of the header to move the window or double-click to maximize and restore. The window buttons sit beside the theme switch. Windows high contrast retains the system title bar. Switch-style settings support the keyboard. **Appearance → Visual profile** controls only the open dashboard.

| Profile | Game artwork | Motion |
| --- | --- | --- |
| Low | Static brand image, no game artwork loading or downloading | Instant changes |
| Balanced (default) | Local and cached art, with downloads controlled by your switch | Short transitions and an optional flyby |
| High | Built-in headset image or custom artwork. Enable **Use Steam artwork** for game banners | More frequent redraws during short transitions and the optional flyby |
| Custom | Independent artwork switch | Separate switches for interface transitions, flyby and smoother motion |

Windows reduced-motion preferences take priority. Each profile uses the same tray watcher and display recovery. The optional media watcher runs only when sharing is enabled. Profiles are selected manually and saved with **Save changes**.

High loads the static illustration only on the visible Display page and releases its bitmap on page change or minimize. A custom banner or logo takes precedence.

For Steam artwork, choose a game above the Display banner. VR Mogger looks for a wide hero and logo in Steam's local artwork files, including per-app hash folders. If needed, it downloads still artwork for just that game. Browsing to a Steam executable matches the installation manifest even when its filename differs from the game title. An exact store-title lookup handles other names. An ambiguous match keeps the fallback. Use **Games → Artwork** to link a Steam App ID or choose a local PNG or JPEG banner and logo independently. Move or remove the file and automatic artwork takes over. Each chosen file can be up to 3 MiB and 6 megapixels. Choose **Use automatic artwork** to clear the local overrides.

**Artwork → Match accent to game** samples 96 points from the visible banner once and previews its dominant color. **Appearance** includes 16 solid color swatches and a full RGB picker under **Custom color…**. The current preset has a checkmark. Hover for a color name and hex value, or tab to the palette and use the arrow keys. The accent follows the navigation, save button, preview labels and offline banner. Text contrast adapts to your choice. **Look up game titles and download missing Steam artwork** controls online access. Online lookups send the App ID or the selected game's basename-derived title to Steam. The app can use local or previously downloaded artwork offline.

## VRChat chatbox

In VRChat, open the Action Menu and enable OSC under **OSC → Enabled**. In VR Mogger, enable **Preferences → VRChat chatbox → Share the playing title and artist** and save. The feature starts off. While VRChat runs, the app listens to Windows media events. It prefers the active playing session and falls back to another playing session. Spotify and other players, including browsers, can supply metadata through Windows. A changed track sends **Title — Artist** silently to the local VRChat OSC input at 127.0.0.1 port 9000. An unavailable artist leaves just the title. Pausing playback stops new posts. Chatbox text is visible to other players according to their VRChat settings.

## Backups and updates

**Preferences → Export saved settings** creates a portable INI backup. **Import settings** loads it into the dashboard for review. Select the connected monitors and save. This PC keeps its startup, secondary display and chatbox preferences. Local artwork files and paths stay on their original PC. **Check for updates** compares published GitHub releases, including numbered betas, with this build. Open the offered release page to download the installer. The app checks only when clicked.

## During play

With the dashboard closed, the tray has no image renderer or artwork download loop. While idle the watcher checks for games every five seconds. All monitors and the optional VRChat media check share at most one native process snapshot per poll. The watcher reuses a single buffer, skips unrelated initials before decoding names, and retains only matches for that poll. During a matched session it checks the game handle every two seconds, plus a SteamVR handle if required. It scans again when a tracked process exits or a driver, process-access issue, or settings change requires it. Display detection pauses when automation is paused or no triggers are configured. Opted-in media sharing checks for VRChat independently. Pending display restoration retains its retry timer.

Only one artwork load runs at a time. Changing the game, hiding the Display page, minimizing, or closing cancels the load and releases its displayed bitmaps. Hero thumbnails fit within 960 × 310 and logos within 240 × 88. Downloaded thumbnails live in an 8 MiB bounded cache under `%LocalAppData%\VRMogger\Artwork`. The game banner animates only when you choose **Play headset flyby**.

For a measurement on your own hardware, run `tools/Measure-VRMogger.ps1` in PowerShell with the app in the tray. Repeat during the same VR scene. It reports process CPU time, average percentage of one CPU core, and sampled working set and private memory over 60 seconds. The measurement tool runs separately from the app.

## Requirements and installation

- Windows 11 desktop; .NET Framework 4.8 or newer (included with Windows 11).
- The selected monitor must expose the requested mode through its Windows display driver.
- No QRes, AutoHotkey, Node.js, Python, game injection, administrator elevation, account, or runtime downloads are required by the app.
- The installer installs for the current user under `%LocalAppData%\Programs\VRMogger`. Startup is opt-in from Settings.
- The portable package does not install the program, but settings are still stored in AppData.

Beta binaries are unsigned. Windows may show an unrecognized-publisher or reputation warning. A warning is not proof that a file is safe or malicious; verify the source and release checksums. Do not disable Windows protection to use this app.

## Restoration and recovery

Before a display change, VR Mogger saves the original width, height, and integer refresh rate to a monitor-specific `monitor-*.recovery` file in `%AppData%\VRMogger`. It also reads the previous `recovery.ini` format. If it cannot save recovery data, it does not change the mode. Normal Exit attempts restoration immediately. Failed restoration retains the record and retries, including when a disconnected monitor returns.

After a crash, forced termination, or power loss, restoration cannot run immediately. On the next launch, the app asks whether to restore the unfinished session or retain the current mode. If a saved monitor cannot be found, the app does not substitute the primary monitor.

The app uses monitor interface identities when available. Some virtual drivers only expose adapter identities; a driver reinstall or topology change can require selecting the monitor again. Mode switching changes width, height and integer refresh. Only the optional Other displays feature changes the Windows desktop arrangement. The app leaves HDR, color profiles and headset settings alone. Driver-reported fractional refresh rates may be rounded by the Win32 mode API.

Existing v1 `config.ini` game names, modes, delay, and startup preferences are read on upgrade. The monitor picker must be saved on first upgrade. Original-mode restoration is enabled by default; the old desktop preset is retained as an optional custom mode.

## Build and test

On Windows, open PowerShell in this repository and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

You can also extract the source ZIP on Windows and double-click **Build-Portable.cmd**. It runs the same build and tests, then opens the `dist` folder on success. The build does not install or launch the tray app. A system policy restricting PowerShell scripts may require a trusted development environment.

The script uses the Windows .NET Framework C# compiler, runs the regression tests, and produces the executable and portable ZIP in `dist`. There are no NuGet dependencies. To also build the installer, install the official [NSIS tool](https://nsis.sourceforge.io/) on the build computer, then run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Installer
```

The GitHub Actions workflow performs the same Windows build and publishes packages, checksums, test output, and a generated settings-window preview as workflow artifacts. No release is automatically published. Hosted Windows runner tests do not establish Windows 11 hardware/VR compatibility; follow [the manual test guide](docs/TESTING.md) before promoting a beta.

## Support and contributions

This beta is free and open source. Feedback, reproducible bug reports, and contributions are welcome. Include your Windows version, GPU/driver, selected monitor, requested modes, game names, and whether SteamVR-only mode was enabled. Avoid posting private configuration or account details.

Optional donations can support development once an official donation destination is configured. No payment or donation account is created by installing the app.

## License

The dashboard bundles Mogger Sans, a subset of DM Sans in two static weights. Its [SIL Open Font License](assets/DM-Sans-OFL.txt) is also embedded in the executable. The fonts are private to the app.

[MIT](LICENSE). You may use, modify, redistribute, and sell copies subject to the license notices. Open source does not grant rights to claim that modified builds are official Kelly Label Studio or MK2XX2 releases.
