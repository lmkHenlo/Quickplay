# Changelog

All notable changes to Quickplay are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [1.0.0] - 2026-12-21

### Added
- **Host reputation tracking (`[5. Advanced] HostReputation`, default `true`)**: Session-scoped `OwnerId` tracking that hard-skips hosts who kicked you for 20 minutes (even if they recreate the lobby with a new ID) and applies 10-minute linearly decaying soft penalties (capped at 400 pts) to hosts who timed out (in-session or during pre-scene Mirror connect) or showed sustained poor/jittery Mirror connections after a 15-second post-load warmup.
- **Continuous queue ("Keep Searching")**: Replaced `Host Game` on the 4-button no-lobbies modal with **Keep Searching** (`Keep Searching`, `Retry`, `Browse Lobbies`, `Cancel`), polling every 12 seconds within EOS rate limits with live in-place countdown text until a match opens or you cancel (automatically aborting on offline state, friend invites, or error dialogs).
- **Low-population auto-requeue (`[4. Auto-Requeue] BelowPlayers`, default `0`)**: Auto-requeues Quickplay lobbies that drop from above the configured player count down to or below it (active range `2`–`16`, independent of `AfterMatch`), with a peak-player guard so lobbies that started small are never exited, a 3-second debounce, mid-countdown refill detection, and per-lobby suppression when choosing **Stay in Lobby**.
- **Strict mode & lobby-hop filters**: Added `[3. Filters] RequirePreferredMode` (default `false`) to hard-filter lobbies to `[2. Preferences] PreferredMode` (ignored when `Any`, also re-validated against fresh EOS attributes after join) and `[2. Preferences] StrictLobbyHop` (default `false`) to hard-skip recently left lobbies during `RecentlyLeftCooldownSeconds` instead of keeping them as fallbacks.
- **Opt-in blocked-host filtering (`[3. Filters] ExcludeBlockedHosts`, default `false`)**: Skips lobbies hosted by players on your Super Battle Golf EOS block list (`Block list.dat`) or Steam block list, checking cached host identities during ranking and verifying uncached Steam hosts in parallel with the host sanction check before Mirror handoff.
- **Lobby size preference & cap**: Added `[2. Preferences] PreferredLobbySize` (`Any`, `Small`, `Medium`, `Large`) for soft population scoring (and Pass-1 regional alignment when not `Any`) plus `[3. Filters] MaxPlayers` (`0`–`64`, `0` = no limit).
- **Late-match progress cap (`[3. Filters] MaxMatchProgressPercent`, default `0`)**: Skips active matches whose completed hole percentage meets or exceeds the configured threshold (`1`–`99`; Hole 1 is always `0%` completed and never skipped).
- **Granular custom filters**: Added `[3. Filters] ExcludeCustomItems` (ignored when `ClassicOnly = true`) and `[3. Filters] ExcludeCustomCourses` (independent of `ClassicOnly`), both also re-validated against fresh EOS attributes right after joining.
- **Approximate ping clarity & near-tie score jitter**: Joining modal now prefixes coarse timezone ping estimates with `~` (`~50 ms`) while keeping exact Steam SDR pings unprefixed (`39 ms`), and scoring adds bounded `±5` pt jitter to reduce simultaneous last-slot join races across Quickplay users.
- Full 19-language translations for all new **Keep Searching** and low-population countdown strings.

### Changed
- **BREAKING CHANGE (config key):** Replaced `[2. Preferences] PreferActiveMatches` with `[2. Preferences] PreferredMatchState` (`ActiveMatches`, `DrivingRange`, `Any`), allowing players to actively prefer Driving Range lobbies. Existing `0.2.0` (`[2. Preferences] PreferActiveMatches`) and legacy `0.1.x` (`[Matchmaking] PreferActiveMatches`) configs migrate automatically (`true` → `ActiveMatches`, `false` → `Any`) on first launch.
- Updated target compatibility and verification for Super Battle Golf `1.5.1-868`.

## [0.2.0] - 2026-12-16

### Added
- Cancelable `"Waiting for previous connection to finish..."` status modal (localized across all 19 languages) when Quickplay is clicked while an EOS lobby process is still settling or right after canceling a slow join, plus automatic stale `BeingJoined` recovery when EOS hangs past 25 s.
- Deferred Pass-2 global fallback when a Pass-1-only regional search exhausts its local candidates and `[3. Filters] LocalRegionOnly` is `false`.
- Automatic one-time migration of existing `0.1.0`/`0.1.1` config files into the new numbered section layout (including inverting `AllowProGolf` into `ExcludeProGolf` and cleaning up legacy sections).

### Changed
- **BREAKING CHANGE (config layout):** Reorganized `com.lmkhenlo.quickplay.cfg` into numbered sections (`[1. General]`, `[2. Preferences]`, `[3. Filters]`, `[4. Auto-Requeue]`, `[5. Advanced]`), shortened `[4. Auto-Requeue]` keys to `AfterMatch`, `OnTimeout`, and `DelaySeconds`, replaced `AllowProGolf` with `ExcludeProGolf` (default `false`) for consistent opt-in filter polarity, and rewrote all setting descriptions in plain player-facing language. Existing configs migrate automatically on first launch.
- Updated target compatibility and build verification for Super Battle Golf `1.5.0-850`, adopting `1.5.0`'s lobby-validity checks before Mirror handoff so mid-handshake lobby closures fall back cleanly to the next candidate.

### Fixed
- Fixed permanent Quickplay button lockout when an EOS `JoinLobby` WebSocket stalls past timeout and leaves `CurrentLobby.ProcessStatus` stuck in `BeingJoined`.
- Fixed a race where a late-completing abandoned `JoinLobby` callback after stale recovery could overwrite `BEosLobbyManager.CurrentLobby` while joining or playing in a newer lobby.
- Fixed the manual disconnect requeue modal flashing during Quickplay's pre-scene Mirror fallback loop when a candidate lobby closes or times out before the game scene loads.
- Fixed pending Main Menu auto-requeue actions overwriting active error dialogs (`FullScreenMessage.IsDisplayingError`).
- Fixed an unprotected `InputManager.DisableMode(InputMode.ForceDisabled)` call in `QuickplayController` teardown that could throw during game shutdown.
- Fixed duplicate `"Searching for a lobby..."` modal open SFX/animation when Pass 2 started without a latency-measurement step, avoided rewriting `.cfg` on routine startups, and cleared retained menu UI object references across scene transitions.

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

[1.0.0]: https://github.com/lmkHenlo/Quickplay/compare/v0.2.0...v1.0.0
[0.2.0]: https://github.com/lmkHenlo/Quickplay/compare/v0.1.1...v0.2.0
[0.1.1]: https://github.com/lmkHenlo/Quickplay/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/lmkHenlo/Quickplay/releases/tag/v0.1.0
