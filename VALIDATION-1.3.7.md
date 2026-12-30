# AudioSwitch 1.3.7 validation

## What ran

The release was cross-compiled on Linux with .NET SDK 8.0.428. The portable suite passed 2,508 checks. It covers full and fractional wheel input, menu order, the Automatic row, both scroll limits, closed sources, selection during idle, bright and classic glow, seasonal boundaries, Windows animation preferences, pause, reduced load, high contrast, desktop surface selection, opacity targets, JSON migration and independent window profiles. Windows media tests use session doubles.

The WPF application, WPF test harness and self-contained Windows x64 build were compiled. The Windows desktop, video driver, shell, real audio devices and live browser sessions require testing on Windows. The automated release command runs the WPF smoke suite on Windows, including sample screenshots. The effects lab is optional.

## Targeted Windows test

From the source directory with the Windows .NET 8 SDK run the following command.

~~~powershell
.\MeasureWindows.bat --effects
~~~

The lab reports OS build, WPF surface, system animation and high contrast flags. It opens an isolated test window. Keep it visible for the duration of the test. It requires changed pixels for both decorative visuals in explicit On mode. It checks 64% background after resize, 89% independent control opacity on per-pixel surfaces, opaque menu hold and paused effects. High contrast explicitly skips this test. It never records the desktop. The test does not change Windows animation preferences or the saved user profile.

## Manual checks

1. On Windows 10 build 19045, enable constant translucency. Set background to 60% and controls to 90%. Resize and maximize, switch to Mini and back, change theme, then switch off transparency. Compare with the tray and test hover mode separately.
2. Repeat on Windows 11 with the system backdrop enabled and disabled. Check drag, resize, snapping and recovery after minimizing.
3. With Windows animations disabled, try Auto during the holiday season, then set each effect to On. Enable at least one strand for glow. Toggle brightness while moving and paused. Verify reduced load and high contrast take priority. Restore your previous Windows preference.
4. Start media in two applications. On the shared player, scroll down and up over the source picker in the window, Mini and tray. Start in Automatic with another application playing. Verify one step down selects row one and one step up returns to Automatic. Compare the checked row with the menu for two sessions from one app. Verify no wrap at either end, including with large and fractional wheel deltas. Confirm playback stays unchanged. Close the selected source while switching.
5. Check a new profile, then an existing one with a free window, custom Mini height or stretching off. Check export and import. A previous file with a serialized value cannot distinguish a saved default from a deliberate choice, so both are retained.
