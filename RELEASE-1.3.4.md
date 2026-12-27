# AudioSwitch 1.3.4

## Playback

- Enable repeat for a track and close both panels to the tray. The fallback can now keep different sources looping independently. It pauses with the player. The return-to-start option defaults to on for new settings. Enabling the option alone never starts playback.
- Control a media session directly from the matching app in Mixer. The full player can still follow or pin a source. The source menu shows track names when a browser publishes several sessions with the same ID.
- Set visibility, title placement and artist wrapping separately for Mixer, Audio, Mini and app rows in both the window and tray. Right-click a player for shortcuts. The app-row switch affects all rows on its surface. New layouts show two lines above the buttons.
- Middle-click the tray icon to show the current desktop mode. Three mini widths and optional bigger playback buttons are available. Loudness correction stays on the transport row.

## Mixer and appearance

- Choose an input or output from the list buttons on the Mixer tab. Scroll a short mixer to reach the microphone. Hide device providers or read them in a secondary color, including names such as Realtek® Audio.
- The window header has one fewer border and tab highlights stay inside their tabs.
- Try the **New Year** theme, the **Holiday tree** icon or both. Raise the master volume to light nine bulbs and a star. The ring remains the default.

## Running the update

Download `AudioSwitch.exe` and `SHA256SUMS.txt` from this release. Check the SHA-256 value, exit AudioSwitch from the tray, back up `%LOCALAPPDATA%\AudioSwitch\settings.json` and replace the previous EXE. The single-file Windows x64 build includes the runtime and is unsigned.

The player uses Windows media sessions. Browser tabs must expose distinct sessions for individual controls. Rewind needs a working seek timeline, runs only while AudioSwitch is running and can be imprecise on slow sources. A browser or player can withdraw a session.
