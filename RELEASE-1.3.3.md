# AudioSwitch 1.3.3

## Player and media

- Choose a media source or let AudioSwitch follow playback. Pausing a video keeps the selected session available for Play. A newly playing source can take over in automatic mode.
- Artwork size is adjustable separately for the main window, tray and mini player. If a track has no artwork, the source icon stays at 16 × 16 logical pixels in the reserved square. The square disappears without media.
- Seek below the artwork by default or beside it on each surface. Use neutral gray, scarlet (#FF0033) or the theme accent. The handle matches the elapsed section.
- Repeat uses the player's own control. Optional rewind is available for seekable tracks when native repeat is unavailable. It works while a media view is active.

## Windows and settings

- Set independent locks and sizing rules for the main window and the mini player. Switching between them keeps their separate positions. Custom sizing supports a lower bound, upper bound, exact fit or free sizing on each axis.
- Right-click unused space to fill the current monitor horizontally. Enable horizontal stretching to use the extra room for cards, rails and titles.
- Hide the Mini label, adjust foreground opacity and find modified preferences. The new default scale is 120%. Explicit saved values are retained.
- Choose between restoring preferences and a full reset. Both ask for confirmation.
- The right-hand microphone value follows the actual percentage. Hidden percentage fields release their space. Device shortcuts use system menu colors.
- Tab changes combine pending measurements. Media updates check the selected session, and loudness changes guard against concurrent work.

## Diagnostics and installation

The local error journal and optional recent-action details are off by default. Open Diagnostics in Settings to enable recording or review earlier entries. No automatic upload.

Exit through the tray before replacing the old EXE. Back up `%LOCALAPPDATA%\AudioSwitch\settings.json`. Verify `AudioSwitch.exe` against `SHA256SUMS.txt` from the same build. The single-file Windows x64 build includes the .NET runtime and is unsigned.
