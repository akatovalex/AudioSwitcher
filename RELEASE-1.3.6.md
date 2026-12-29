# AudioSwitch 1.3.6

## Window and player

- Keep the bottom tab bar in place when media, a seek bar or an application row changes the height in reverse order. Standard order keeps the top edge where space permits.
- Keep a previously active player while Windows still lists its session, including a stopped or temporarily unreadable status. Remove it on closure or removal. Another paused browser no longer takes over an idle source.

- Restore the last desktop or mini window at launch, including Windows sign-in. Minimized and tray-only sessions stay in the tray. Use `--show` to bring up the window explicitly.
- Without a player, loudness correction sits to the right of the volume slider. Move it above the slider, return to the previous row below, or hide it everywhere under Sound and performance → Audio devices. Hiding it preserves the device effect.
- The automatic seek color is scarlet from December 15 through January 15 inclusive and neutral otherwise, independent of the theme. Manual choices still take priority.

## Audio and Mixer

- The speaker button reads and verifies mute on the displayed output. It reports an unconfirmed change. Unmuting leaves the actual volume unchanged, even at zero.
- Playing media moves closest to the output control, followed by paused media. Other audible applications move toward the bottom. Disable priority under Audio to restore manual order.
- Device providers can be hidden independently on volume cards, in device lists and in menus.

## Settings and appearance

- Toggle backgrounds under Appearance → Card backgrounds. The current output and microphone start without cards. App rows keep cards by default. Each setting applies to the desktop and tray together. Control spacing, drag targets and optional activity indicators stay intact.
- Enable garland glow or falling background snow separately under Appearance. Both effects default to Auto. Static snow along the edges is off by default.
- Use Pause decorative animation to keep both effects still independently of reduced load. Existing static decorations and both view layouts stay available. Hidden and minimized windows stop their decoration clocks.

- Shared settings come first. Switch between Window, Tray and Mini player inside each relevant tab. The player has eight independent layouts, including separate window and tray versions of Mini.
- Find the version, import, export, error log and both reset commands in the last tab, Settings and diagnostics. Importing a JSON profile requires confirmation. The previous settings are backed up. Startup and logging remain local.
- New main and mini windows fit their contents. Cover sizes start at 60 logical pixels. Provider names start hidden on volume cards.
- Keep transparency constant or restore opacity on hover. Background and controls start at 90%. Transparency is off for new profiles. The unblurred desktop uses window-wide opacity.
- Trees sit to the right of the tabs. Snow, an extra garland and slider ornaments follow their own Auto, On or Off settings. Auto uses December 15 through January 15 inclusive.

## Install

Use the Windows x64 executable and SHA256SUMS.txt from the same release. Back up your current settings.json, exit AudioSwitch from the tray and replace the EXE. The build includes its runtime and is unsigned. Existing choices are retained. Earlier test builds can have saved manual values for seasonal effects and the seek color. Select Auto on those controls to follow the new defaults.
