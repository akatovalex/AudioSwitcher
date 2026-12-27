# AudioSwitch 1.3.3 validation

## Automated coverage

- Run `Build.bat` from the project directory. The portable checks cover settings migration and reset, axis constraints, media selection, timeline positions, fallback artwork dimensions, microphone bindings, disabled logging, privacy, log rotation and unclean shutdown detection.
- The Release cross-build compiles the application and WPF checks for Windows. It checks the NuGet package graph and produces a self-contained x64 executable with a SHA-256 digest.
- A Windows build also runs the WPF checks and renders sample views before packaging. The WPF cases cover repeated mode changes with independent locks, art and no-art states, both timeline layouts, heading changes, scale and tab sizes.
- Cross-compilation does not exercise Windows audio endpoints, a real browser session, the window manager or actual display refresh timing.

## Windows acceptance

Use the offline report in the source kit. Test on Windows 10 and 11 with real devices, a second display and different DPI settings when available.

1. Back up preferences. Open an existing profile with a 100% scale. Check that it stays at 100%. Verify 120% separately with a new profile.
2. Compare all three cover sizes. Play an item with art, one without art and then close the session. Look for a 16-unit icon centered inside the unchanged slot. With no icon available the slot remains empty.
3. Stop Chrome, play Edge and pause it. Play should target Edge. Swap their roles and test source pinning. Switch several songs rapidly and toggle loudness on a supported output. Verify the title, cover, session and transport after each change.
4. Check native repeat and the optional rewind separately. Try a live stream. Hide every player surface and reopen it after idle. Hidden playback can be suspended by Windows or the browser.
5. Switch between locked and unlocked windows. Check width and height constraints independently. Fill a second monitor horizontally, restart and restore width. Check top and bottom anchors, snapping, reverse order and changes to monitor layout.
6. Check the right-hand microphone value with a known level. Hide percentages and the Mini caption. Check themed and system context menus. Test both transparency sliders and hover.
7. Inspect the settings indicators, cancel both reset prompts, then try preference reset using a backed-up test profile. Check favorites, order, hidden entries and startup.
8. With logging off, verify that normal usage creates no new journal or marker. Enable logging on a disposable profile, inspect and copy one entry and clear it. Turn it off again.
9. Check signs of flicker during rapid tab changes. A long-running session and real monitor transitions are needed to evaluate resource growth. `MeasureWindows.bat` and `MeasureMeters.bat` are optional diagnostic tools.
