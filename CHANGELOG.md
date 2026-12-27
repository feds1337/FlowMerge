# Changelog

## [1.4.0](https://github.com/feds1337/FlowMerge/releases/tag/v1.4.0)

- Switched the dashboard, tray menu and help panel to monochrome. The chart uses a solid line for downloads and a dashed line for uploads.
- Moved settings into a side drawer with separate controls for transparency and animations.
- Added smooth transitions for the chart, time range selector, switches and panels. Hovering over the chart shows the recorded rates.
- Added support for Windows reduced motion. Animations stop when the dashboard is hidden.

## [1.3.0](https://github.com/feds1337/FlowMerge/releases/tag/v1.3.0)

- Added per-user startup monitoring, optional tray startup and a close-to-tray preference.
- Added a bilingual Settings panel with privacy, daily checks and update notifications.
- Rounded the outer window corners and preserved the chart interval across sessions.
- Added timestamped Authenticode signing for the worker, dashboard and installer. The project certificate is self-signed.

## [1.2.0](https://github.com/feds1337/FlowMerge/releases/tag/v1.2.0)

- Added a Windows x64 installer with Start menu integration, optional desktop shortcut, repair and uninstall.
- Redesigned the dashboard around live traffic, separate routing controls and a per-adapter traffic breakdown.
- Added selectable chart intervals, sample inspection and a privacy control for network addresses.
- Added an English interface, a Russian language option and saved preferences.
- Kept the signed update format compatible with 1.1.0.

## [1.1.0](https://github.com/feds1337/FlowMerge/releases/tag/v1.1.0)

- Added daily and manual update checks against stable GitHub releases.
- Added signature and file integrity checks before starting a downloaded update.
- Shipped the standalone Windows dashboard with multi-link balancing, Game mode, automatic standby and a separate WireGuard full-tunnel mode.
