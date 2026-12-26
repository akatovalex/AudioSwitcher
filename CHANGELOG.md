# Change log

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
