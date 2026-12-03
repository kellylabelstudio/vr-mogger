# VR MOGGER

A Windows tray app that changes one selected desktop display's resolution and refresh rate when chosen games run, then restores it after a configurable delay.

**Kelly Label Studio × MK2XX2 · MIT licensed · Free beta**

## Beta status

Version **1.5.0-beta.1** adds guided in-place upgrades, a ten-second display test, and OLED black with native switch controls and three visual profiles. This is a beta: automated tests and Windows builds do not replace testing with real monitors, SteamVR, and games. No FPS improvement or fixed memory footprint is promised. The desktop display is separate from the headset's render resolution.

## Use it

1. For an installed copy, run the new Setup EXE and select **Update**. Setup uses the registered folder and retains settings, pending recovery, and Windows startup registration. A running 1.4 or earlier build needs a one-time tray **Exit**. Future compatible builds can close automatically when idle, wait for a session to finish, and protect open edits. Keep the installer open while it waits. Setup reopens the app after an interactive upgrade.
2. For a portable copy, exit the old app and replace its EXE with the file from the Portable folder.
3. On a clean install, VR Mogger selects the primary monitor, enables VRChat and Beat Saber, and saves a supported mode. It prefers 1280 × 720 at 60 Hz and falls back to the current desktop mode. The two-step tour is optional. If the monitor cannot be configured, the dashboard opens for setup.
4. Launch either game when ready. After all matching games close, VR Mogger restores the desktop. Use **Display** to choose a different monitor or default mode, **Games** for individual overrides, and **Preferences** for restoration and startup options. Choose **Save changes** after editing.

Use **Only trigger when SteamVR is running** if you want to avoid triggering for desktop-mode VRChat while SteamVR is closed. This checks SteamVR processes; it does not detect whether a headset is worn or which runtime a game actually uses.

**Ctrl+Alt+F9** toggles manual Mog Mode and desktop restoration. Manual Mog Mode stays active until restored. Manually restoring while games are running suppresses automatic switching until they all close. The tray also provides **Pause automation**, **Switch**, **Restore**, and **Settings**.

In **Games**, use **+ VRChat**, **+ Beat Saber**, or add another executable. Select a game to give it its own supported display mode. Games set to **Use default Mog Mode** follow the Display page, as does the manual hotkey. If multiple games start in the same poll, the first matching entry in your list wins. That mode stays active through overlapping games and the restore delay. The next session picks a mode again.

**Compare desktop** flips the preview between the current Windows mode and the selected game's draft mode. Its percentage compares desktop pixels per frame. **Artwork → Play headset flyby** sends a miniature headset across the banner. Both actions run entirely inside the preview. Switch themes in the upper right and choose **Save changes** to keep your preference.

**Test this mode** under Display temporarily applies the selected default mode to the target monitor. **Test game mode** under Games tries the selected game's override or inherited default. **Revert now**, closing the confirmation, or its ten-second timeout restores the desktop captured just before the test. **Keep on desktop** leaves the tested desktop mode in effect. Save changes separately to commit your game profile. An active session or pending recovery takes priority over starting a test.

## Artwork and appearance

The sun and moon switch between OLED black and light themes. Switch-style settings support the keyboard. **Appearance → Visual profile** controls only the open dashboard.

| Profile | Game artwork | Motion |
| --- | --- | --- |
| Low | Static brand image, no game artwork loading or downloading | Instant changes |
| Balanced (default) | Local and cached art, with downloads controlled by your switch | Short transitions and an optional flyby |
| High | Same artwork limits and download preference | More frequent redraws during short transitions and the optional flyby |

Windows reduced-motion preferences take priority. Each profile uses the same tray watcher and display recovery. Profiles are selected manually and saved with **Save changes**.

Choose a game above the Display banner. VR Mogger looks for a wide hero and logo in Steam's local artwork files, including per-app hash folders. If needed, it downloads still artwork for just that game. Browsing to a Steam executable matches the installation manifest even when its filename differs from the game title. An exact store-title lookup handles other names. An ambiguous match keeps the fallback. Use **Games → Link Steam artwork** to assign the store App ID yourself.

**Artwork → Match accent to game** samples 96 points from the visible banner once and previews its dominant color. **Appearance** includes four swatches and a full RGB picker. The accent follows the navigation, save button, preview labels and offline banner. Text contrast adapts to your choice. **Look up game titles and download missing Steam artwork** controls online access. Online lookups send the App ID or the selected game's basename-derived title to Steam. The app can use local or previously downloaded artwork offline.

## During play

With the dashboard closed, the tray has no image renderer or artwork download loop. The watcher normally takes one native process-name snapshot every five seconds while looking for a game. During a matched session it checks the game handle every two seconds, plus a SteamVR handle if required. It scans again when a tracked process exits or a driver, process-access issue, or settings change requires it. Detection pauses when automation is paused or no triggers are configured. Pending display restoration retains its retry timer.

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

Before a display change, VR Mogger saves the original width, height, and integer refresh rate to `%AppData%\VRMogger\recovery.ini`. If it cannot save recovery data, it does not change the mode. Normal Exit attempts restoration immediately. Failed restoration retains the record and retries, including when a disconnected monitor returns.

After a crash, forced termination, or power loss, restoration cannot run immediately. On the next launch, the app asks whether to restore the unfinished session or retain the current mode. If a saved monitor cannot be found, the app does not substitute the primary monitor.

The app uses monitor interface identities when available. Some virtual drivers only expose adapter identities; a driver reinstall or topology change can require selecting the monitor again. Width, height, and integer refresh are the scope of restoration; the app does not manage HDR, color profiles, desktop topology, or headset settings. Driver-reported fractional refresh rates may be rounded by the Win32 mode API.

Existing v1 `config.ini` game names, modes, delay, and startup preferences are read on upgrade. The monitor picker must be saved on first upgrade. Original-mode restoration is enabled by default; the old desktop preset is retained as an optional custom mode.

## Build and test

On Windows, open PowerShell in this repository and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The script uses the Windows .NET Framework C# compiler, runs the regression tests, and produces the executable and portable ZIP in `dist`. There are no NuGet dependencies. To also build the installer, install the official [NSIS tool](https://nsis.sourceforge.io/) on the build computer, then run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Installer
```

The GitHub Actions workflow performs the same Windows build and publishes packages, checksums, test output, and a generated settings-window preview as workflow artifacts. No release is automatically published. Hosted Windows runner tests do not establish Windows 11 hardware/VR compatibility; follow [the manual test guide](docs/TESTING.md) before promoting a beta.

## Support and contributions

This beta is free and open source. Feedback, reproducible bug reports, and contributions are welcome. Include your Windows version, GPU/driver, selected monitor, requested modes, game names, and whether SteamVR-only mode was enabled. Avoid posting private configuration or account details.

Optional donations can support development once an official donation destination is configured. No payment or donation account is created by installing the app.

## License

[MIT](LICENSE). You may use, modify, redistribute, and sell copies subject to the license notices. Open source does not grant rights to claim that modified builds are official Kelly Label Studio or MK2XX2 releases.
