# Change log

## 1.3.5

- Separate trees and garlands from the theme with independent Auto, On and Off modes.

- Soften the New Year interface palette while retaining bright festive decorations.
- Normalize three-component release versions before checking the executable version.

- Recalculate tray mixer height after embedded application player changes.
- Report package checksum mismatches with expected and actual values.
- Accept three- and four-component release tags in GitHub Actions.

## 1.3.4.1

- Embed application media players inside visible and hidden mixer cards in both windows.
- Keep empty player hosts at zero height and preserve media settings.
- Add a WPF template regression check.

## 1.3.4

- Keep independent repeat loops alive while the panels are hidden. Restore the active full or mini mode on a tray middle-click.
- Attach Windows media sessions to matching application rows. Add independent layouts and visibility in eight locations.
- Offer three mini widths, larger transport controls, a second artist line and an aligned loudness button.
- Add device selectors and provider labels. Keep the microphone accessible by scrolling in a short mixer. Separate adjacent tab highlights.
- Add the New Year theme and the optional ten-step Holiday tree icon.

## 1.3.3

- Separate main and mini sizing, locks and per-display width. Add horizontal stretching, independent artwork sizes and timeline layouts.
- Keep the selected media session through pause, refresh stale thumbnails and show a small app icon only if media lacks art.
- Add source selection, repeat, opacity controls, confirmed reset choices and opt-in error reporting on the local PC.
- Correct microphone percentage binding and device menu contrast. Coalesce layout requests on tab changes.

## 1.3.2

### Added

- Mini artwork size control, four idle height modes and edge-aware space reservation.
- Independent volume label positions on three surfaces. Main and tray tab labels support combined, icon, text and adaptive modes.
- Free sizing, content sizing, an optional enlargement limit, vertical placement, reset size and a persistent geometry lock independent of always-on-top.
- Contextual controls and a shared menu for restoring user-hidden items.
- Optional transparency, a supported system backdrop where available and separate surface preferences.
- Automatic display language with Russian and English overrides. Opt-in Windows performance and taskbar experiments.

### Changed and fixed

- Keep time labels and the seek track together to the right of the mini cover. Preserve the artwork slot for missing images and remove it for absent media.
- Reserve space at a work-area edge as media comes and goes. Account for DPI, the taskbar and monitor changes.
- Keep compact controls together inside tall windows. Respect a locked frame when media or tab content changes.
- Use stable percentage widths and migrate the former mini percentage flag even if JSON properties arrive out of order.
- Cache eligible scrolling text during motion on capable hardware. Release the cache when the title stops or the view disconnects.
- Keep the selected application icon static on the taskbar pending Windows measurements. The tray remains dynamic.
- Check the release manifest for missing required paths and duplicates before creating a Git worktree.

## 1.3.1 Fix 1

Baseline for this update. See the [previous release notes](RELEASE-1.3.1.md) for the player settings, scrolling title and transport layout.
