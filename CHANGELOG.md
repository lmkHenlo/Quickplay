# Changelog

All notable changes to Quickplay are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [0.1.1] - 2026-12-03

### Added
- One-click **Find new match** button alongside **OK** on `LobbyClosed` and `TimedOut` disconnect modals when automatic requeue is not active (including manually joined lobbies and when `AutoRequeueAfterMatch` or `AutoRequeueOnTimeout` is disabled).
- Brief `0.5 s` pre-fade cancellation grace window after displaying the matched lobby info so you can still press **Cancel** (`Esc` or gamepad `B`) before the loading screen locks input on fast EOS joins (adds no extra delay when EOS join + sanction check already take `0.5 s` or more).
- Detailed debug log messages explaining why an auto-requeue was skipped or interrupted (such as a pending friend invite, offline state, sanction dialog, or active error modal).

### Changed
- Simplified the Thunderstore package description to highlight the Quickplay button more clearly.

## [0.1.0] - 2026-12-03

### Added
- **Quickplay** main menu button above **Start game** with native animations, FMOD SFX, gamepad wrap-around navigation, and compacted 7-button layout.
- Client-only **Find new match** pause menu button with dynamic 7+ button compaction and safe left label margins.
- Adaptive two-pass regional/global EOS lobby search with Steam SDR ping estimation, timezone fallback, host sanction checks, fresh-attribute validation, and full Mirror pre-scene disconnect fallback.
- Configurable matchmaking filters, 3-way mode preference (`FreeForAll`, `Teams`, `Any`), recently-left lobby deprioritization, and optional post-match auto-requeue.
- Full 19-language localization matching all locales supported by Super Battle Golf.

[0.1.1]: https://github.com/lmkHenlo/Quickplay/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/lmkHenlo/Quickplay/releases/tag/v0.1.0
