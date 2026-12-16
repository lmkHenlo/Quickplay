# Quickplay

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square)](LICENSE)
[![standard-readme compliant](https://img.shields.io/badge/readme%20style-standard-brightgreen.svg?style=flat-square)](https://github.com/RichardLitt/standard-readme)

A client-side mod for Super Battle Golf that adds a **Quickplay** button directly above **Start game** on the main menu and a **Find new match** button to the in-game pause menu.

Clicking **Quickplay** searches public EOS lobbies, ranks them by latency, active match status, player count, and rules, and connects you to the best available lobby automatically without opening or altering the existing lobby browser.

## Table of Contents

- [Background](#background)
- [Install](#install)
- [Usage](#usage)
- [Building from source](#building-from-source)
- [Files](#files)
- [Maintainers](#maintainers)
- [Contributing](#contributing)
- [License](#license)

## Background

Super Battle Golf discovers multiplayer games through Epic Online Services (EOS) lobbies in the `SBG` bucket and connects players to the host over Mirror's `EosKcpTransport`. Normally, joining a public match requires opening the lobby browser, waiting for it to refresh, sorting by ping or player count, and clicking a lobby.

Quickplay automates that flow while leaving **Join game** and its saved filters completely untouched:

1. **Main menu button**: Clones the existing **Start game** button (`MainMenuButton`, `Animator`, `ControllerSelectable`, `UiSfx`) so visuals, hover animations, FMOD sound effects, and gamepad wrap-around navigation (`SingleAxisNavigationGroup`) match natively. The logo and menu buttons are slightly compacted vertically so all 7 buttons fit cleanly inside the 1080p reference layout without overlapping the version or offline labels.
2. **Pause menu lobby hop**: Clones the **Exit to Main Menu** button inside `PauseMenu` to add a **Find new match** button for connected online clients (hidden when hosting or playing offline), dynamically compacting the pause menu layout when 7+ buttons are active and adjusting safe left label margins so long localized text fits cleanly, letting you leave the current lobby and jump straight into a new Quickplay search in one click.
3. **Adaptive EOS discovery**: Queries public, unlocked lobbies matching `Application.version` and platform/crossplay rules using a two-pass regional search (`REGION == localRegion`, falling back to `REGION != localRegion` when no strong regional match is found—or automatically running a deferred global fallback if a small regional batch fails—unless `LocalRegionOnly` is `true`), respecting EOS's 30 queries/minute limit.
4. **Configurable ranking & hard filters**: Warms up Steam SDR ping coordinates (`SteamNetworkingUtils.InitRelayNetworkAccess`) on main menu load and, if still initializing on a cold-start click when discovered lobbies include `STEAM_HOST_LOCATION`, waits up to 5 s (showing `"Measuring latency..."`, cancellable) before falling back to `TIME_ZONE`. Once ready, subsequent searches have no ping wait and score Steam-hosted lobbies publishing `STEAM_HOST_LOCATION` with millisecond pings via `SteamNetworkingUtils.EstimatePingTo` (falling back to `TIME_ZONE` estimation otherwise). Applies soft latency scoring (plus optional `MaxPingMs` and `LocalRegionOnly` caps), prioritizes active matches while penalizing final-hole lobbies (with optional `SkipFinalHole` exclusion), favors populated rooms with open slot headroom (plus optional `MinPlayers` floor), supports 3-way mode preference (`FreeForAll`, `Teams`, or `Any`), supports soft penalties or hard filters for rules, dev-console cheats, and course length (`ClassicOnly`, `ExcludeProGolf`, `ExcludeDevConsole`, `MaxCourseLength`), and heavily deprioritizes lobbies you recently left so hopping via Quickplay prefers a fresh lobby.
5. **Matched lobby info, full Mirror fallback & EOS recovery**: Shows the target lobby name on the first line with a clean, muted metadata line underneath (player count, estimated ping when available, rules preset, and hole progress / Driving Range status; retry index shown only on fallback attempts). Attempts EOS `JoinLobby`, fresh-attribute validation (re-checking lock/visibility and rule/console filters), host sanction checks, and Mirror `EosKcpTransport` handoff across up to the top `MaxFallbackAttempts` candidates sequentially—automatically leaving EOS and advancing to the next candidate if a lobby closes mid-handshake or Mirror disconnects before loading into the host's scene. If a previous EOS join is still settling (or hung past timeout), clicking **Quickplay** or **Retry** displays a cancelable `"Waiting for previous connection to finish..."` modal and recovers stale `BeingJoined` states automatically instead of locking the button. If no joinable lobby is found (or if all available lobbies were excluded by your filters, showing the filtered count), a native modal offers **Retry**, **Browse Lobbies**, **Host Game**, and **Cancel**.
6. **Auto-requeue & one-click disconnect requeue**: For lobbies joined via Quickplay, automatically leaves and searches for a new lobby when a course ends (returning to the Driving Range), when the host aborts a course mid-way, when the host closes the lobby, or optionally on host timeout (`[4. Auto-Requeue] OnTimeout`). With `[4. Auto-Requeue] DelaySeconds > 0` (default `5` s), displays a cancelable countdown prompt (**Find Now** / **Stay in Lobby** or **Cancel**); with `0`, exits and requeues immediately without loading the Driving Range. When auto-requeue is not active for a `LobbyClosed` or `TimedOut` disconnect (e.g., `AfterMatch = false`, `OnTimeout = false`, or manually joined lobbies), Quickplay adds a one-click **Find new match** button alongside **OK** on the disconnect dialog.
7. **Full 19-language localization**: Localizes all Quickplay buttons, status messages, and modal prompts across all 19 languages supported by Super Battle Golf, updating live when you change language in Settings.

## Install

### Dependencies

- Super Battle Golf `1.5.0-850` (Windows x64 Steam build; also supported on Linux / Steam Deck via Proton)
- [BepInExPack](https://thunderstore.io/c/super-battle-golf/p/BepInEx/BepInExPack/) 5.4.2305

### With a mod manager

Install Quickplay from Thunderstore with r2modman or the Thunderstore Mod Manager, then launch modded.

### By hand

Copy `Quickplay.dll` into `BepInEx/plugins/`.

## Usage

Launch Super Battle Golf and click **Quickplay** (or press A/Cross on a gamepad) at the top of the main menu.

- While connected to any online lobby as a client, open the pause menu and click **Find new match** to leave and search for a fresh lobby in one click (works even if automatic post-match requeue is disabled).
- If you are offline or logged out of EOS, Quickplay prompts you with the game's standard reconnect dialog and resumes automatically once connected.
- Press **Cancel** (`Esc` or gamepad `B`) while waiting for a previous connection, searching, measuring latency, or joining a lobby—including during a brief `0.5 s` pre-fade grace window once matched—to abort cleanly before the loading screen fades in (clicking **Quickplay** again right away queues a clean restart).
- **Join game** remains fully functional and retains all of its own saved filters and sorting.

Settings live in `BepInEx/config/com.lmkhenlo.quickplay.cfg` (existing configs from `0.1.0`/`0.1.1` are automatically migrated on first launch):

| Section | Key | Default | Description |
|---|---|---|---|
| **`[1. General]`** | `Enabled` | `true` | Master toggle for Quickplay (main menu button, pause menu button, and auto-requeue). Disabling updates live; re-enabling after a disabled startup applies on the next scene load |
| **`[2. Preferences]`** | `PreferredMode` | `FreeForAll` | Game mode to prioritize when ranking lobbies (`FreeForAll`, `Teams`, or `Any` for no mode preference) |
| | `PreferActiveMatches` | `true` | Prioritize lobbies actively playing a course over lobbies waiting on the Driving Range |
| | `DeprioritizeCustomLobbies` | `true` | Prefer Classic lobbies over Custom, Pro Golf, custom-item, and Console Commands lobbies while still allowing them as fallbacks (ignored when `ClassicOnly` is `true`) |
| | `RecentlyLeftCooldownSeconds` | `120` | Seconds (`0`–`600`) to avoid rejoining a lobby you just left so Quickplay puts you into a different room when available (`0` = disabled) |
| **`[3. Filters]`** | `ClassicOnly` | `false` | Only join Classic lobbies, skipping all Custom, Pro Golf, custom-item, and Console Commands lobbies (overrides `DeprioritizeCustomLobbies`, `ExcludeProGolf`, and `ExcludeDevConsole`) |
| | `ExcludeProGolf` | `false` | Skip lobbies using the Pro Golf rules preset (ignored when `ClassicOnly` is `true`) |
| | `ExcludeDevConsole` | `false` | Skip lobbies with Console Commands (cheats) enabled without blocking other custom lobbies (ignored when `ClassicOnly` is `true`) |
| | `MaxPingMs` | `0` | Maximum estimated ping in milliseconds (`0`–`500`; `0` = no limit). When above `0`, lobbies whose ping cannot be estimated are also skipped |
| | `MinPlayers` | `1` | Minimum number of players currently in a lobby required to join (`1`–`16`; `1` allows solo lobbies) |
| | `MaxCourseLength` | `0` | Maximum course hole count allowed across both active matches and Driving Range lobbies (`0`–`100`; `0` = no limit, e.g., `18` skips marathon courses) |
| | `SkipFinalHole` | `false` | Skip active matches that are already on their final hole |
| | `LocalRegionOnly` | `false` | Only search lobbies in your region instead of expanding worldwide when no nearby lobby is found |
| **`[4. Auto-Requeue]`** | `AfterMatch` | `true` | Automatically leave Quickplay lobbies and find a new match when a course ends, the host aborts mid-course, or the host closes the lobby (Quickplay lobbies only) |
| | `OnTimeout` | `false` | Also auto-requeue when disconnected from a Quickplay lobby due to a host timeout (requires `AfterMatch = true`; kicks remain manual) |
| | `DelaySeconds` | `5` | Seconds (`0`–`15`) to wait with a cancelable countdown before auto-requeuing when `AfterMatch` is enabled (`0` = requeue immediately without loading the Driving Range) |
| **`[5. Advanced]`** | `MaxFallbackAttempts` | `3` | Maximum number of top-ranked lobbies (`1`–`5`) Quickplay will try in a row if connecting to one fails or gets rejected |
| | `DebugLogging` | `false` | Log lobby discovery counts, ping estimates, candidate scores, and fallback attempts to the BepInEx log |

## Building from source

Requirements: PowerShell 7 (`pwsh`; Windows PowerShell 5.1 is not supported), the game, and BepInEx 5's core folder (`BepInEx.dll` and `0Harmony.dll`). The .NET SDK isn't needed: `build.ps1` is the canonical build script and uses the C# compiler that ships with PowerShell 7.

```powershell
# Build to build/plugins/Quickplay.dll
pwsh ./build.ps1 -BepInExCore "$env:APPDATA\r2modmanPlus-local\SuperBattleGolf\profiles\Default\BepInEx\core"

# Also install into a profile (plugins/Quickplay/) and make the Thunderstore zip in build/
pwsh ./build.ps1 -BepInExCore "$env:APPDATA\r2modmanPlus-local\SuperBattleGolf\profiles\Default\BepInEx\core" `
                 -InstallTo   "$env:APPDATA\r2modmanPlus-local\SuperBattleGolf\profiles\Default\BepInEx\plugins" `
                 -Package
```

Pass `-GameDir` if the game isn't in the default Steam folder. The script stops if the versions in `plugin/src/Plugin.cs`, `plugin/Quickplay.csproj`, and `thunderstore/manifest.json` differ.

## Files

| Path | Purpose |
|---|---|
| `plugin/Quickplay.csproj` | Project file for editors. `build.ps1` doesn't need it. |
| `plugin/src/Plugin.cs` | BepInEx entry point, numbered configuration bindings, automatic legacy config migrator, Harmony registration, and live locale-change hook. |
| `plugin/src/MainMenuPatches.cs` | Harmony patches on `MainMenu`, `PauseMenu`, `BNetworkManager`, `CourseManager`, and `DrivingRangeManager`. |
| `plugin/src/MenuButtonHelper.cs` | Shared `MainMenuButton` reflection handles, staged button cloning, localization stripping, and responsive text sizing. |
| `plugin/src/MainMenuQuickplayUI.cs` | Clones the `Start game` button, compacts the main menu layout, refreshes navigation, and updates localized labels. |
| `plugin/src/PauseMenuQuickplayUI.cs` | Injects the client-only `Find new match` button above `Exit to Main Menu` in `PauseMenu`, dynamically compacts 7+ button layouts, and maintains safe left label margins. |
| `plugin/src/QuickplayLobbySearcher.cs` | Adaptive two-pass EOS lobby search with Steam SDR warmup wait, rate-limit cooldown, timeout, and cancellation. |
| `plugin/src/QuickplayLobbyScorer.cs` | Eligibility/hard-filter checks, Steam SDR/timezone ping estimation, and soft-latency lobby scoring. |
| `plugin/src/QuickplayEosSession.cs` | Low-level EOS lobby join/leave lifecycle, stale `BeingJoined` wait/recovery, direct orphan leave, and active-lobby restoration. |
| `plugin/src/QuickplayController.cs` | Orchestrates offline prompts, matched lobby status display, deferred Pass-2 fallback, Mirror connect handoff, host sanction checks, and modals. |
| `plugin/src/QuickplayAutoRequeue.cs` | Tracks Quickplay sessions and handles post-match, host-aborted-course, lobby-closed, and pause-menu requeue flows. |
| `plugin/src/QuickplayLocalization.cs` | 19-language string tables matching all locales supported by Super Battle Golf. |
| `thunderstore/` | Thunderstore page README, `manifest.json`, and `icon.png`. |
| `docs/testing.md` | Manual playtest checklist. |
| `build.ps1` | Builds the plugin; `-InstallTo` copies it into a profile, `-Package` makes the Thunderstore zip. |

## Maintainers

[@lmkHenlo](https://github.com/lmkHenlo)

## Contributing

Issues and pull requests are welcome. Please include the game build and the BepInEx log for bugs.

## License

[MIT](LICENSE) © 2026 lmkHenlo
