# AudioSwitch 1.3.2 | Validation and limitations

## Scope

The reference is the latest source kit available for this work, AudioSwitch 1.3.1 Fix 1. Its archive SHA-256 is `d268da33e59f676f40073d2bf88709d134d849e0cf9a5f17bca2be4ed774353e`. The remote repository was left untouched.

The build host runs Linux x64 with .NET SDK 10.0.405 and runtime 10.0.16. The application targets .NET 8 Windows 10.0.17763.0 and publishes a self-contained win-x64 executable. Portable tools used runtime roll-forward. A cross-build checks code generation and compilation. It cannot exercise the Windows presentation layer.

| Area | Evidence and remaining work |
| --- | --- |
| Portable suite | 748 checks on the baseline and 964 on this version. The expanded set includes migrations, invalid options, sizing precedence, edge thresholds, language, tab selection and media heights. |
| Build | Release app, WPF test project and release helper compiled with zero warnings or errors. Confirm the native run with `Build.bat`. |
| Native UI | WPF smoke tests cover detached transport layout, cover, caption width, timeline endpoints, modes, scales and repeated main/tray transitions. Compiled only on this host. |
| Windows shell and audio | Device changes, endpoint-specific menus, audio drivers, autostart, media providers, Snap, multiple monitors, Explorer restarts, themes and exit need Windows. |
| Resource lifetime | Reviewed fade subscription cleanup, title cache and animation lifetimes, tray icon replacement, timer and session teardown and settings writes. No leak-free claim is possible without a Windows soak. |
| Release | The kit supports isolated worktrees and local Git simulation. Windows BAT parsing, hosted Actions, GitHub permissions and publication require a separate Windows or GitHub run. |

## Comparative measurements

Same deterministic samples on both versions. Each cell is the median of five interleaved runs. Each run used two warmups followed by seven timed trials of 600 simulated seconds. Values are **microseconds per simulated second** of meter arithmetic. Values in each pair are **1.3.1 Fix 1 → 1.3.2**.

| Sessions | Hz | Direct | Interpolated | Reduced |
| ---: | ---: | ---: | ---: | ---: |
| 12 | 60 | 0.50 → 0.51 | 1.32 → 1.35 | 0.28 → 0.28 |
| 12 | 144 | 0.64 → 0.59 | 3.15 → 3.23 | 0.42 → 0.41 |
| 64 | 60 | 2.82 → 2.74 | 7.84 → 7.13 | 1.31 → 1.34 |
| 64 | 144 | 2.91 → 2.96 | 15.70 → 13.67 | 1.68 → 1.67 |

Timed loops allocated zero managed bytes in both versions. The meter arithmetic is unchanged. Differences in this small benchmark can be noise. It excludes WPF, the renderer, the shell, the GPU and audio drivers. It cannot establish a change in total CPU usage or perceived smoothness. Reproduce with `dotnet run --project checks/AudioSwitch.Checks.csproj -c Release -- --bench`. Historical mode names 1.2.7 and 1.2.8 mean direct and interpolated.

## Windows measurements still required

Keep the same PC, display scaling, refresh rate, power plan, media source and number of active sessions. Back up the profile and run one version at a time. Let each settle for 30 seconds. Use the same setting for each pair and repeat each sample three times.

```powershell
.\MeasureWindows.bat process main 60
.\MeasureWindows.bat process tray-only 60
.\MeasureWindows.bat process mini-idle 60
.\MeasureWindows.bat process mini-playing 60
.\MeasureWindows.bat process aero-off 60
.\MeasureWindows.bat process opacity-only 60
.\MeasureWindows.bat process system-blur 60
.\MeasureWindows.bat process reduced 60
.\MeasureWindows.bat process open-close 120
.\MeasureWindows.bat process soak 1800
```

Prepare the named scene in the running app first. Labels only describe the scenario. The sampler never changes the application. During open-close, alternate the tray panel and main window. Run only applicable cases on the baseline. Each CSV in `artifacts` records the EXE version, process CPU normalized across logical processors, working set, private memory, GDI, USER and handles at about one-second intervals. The console reports mean and highest sampled CPU and peak sampled working set. Short spikes can be missed. Watch GPU engines separately in Task Manager. Compare settled counts after closing the panel, look for monotonic growth and repeat with a fresh session if needed.

```powershell
.\MeasureMeters.bat
.\MeasureWindows.bat
.\MeasureWindows.bat --soak
```

The first tool renders 32 synthetic meters. The second uses a demonstration window with sample views and no real audio session. It compares hidden and visible states, playback, both taskbar experiments, fades, reduced load and repeated hiding. The optional soak adds approximately 30 minutes. Its CSV records mean and peak sampled CPU, working set, GDI and USER counts, backdrop API success and the largest dispatcher timer delay. Timer delay is only a responsiveness proxy. Test scrolling, hover fades, click response and visual stability separately. Neither tool samples GPU counters.

## Design limits and decisions

- **Taskbar**. The application keeps a theme-aware static icon. Its tray indicator is dynamic. The lab compares changing WPF Window.Icon and using TaskbarItemInfo.Overlay at about 6.7 updates per second with eleven cached images, then resets both. A replacement can change the Alt+Tab icon. An overlay occupies only part of the shell icon. Shell grouping, small buttons and pinned shortcuts can affect visibility. No actual Windows measurements or flicker checks were possible. Neither experiment ships in the EXE. Require a stable handle count, no visible flicker and no meaningful slowdown before enabling either.
- **Aero**. On Windows 11 build 22621 or later the desktop window may request the transient DWM backdrop. Windows determines blur strength and can suppress the effect. The preference value 30 enables that request. There is no calibrated 30% blur. Setting blur off requests no blur. The unblurred desktop fallback uses whole-window alpha, including text and controls, with a 55% floor. Tray transparency applies to the background, with no native blur. High contrast or a rejected request may limit effects. Test legibility in light, dark and dynamic themes. Hover transitions use a 175 ms render callback only during a fade.
- **Layout**. Locked geometry wins over fitting. A smaller available work area may require recovery or scrolling. Native snap groups and adjacent-window resizing are managed by Windows. Media timelines require provider support. Title caching is limited to eligible active titles on tier 2 graphics outside reduced-load mode. Actual motion needs a display test.
- **Data and security**. The release uses the caller's privileges. No desktop sampling, telemetry, new network service or background benchmark was added. The EXE is unsigned. An accompanying checksum verifies consistency with that build. It does not authenticate the publisher. Test in your normal user session and keep a backup before downgrading.

## Platform references

[System backdrop types](https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type) · [DWM frame extension](https://learn.microsoft.com/windows/win32/api/dwmapi/nf-dwmapi-dwmextendframeintoclientarea) · [Layered window opacity](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setlayeredwindowattributes) · [Window icon](https://learn.microsoft.com/windows/win32/winmsg/wm-seticon) · [Taskbar overlays](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-itaskbarlist3-setoverlayicon)
