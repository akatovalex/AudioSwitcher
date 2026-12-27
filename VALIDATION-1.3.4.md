# AudioSwitch 1.3.4 validation

## Automated coverage

- The portable suite passed 1,457 checks. It includes a deterministic harness that runs the repeat coordinator with simulated Windows sessions and timer events. It covers multiple active loops, closing and reopening panels, pause, source changes, native control and unavailable seeking. The harness does not access a real browser.
- Additional checks cover settings round trips, all caption layouts, nested provider names, session matching, and ten tree levels. The pixel tests sample individual lamps and the star. They check distinct 16 px and 32 px frames with and without the microphone dot.
- The application and WPF smoke project cross-compile on Linux. The WPF runtime, Explorer, audio drivers, media sessions and multi-monitor behavior require Windows. The source archive includes prior illustrative screenshots. Windows release preparation renders the current views using sample data.

## Before publishing on Windows

Use `Prepare.bat` from the extracted kit. The Windows build runs the portable and WPF checks, creates sample screenshots and publishes a self-contained Windows x64 application. Run the resulting EXE before publishing. Use the bilingual offline report included in the source kit to record the Windows build, display scaling and additional remarks.

1. Start playback in two applications. Enable repeat independently, close both panels to the tray and verify at least two loops. Pause one and change tracks on the other. Reopen, inspect both indicators, disable repeat and fully exit.
2. Try Chrome and Edge. Confirm the source menu and the per-app buttons address the intended sessions. Compare two tabs of a single browser with the list Windows exposes. An app without an identifiable media session must never control another one.
3. Verify all eight layouts, hide and restore the main player separately from app players, try both caption switches, then restart. Try minimum height, normal and reversed layouts, and both device selectors. Check the default input and output after switching.
4. Switch between locked full and mini modes, minimize to tray and middle-click. Try each width with and without stretching. Check loudness alignment, title overflow, artwork and seeking at different display scales.
5. Choose the seasonal theme and the tree independently. Check both light and dark taskbars, zero, mute, volume changes, microphone state and an Explorer restart. Check other styles and the default ring.
6. Check long-running CPU, memory and handle use when idle, switching tabs, hiding panels and changing tracks. Repeat with diagnostics disabled. No Windows performance measurements are implied by these tests.

## Fix 1

The expanded-device smoke test now checks realized rows and viewport bounds instead of a fixed 100 DIP growth threshold. Both mixer headings are collapsed in the main and tray views. Native Windows validation and a fresh build of this correction remain pending.
