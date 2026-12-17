# Windows 11 beta test

Automated fake-display tests verify the session logic without changing real displays. A read-only Windows API probe verifies native structure sizes and mode enumeration. Neither test demonstrates actual switching with a laptop GPU, external monitor, or SteamVR.

Before a public release, test on a Windows 11 machine with the monitor modes already confirmed in Windows Settings. Keep Windows display settings accessible.

1. **Upgrade:** exit v1 normally; keep a copy of its `config.ini`. Start beta. Confirm game names, delay, and preferences remain. Save the monitor selection.
2. **Selected monitor:** choose the laptop, launch a trigger, and check the external monitor does not change. Repeat with the external monitor selected. In Windows duplicate/mirror mode, displays can be coupled by the OS; test extended desktop mode first.
3. **Restore:** close all triggers; check the exact configured delay and original resolution/refresh. Change the desktop mode between two sessions; confirm the new original is captured.
4. **Multiple games:** set different supported modes for two games. Launch each on its own and check its override. With both running in one poll, the earlier list entry wins. Then start two listed games, close one, and confirm no restore until both close. Restart during the restore delay; confirm the countdown is cancelled.
5. **Manual:** use the Mog Mode switch on Display with no game running. Check the saved mode is applied, the tray reflects it and unsaved edits remain intact. Use Ctrl+Alt+F9 and the tray to switch back and verify the dashboard follows each change. Activate two games on different displays, turn the switch off while both run, and confirm it stays restored until all matching games close. Check manual mode without a game holds until restored. Check Pause and Resume.
6. **Exit:** quit from the tray while switched. Confirm immediate restoration. Reopen the app and verify no recovery prompt after a clean exit.
7. **Recovery:** in a controlled test, terminate the app through Task Manager while switched. Restart. Check both Restore and Keep Current choices in separate runs. Forced termination cannot restore immediately.
8. **Disconnect:** while an external display is selected, unplug it before restore, then reconnect. Confirm the laptop is never substituted and the saved restoration retries. A driver identity change should require reselecting the display.
9. **Custom desktop preset:** turn off captured-mode restoration, choose a custom desktop mode, and verify it after exit and game close. Then re-enable captured restoration.
10. **SteamVR gate:** with the checkbox on, run VRChat without SteamVR, then with SteamVR. This is a process check, not headset-wearing or runtime detection.
11. **Usability:** try both themes, Compare desktop, Flyby, the game quick-add buttons and keyboard-only editing. Confirm preview and Cancel leave settings and physical modes untouched. Also check Settings at 100%, 125%, 150%, and 200% display scaling, including moving it between different-DPI displays. Verify keyboard navigation, the clipped debug checkbox from v1 is resolved, and all buttons are reachable.
12. **Install/uninstall:** install without elevation, enable startup, sign out/in, and check one app instance starts. Exit, uninstall, and verify the shortcut/startup entry is removed while settings/recovery are retained. Check upgrade refuses to overwrite a running app.

## High profile and secondary display checks

- On a physical Windows 11 desktop, check all four outer corners of a floating dashboard and its dialogs against a contrasting background. Try Low, Balanced, High and Custom in both themes. Maximize and snap to check for square edges, then restore and verify rounding returns. A virtual desktop or a client-area screenshot cannot confirm the visible corners.
- Verify header dragging, double-click, minimize, maximize, restore and close at multiple DPI settings including a monitor with a negative desktop origin. Confirm the taskbar remains visible when maximized. Check that Windows high contrast uses its native caption.
- In High, change themes, minimize, return, switch pages, choose local artwork and toggle Steam artwork. Verify the visor remains a still image while idle. Compare the same session with the window closed and minimized.
- Start with no secondary screens opted in. Save one on an extended desktop. Confirm the primary, default and per-game targets stay available. A mode test must leave every screen connected. Try a duplicate desktop and an adapter without a stable identity.
- With two games on separate targets, verify reconnection after the final delay. Check rotation, arrangement, custom desktop mode and refresh. Repeat with Pause, Restore desktop now and Exit. Test a refused switch, unplug and replug, then a new monitor. No unrelated monitor should be detached.
- In a controlled interrupted session, check Yes, No and Cancel on separate launches. Cancel must keep both records and avoid changes on poll or quit. Verify Win+P and Windows Display settings can recover the extended desktop.

## Resource and VR measurements

After startup settles, run `tools/Measure-VRMogger.ps1` with the dashboard closed. Repeat during a sustained game session and after restoration. Record the sampled working set, private memory and one-core CPU average. Check the five-second idle detection interval and verify the SteamVR-only gate after closing and restarting the runtime. Compare the same VR scene and graphics settings with the app idle and with a selected lower desktop mode. Record GPU/CPU frame times and headset refresh. Do not equate executable file size with RAM, or a lower desktop resolution with guaranteed headset FPS gains.

## Release record

Record Windows build, GPU and driver, monitor identities/modes, scaling factors, tested games/runtime, package checksum, and results. Keep the release labelled beta until real-device checks are complete. Never label an unsigned build antivirus-safe based only on source inspection or one scan.

## 1.5 upgrade and display checks

1. Upgrade a 1.4 installation in a custom directory. Exit the legacy tray app when asked. Verify the executable version, directory, startup preference, profile settings and single uninstall registration.
2. With a compatible copy running, start an upgrade while idle, with an unsaved draft, and during a game. Confirm automatic exit when idle, editable settings while waiting, and desktop restoration before replacement. Exercise Cancel while waiting. Silent deployment must return failure for a busy or legacy copy.
3. Test the default and a different per-game override on a secondary monitor. Check Revert, Escape, closing the confirmation, Keep, and a full ten-second timeout. Repeat after unplugging the target before restoration. Reconnect it and confirm retry restores that same monitor.
4. Tab to each switch and toggle with Space. Check sun/moon icons, screen-reader labels, each visual profile, and Windows Animation effects turned off. Compare the tray resource sampler while running the same VR scene across profiles.
