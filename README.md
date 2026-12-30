# AudioSwitch 1.3.7

A compact volume mixer, device switcher and media controller for Windows 10 and 11 x64. Run it from the notification area, keep a small player above your work or leave a full-height mixer on a second display.

## Getting started

1. Download `AudioSwitch.exe` and `SHA256SUMS.txt` from the same release. Compare the hash with `Get-FileHash .\AudioSwitch.exe -Algorithm SHA256`.
2. Place the executable in a permanent folder and run it as your normal Windows user. The single-file build includes the .NET runtime. No installer is needed.
3. Select **Mixer** for individual applications, **Audio** to change the output or **Microphones** for input devices. Drag from anywhere on a volume rail. Click a speaker or microphone icon to mute.
4. Open the gear for settings. The last tab, **Settings and diagnostics**, shows the version number. The interface follows the Windows display language, with English as fallback. Selecting English or Russian explicitly overrides automatic selection.
5. The close button normally returns to the tray. Use **Exit** from the tray to stop the program before replacing the EXE.

<table>
<tr><td valign="top"><img src="docs/screenshots/mixer.png" width="384" alt="Mixer with master volume, application levels and microphone"></td>
<td valign="top"><img src="docs/screenshots/mini.png" width="256" alt="Mini player"><br><br><img src="docs/screenshots/tray.png" width="358" alt="Output selection in the tray"></td></tr>
</table>

The source kit includes illustrative screenshots from 1.3.1. Windows release preparation renders these views again from the current XAML using sample data. It never captures your desktop.

## Restoring the window

When you exit with the window open, the next launch restores the mixer or mini player you were using. Closing to the tray or minimizing before exit starts the next session in the tray. This applies to Windows sign-in too, if enabled. Starting the program again while it is already running brings it forward. Use the middle mouse button on the tray icon or run `AudioSwitch.exe --show` to open the window explicitly.

On a fresh profile, a normal launch opens the window and automatic startup stays disabled. Older Windows startup entries using `--tray` remain supported. New login entries use `--restore`. A device selection from the taskbar stays in the background.

## Controls

| Action | Result |
| --- | --- |
| Left-click the tray icon | Toggle the tray panel. It remembers the selected tab by default. |
| Right-click the tray icon | Show the quick output menu. Switch this off to go directly to Audio. |
| Middle-click the tray icon | Bring the desktop window forward in its last full or mini mode. |
| Roll the wheel over the tray icon | Adjust the master level in 2% steps. |
| Middle-click inside the window | Switch between full and mini views even with position and size locked. |
| Choose Mini inside the tray | Open playback inside that panel, leaving the main window in place. |
| Drag a free area or the grip on a row | Move the window or reorder a list. |
| Right-click a tab, volume, cover, title or timeline | Change an option for that part or open its settings page. |
| Right-click an empty area | Lock the window, pin it, reset size, adjust the layout or restore hidden elements. |

Favorite and hidden applications keep their order. Unavailable devices appear in the disconnected section even when favorited. Enable the device context menu to open Windows settings from a compatible endpoint. Some drivers do not expose loudness correction. The taskbar jump list needs jump lists enabled in Windows.

In Mixer, select the list and chevron next to the volume controls to switch your speakers or microphone. You can turn these two selectors off together, independently for the desktop and tray. In a short desktop window, scroll the app list to reach the microphone. The master control stays in view. Provider names are hidden on the volume cards of a new profile. Device lists and device menus show them by default. Adjust each of these three preferences in the common section of window settings.

**Prioritize playing apps in Mixer** is on by default in audio settings. Playing media appears closest to the master speaker, followed by paused media. Apps producing sound without a media session move down. With a bottom speaker, the playing media rows are last. Short silent gaps are ignored for 2.6 seconds. The saved order breaks ties. Turn priority off to use the saved order directly. Hidden apps stay separate.

The speaker button reads the displayed output's current mute state before changing it. A second read checks the result. A volume setting of 0% stays at zero when you unmute. Use the slider to set a listening level.

## Find a setting

Shared controls appear first. For scaling, windows, transparency and playback, use the same **Window / Tray / Mini player** selector. It follows you across settings tabs without changing the open window. With shared scaling on, only the common slider appears. Open the gear from a particular view to start there.

| Task | Where to look |
| --- | --- |
| Set startup, language, window pinning or reverse order | General |
| Adjust locking, size, volume percentages, device pickers or tab labels | Windows and tabs → choose a view |
| Set independent opacity and blur | Transparency and blur → choose a view |
| Adjust Mixer priority, device name display or sound tools | Sound and performance |
| Set cover size, seek width and player layout | Mini player and media → choose a view |
| Find the version, move a profile, view the log or reset settings | Settings and diagnostics, the last tab |

## Set up a player

Start a media session in an application that publishes Windows media controls. The title and muted artist text can sit above the buttons or alongside them. Long titles pause for five seconds and scroll in one direction. Turn scrolling off for static text. Hover over the cover for the full title. With no artwork, the browser or player icon appears at 16 × 16 logical pixels, centered in the reserved area. If Windows cannot supply an icon the area stays empty. It disappears without media.

In **Mini player and media**, pick **Window** or **Tray**, then **Mixer**, **Audio** or **Apps**. For **Mini player**, choose **In window** or **In tray** under **Player layout**. Each has its own visibility, title placement and artist line. New layouts start with two lines above the controls. Right-click a player to change its layout or hide it. To bring it back use settings. The Apps option changes all app players on that surface together. The global media controls switch takes priority.

All three cover sizes start at 60 logical pixels. Adjust Mini from 44 to 72 and the main window and tray from 32 to 72. Right-click the cover to resize it. The seek row spans the card by default. Choose the shorter version beside the artwork separately for each view. Hover to see the clocks and point at the bar to preview a time. **Auto** colors the elapsed section and handle scarlet (#FF0033) from December 15 through January 15 inclusive, in the local time zone. The rest of the year it uses a neutral shade. This works across all themes. Select Neutral, Scarlet or Theme for a fixed choice.

Hover over **Media source** and scroll down or up to move one row in the same list you see when clicking the button. **Automatic** is the top row, even if a different source is currently playing. Scroll up from the first source to release the manual selection. Scrolling stops at both ends. Separate sessions from one app keep their own rows. Changing the selection leaves playback unchanged. This applies to the shared player in the desktop window, Mini and the tray. Per-app players stay with their application.

Use the source button to pin a Windows media session. Automatic selection follows newly playing sources and remembers the last paused session. When multiple sessions share an application ID, the source menu requests their titles. Each app row can also have its own players. These controls send commands directly to their sessions. They never switch to a global media key when a session disappears.

A previously active or paused source stays visible during idle periods as long as Windows still exposes the session. An empty idle metadata update keeps the previous title and cover. A newly playing source can still take priority. AudioSwitch releases the player when its session closes or disappears. A browser may withdraw a session even when its process is still running. AudioSwitch does not play silent audio or force a browser tab to stay awake.

With **Fit content**, automatic resizing keeps the bottom tab bar in place in reverse order and the top edge in standard order. A mini player explicitly docked to a screen edge keeps its docking position. Window locks, minimum sizes and monitor limits still apply.

Windows determines which sessions are available. If a browser exposes only one, AudioSwitch cannot address individual tabs separately. Some apps use IDs that cannot be matched to the executable shown by the audio mixer. Use the main source menu in that case.

**Repeat** starts off for each track. Click it to use the player's native repeat or, on a seekable source without that control, return to the beginning near the end. The fallback is available by default for new preferences. An existing disabled preference stays off. You can have multiple loops active. Hiding the window, switching tabs or hiding a player leaves the requested loops running while AudioSwitch is in the tray. Pausing does not force a restart. Changing track, ending the session, turning off the fallback or exiting AudioSwitch ends its fallback loop. Native repeat belongs to the source player. The fallback may miss a transition or skip a fraction of a second and cannot revive a suspended browser tab.

| Without media | What happens |
| --- | --- |
| Auto | Reserve the media height near any edge of the current work area. Collapse it elsewhere. |
| Dynamic | Remove the media row. |
| Fixed | Keep its height with playback controls hidden. |
| With controls | Keep its height and show inactive transport buttons. |

An explicitly resized, snapped or locked window can retain its outer dimensions. Reset size to return to automatic sizing. The volume percentage can be above the rail, beside it or hidden, independently for the main window, tray and mini view. Both mini surfaces use the mini preferences.

Choose **Compact**, **Medium** or **Like tray** for the desktop mini player. Its inner widths are 248, 300 and 350 logical pixels before scaling. Dragging the frame wider leaves the controls at tray width unless stretching is enabled. Larger playback buttons are optional and depend on available space. With an active or paused player, loudness correction sits on the right of the playback controls.

Use **Sound and performance → Audio devices → Loudness button** to choose its position without a player. The default is to the right of the volume rail. Choose **Above volume** to place it just before the output picker where available. **Below (classic)** restores the previous row. **Hide everywhere** hides the button on output cards and in device lists, including during playback. It leaves the Windows audio effect unchanged. This setting applies to the window, tray and both mini views.

## Arrange the window

New main and mini profiles both start in **Fit content** mode. **Stretch sliders, cards and titles** is also on when the corresponding preference is missing. These settings apply separately to the window and mini player. Existing values, including an explicit Off or Free setting in an older profile, are retained.

- **Free** allows unused space around compact controls. Try **Center** on a portrait display. **Auto** aligns to the top in normal order and to the bottom in reverse order.
- **Fit content** follows the active tab. **Custom** lets width and height each stay free, fit exactly or use content size as a minimum or maximum.
- **Lock window position and size** applies independently to each desktop mode. Switch between modes using the Mini button or a middle click even when locked.
- Right-click a blank area and choose **Fill monitor width**. Choose **Restore width** to return. Each display and mode has its own state. Turn off **Stretch sliders, cards and titles** to keep compact controls when the window grows wider. Buttons and fonts keep their scale either way.
- Set tab labels separately in the window and tray. Choose icons with text, icons, text or Auto. Auto uses a small width buffer near the transition.
- Use common or separate scales for the main window, tray and player. Per-display scaling is optional. Fresh profiles use 120%. Existing values are preserved. The Mini tab label can be hidden independently.

## Card backgrounds

Two switches in **Appearance → Card backgrounds** apply to both the desktop and tray.

| Setting | Default | Scope |
| --- | --- | --- |
| Hide for current output and microphone | On | Current volume controls in Mixer, Audio and Microphones, including the tray |
| Hide for applications | Off | Regular and hidden Mixer rows, including their media players |

Only the background and resting border change. The layout, volume rails, device pickers, context menus and drag areas stay intact. An enabled activity indicator can still highlight a row while audio plays. Device selection lists keep their original styling. The desktop mini player keeps its transparent card.

## Transparency and performance

Aero is off by default. Background and control opacity both start at 90%. Enable **Keep opacity on hover** for constant opacity. Otherwise, pointing at a window or using its menu temporarily restores full opacity. The main window, Mini and tray have separate settings.

Windows 10 and Windows 11 builds before 22621 use a WPF surface with independent background and control opacity for both the window and Mini. The tray uses this approach on all builds. In Windows 11 build 22621 or later, the desktop window can request a system backdrop when reduced load is off. On these newer builds, turning blur off uses uniform window opacity, which limits control opacity. The tray Mini tab follows the mini preferences without blur. High contrast disables transparency.

## Holiday theme and icon

Choose **New Year** for a dark green palette. The trees beside the tabs, upper garland, extra lower garland, snow along the edges and ornaments on slider thumbs have separate **Auto / On / Off** controls under Appearance. Auto runs from December 15 through January 15 inclusive in local time. Decorations work with every theme and leave all controls clickable.

### Animate the decorations

Under **Appearance → Animation**, **Garland glow** and **Falling snow in the background** each have **Auto / On / Off**. Both default to **Auto** and follow the same dates as the static decorations. **Snow along the edges** defaults to **Off**. Existing saved choices are preserved.

- **Brighter garlands** starts on. It brightens the bulbs and soft glow of both strands, including when they are still. Turn it off for the previous appearance.
- Select **On** for Garland glow with either strand enabled. A gentle wave changes bulb brightness over 4.8 seconds. The wire and trees stay still.
- Enable falling snow for three layers of small flakes behind the controls in the window, tray and mini player. This also works with **Snow along the edges** off.
- Turn on **Pause decorative animation** to keep the decorations still while leaving the effect choices, signal meters and title scrolling intact. You can do this with **Reduce system load** off. The pause setting is saved across restarts and profile transfers.
- **Auto** keeps decorations still if Windows animations are off. Select **On** individually for glow or snow to animate them in AudioSwitch without changing the Windows preference. Reduced load or a manual pause stops both effects. High contrast hides the decorations. Hiding or minimizing a window releases its animation clocks. Motion can resume when the window is visible again.

The separate **App and tray icon → Holiday tree** setting works with every theme. The ring remains the default. Raise the master volume to light the tree from the lower branches to the star. Each ten percentage points adds one light, with the star on at 91–100%. Zero volume and mute show a crossed-out speaker. The microphone indicator is unchanged. The tree follows the volume setting, so it stays still between adjustments. It updates the running window icon too. Windows can retain a pinned shortcut's original icon.

## Updates and local data

Exit AudioSwitch first. Back up `%LOCALAPPDATA%\AudioSwitch\settings.json` before trying an update or rolling back. Replace the EXE in the same folder. The old mini percentage setting migrates automatically. Startup stays off for a new profile. A previous selection is retained. The app uses Windows audio and media APIs and stores preferences locally.

## Move preferences between installations

Open **Settings and diagnostics → Export settings** to save a JSON profile. It includes favorites, device IDs, hidden apps, display positions and order. Treat this file as personal data. **Import settings** accepts this profile or a previous AudioSwitch settings.json up to 512 KiB. Review the confirmation before replacing your preferences. Startup registration, desktop window visibility and logging settings stay local.

The previous settings are saved to `%LOCALAPPDATA%\AudioSwitch\before-import.json` before applying a confirmed import. You can import that backup from the same dialog. The next confirmed import replaces the backup.

## Settings and troubleshooting

A dot or a colored edge identifies a changed option. The last tab groups both reset actions below the log. **Restore defaults** preserves device and app favorites, hidden entries, ordering and startup. **Full reset** also resets those lists and startup. Both require confirmation.

In **Settings and diagnostics → Error log**, recording and extra action details are off by default. When enabled, reports stay in `%LOCALAPPDATA%\AudioSwitch\Logs`. The two rotating reports use at most 5 MiB in total. Entries include error codes, component names, the app and OS version and optionally recent control actions. A marker can identify an interrupted shutdown. You can review, copy or clear entries. Turning recording off removes the marker and keeps existing reports. The application does not send them anywhere.

## Build and verify

Use Windows x64 with the .NET 8 SDK and Desktop Runtime. From this directory run the following commands in PowerShell.

```powershell
.\Build.bat
.\MeasureWindows.bat --effects
.\MeasureMeters.bat
.\MeasureWindows.bat
```

Only the first command is required for a build. It runs portable checks and WPF smoke tests on Windows, renders demo views and publishes to `artifacts\v1.3.7\`. The short **--effects** check compares rendered frames for both decorations and tests opacity after a resize. It runs in an isolated test window and does not capture desktop images. The remaining commands run optional benchmarks.

Read the [release notes](RELEASE-1.3.7.md), [change log](CHANGELOG.md) and [validation report](VALIDATION-1.3.7.md). The downloadable source kit also contains the offline test checklist and Git preparation instructions.
