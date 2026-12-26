# AudioSwitch 1.3.2

A compact volume mixer, device switcher and media controller for Windows 10 and 11 x64. Run it from the notification area, keep a small player above your work or leave a full-height mixer on a second display.

## Getting started

1. Download `AudioSwitch.exe` and `SHA256SUMS.txt` from the same release. Compare the hash with `Get-FileHash .\AudioSwitch.exe -Algorithm SHA256`.
2. Place the executable in a permanent folder and run it as your normal Windows user. The single-file build includes the .NET runtime. No installer is needed.
3. Select **Mixer** for individual applications, **Audio** to change the output or **Microphones** for input devices. Drag from anywhere on a volume rail. Click a speaker or microphone icon to mute.
4. Open the gear for settings and the version number. The interface follows the Windows display language, with English as fallback. Selecting English or Russian explicitly overrides automatic selection.
5. The close button normally returns to the tray. Use **Exit** from the tray to stop the program before replacing the EXE.

<table>
<tr><td valign="top"><img src="docs/screenshots/mixer.png" width="384" alt="Mixer with master volume, application levels and microphone"></td>
<td valign="top"><img src="docs/screenshots/mini.png" width="256" alt="Mini player"><br><br><img src="docs/screenshots/tray.png" width="358" alt="Output selection in the tray"></td></tr>
</table>

The source kit includes illustrative screenshots from 1.3.1. Windows release preparation renders these views again from the current XAML using sample data. It never captures your desktop.

## Controls

| Action | Result |
| --- | --- |
| Left-click the tray icon | Toggle the tray panel. It remembers the selected tab by default. |
| Right-click the tray icon | Show the quick output menu. Switch this off to go directly to Audio. |
| Middle-click the tray icon | Open the main window. |
| Roll the wheel over the tray icon | Adjust the master level in 2% steps. |
| Middle-click inside the window | Switch between full and mini views when geometry is unlocked. |
| Choose Mini inside the tray | Open playback inside that panel, leaving the main window in place. |
| Drag a free area or the grip on a row | Move the window or reorder a list. |
| Right-click a tab, volume, cover, title or timeline | Change an option for that part or open its settings page. |
| Right-click an empty area | Lock the window, pin it, reset size, adjust the layout or restore hidden elements. |

Favorite and hidden applications keep their order. Unavailable devices appear in the disconnected section even when favorited. Enable the device context menu to open Windows settings from a compatible endpoint. Some drivers do not expose loudness correction. The taskbar jump list needs jump lists enabled in Windows.

## Set up a player

Start a media session in an application that publishes Windows media controls. The title and muted artist text can sit above the buttons or alongside them. Long titles pause for five seconds and scroll in one direction. Turn scrolling off for static text. Hover over the cover for the full title. A missing cover reserves a square only while a session exists.

The mini cover is 60 logical units by default, adjustable from 44 to 72 independently of scale. Hover to reveal position, duration and seeking to the right of the cover. Point at the bar for an estimate. Live streams and some players do not provide a usable timeline.

| Without media | What happens |
| --- | --- |
| Auto | Reserve the media height near any edge of the current work area. Collapse it elsewhere. |
| Dynamic | Remove the media row. |
| Fixed | Keep its height with playback controls hidden. |
| With controls | Keep its height and show inactive transport buttons. |

An explicitly resized, snapped or locked window can retain its outer dimensions. Reset size to return to automatic sizing. The volume percentage can be above the rail, beside it or hidden, independently for the main window, tray and mini view. Both mini surfaces use the mini preferences.

## Arrange the window

- **Free** allows unused space around compact controls. Try **Center** on a portrait display. **Auto** aligns to the top in normal order and to the bottom in reverse order.
- **Fit content** follows the active tab. It takes priority over the optional enlargement limit. Free mode remembers the limit. Reset restores the current natural size and keeps your scale.
- **Lock window position and size** takes precedence over resizing and changing modes. Unlock before changing scale, cover size or window mode. Pinning above other windows remains independent. Monitor changes may move an inaccessible window back into view.
- Set tab labels separately in the window and tray. Choose icons with text, icons, text or Auto. Auto uses a small width buffer near the transition.
- Use common or separate scales for the main window, tray and player. Per-display scaling is optional.

## Transparency and performance

Aero is optional and off by default. Each surface remembers its setting. Start at 70% opacity and hover to restore full opacity. The tray fades its background only. The desktop window requests a system backdrop on supported Windows 11 builds. Windows chooses blur strength. Without blur the entire desktop window fades, with a 55% minimum to keep text visible. Reduced load skips blur. High contrast disables the effect. The tray's Mini tab uses the mini opacity without blur.

The tray icon still reflects the volume and microphone. The taskbar uses a static icon. Dynamic taskbar experiments live in the separate Windows measurement tool.

## Updates and local data

Exit AudioSwitch first. Back up `%LOCALAPPDATA%\AudioSwitch\settings.json` before trying an update or rolling back. Replace the EXE in the same folder. The old mini percentage setting migrates automatically. Startup stays off for a new profile. A previous selection is retained. The app uses Windows audio and media APIs and stores preferences locally.

## Build and verify

Use Windows x64 with the .NET 8 SDK and Desktop Runtime. From this directory run the following commands in PowerShell.

```powershell
.\Build.bat
.\MeasureMeters.bat
.\MeasureWindows.bat
```

Only the first command is required for a build. It runs portable checks and WPF smoke tests on Windows, renders demo views and publishes to `artifacts\v1.3.2\`. The other commands run optional benchmarks.

Read the [release notes](RELEASE-1.3.2.md), [change log](CHANGELOG.md) and [validation report](VALIDATION-1.3.2.md). The downloadable source kit also contains the offline test checklist and Git preparation instructions.
