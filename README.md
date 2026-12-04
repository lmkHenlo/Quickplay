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
3. **Adaptive EOS discovery**: Queries public, unlocked lobbies matching `Application.version` and platform/crossplay rules using a two-pass regional search (`REGION == localRegion`, falling back to `REGION != localRegion` only if no strong regional match is found and `LocalRegionOnly` is `false`), respecting EOS's 30 queries/minute limit.
4. **Configurable ranking & hard filters**: Warms up Steam SDR ping coordinates (`SteamNetworkingUtils.InitRelayNetworkAccess`) on main menu load and, if still initializing on a cold-start click when discovered lobbies include `STEAM_HOST_LOCATION`, waits up to 5 s (showing `"Measuring latency..."`, cancellable) before falling back to `TIME_ZONE`. Once ready, subsequent searches have no ping wait and score Steam-hosted lobbies publishing `STEAM_HOST_LOCATION` with millisecond pings via `SteamNetworkingUtils.EstimatePingTo` (falling back to `TIME_ZONE` estimation otherwise). Applies soft latency scoring (plus optional `MaxPingMs` and `LocalRegionOnly` caps), prioritizes active matches while penalizing final-hole lobbies (with optional `SkipFinalHole` exclusion), favors populated rooms with open slot headroom (plus optional `MinPlayers` floor), supports 3-way mode preference (`FreeForAll`, `Teams`, or `Any`), supports soft penalties or hard filters for rules, dev-console cheats, and course length (`ClassicOnly`, `AllowProGolf`, `ExcludeDevConsole`, `MaxCourseLength`), and heavily deprioritizes lobbies you recently left so hopping via Quickplay prefers a fresh lobby.
5. **Matched lobby info & full Mirror fallback**: Shows the target lobby name on the first line with a clean, muted metadata line underneath (player count, estimated ping when available, rules preset, and hole progress / Driving Range status; retry index shown only on fallback attempts). Attempts EOS `JoinLobby`, fresh-attribute validation (re-checking lock/visibility and rule/console filters), host sanction checks, and Mirror `EosKcpTransport` handoff across up to the top `MaxFallbackAttempts` candidates sequentially—automatically leaving EOS and advancing to the next candidate if Mirror disconnects before loading into the host's scene. If no joinable lobby is found (or if all available lobbies were excluded by your filters, showing the filtered count), a native modal offers **Retry**, **Browse Lobbies**, **Host Game**, and **Cancel**.
6. **Auto-requeue & one-click disconnect requeue**: For lobbies joined via Quickplay, automatically leaves and searches for a new lobby when a course ends (returning to the Driving Range), when the host aborts a course mid-way, when the host closes the lobby, or optionally on host timeout (`AutoRequeueOnTimeout`). With `AutoRequeueDelaySeconds > 0` (default `5` s), displays a cancelable countdown prompt (**Find Now** / **Stay in Lobby** or **Cancel**); with `0`, exits and requeues immediately without loading the Driving Range. When auto-requeue is not active for a `LobbyClosed` or `TimedOut` disconnect (e.g., `AutoRequeueAfterMatch = false`, `AutoRequeueOnTimeout = false`, or manually joined lobbies), Quickplay adds a one-click **Find new match** button alongside **OK** on the disconnect dialog.
7. **Full 19-language localization**: Localizes all Quickplay buttons, status messages, and modal prompts across all 19 languages supported by Super Battle Golf, updating live when you change language in Settings.

## Install

### Dependencies

- Super Battle Golf `1.4.1-823` (Windows x64 Steam build; also supported on Linux / Steam Deck via Proton)
- [BepInExPack](https://thunderstore.io/c/super-battle-golf/p/BepInEx/BepInExPack/) 5.4.2305

### With a mod manager

Install Quickplay from Thunderstore with r2modman or the Thunderstore Mod Manager, then launch modded.

### By hand

Copy `Quickplay.dll` into `BepInEx/plugins/`.

## Usage

Launch Super Battle Golf and click **Quickplay** (or press A/Cross on a gamepad) at the top of the main menu.

- While connected to any online lobby as a client, open the pause menu and click **Find new match** to leave and search for a fresh lobby in one click (works even if automatic post-match requeue is disabled).
- If you are offline or logged out of EOS, Quickplay prompts you with the game's standard reconnect dialog and resumes automatically once connected.
- Press **Cancel** (`Esc` or gamepad `B`) while searching, measuring latency, or joining an EOS lobby—including during a brief `0.5 s` pre-fade grace window once matched—to abort cleanly before the loading screen fades in.
- **Join game** remains fully functional and retains all of its own saved filters and sorting.

Settings live in `BepInEx/config/com.lmkhenlo.quickplay.cfg`:

| Setting | Default | What it does |
|---|---|---|
| `General.Enabled` | `true` | Enables Quickplay (main menu Quickplay button, pause menu Find new match button, and post-match auto-requeue). Toggling off updates live; enabling after a disabled startup takes effect on the next scene load. |
| `Matchmaking.MaxFallbackAttempts` | `3` | Maximum number of top-ranked lobbies (`1`–`5`) tried sequentially if an EOS join fails, a lobby becomes locked/private or fails rule filters, a host is sanctioned, or Mirror disconnects before scene load. |
| `Matchmaking.PreferActiveMatches` | `true` | Prioritizes lobbies currently playing a course over lobbies waiting on the Driving Range. |
| `Matchmaking.PreferredMode` | `FreeForAll` | Preferred game mode weighting: `FreeForAll` (Classic FFA > Classic Teams > Custom/Pro Golf FFA > Custom/Pro Golf Teams), `Teams` (prioritizes Teams over FFA), or `Any` (no mode bias). |
| `Matchmaking.DeprioritizeCustomLobbies` | `true` | Softly penalizes lobbies with Custom or Pro Golf rules, custom items, or dev console commands enabled without excluding them. |
| `Matchmaking.ClassicOnly` | `false` | Hard-excludes lobbies with Custom or Pro Golf rules, custom items, or dev console commands enabled so only Classic lobbies are considered. |
| `Matchmaking.AllowProGolf` | `true` | Allows joining Pro Golf preset lobbies (ignored when `ClassicOnly` is `true`). |
| `Matchmaking.ExcludeDevConsole` | `false` | Hard-excludes lobbies with Console Commands (dev console / cheats) enabled without blocking other custom lobbies. |
| `Matchmaking.MaxPingMs` | `0` | Hard maximum estimated ping in milliseconds (`0`–`500`; `0` disables the hard cap and uses soft latency scoring only). When `> 0`, lobbies whose ping cannot be estimated are also excluded. |
| `Matchmaking.MinPlayers` | `1` | Minimum current players required in a lobby (`1`–`16`; `1` allows solo rooms with a soft penalty). |
| `Matchmaking.SkipFinalHole` | `false` | Hard-excludes active lobbies currently on their final hole so Quickplay does not join a match about to end. |
| `Matchmaking.LocalRegionOnly` | `false` | Only searches lobbies in your local EOS region and skips the global fallback pass. |
| `Matchmaking.MaxCourseLength` | `0` | Hard maximum configured course hole count across active matches and Driving Range lobbies (`0`–`100`; `0` disables the cap, e.g., `18` excludes custom marathon courses). |
| `Matchmaking.RecentlyLeftCooldownSeconds` | `120` | Seconds (`0`–`600`) to heavily deprioritize a lobby you just left so Quickplay puts you into a different lobby whenever another is available (`0` disables). |
| `Matchmaking.AutoRequeueAfterMatch` | `true` | Automatically leaves Quickplay lobbies and searches for a new match when a course ends, when the host aborts a course mid-way, or when the host closes the lobby (Quickplay-joined lobbies only). |
| `Matchmaking.AutoRequeueOnTimeout` | `false` | Also triggers auto-requeue when disconnected from a Quickplay lobby due to a host connection timeout (requires `AutoRequeueAfterMatch = true`; kicks remain manual). |
| `Matchmaking.AutoRequeueDelaySeconds` | `5` | Seconds (`0`–`15`) to show a cancelable countdown prompt (**Find Now** / **Stay in Lobby**) before auto-requeuing (`0` exits and requeues immediately without loading the Driving Range). |
| `Debug.DebugLogging` | `false` | Logs lobby search counts, ping estimates, candidate scores, and fallback attempts to the BepInEx log. |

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

Pass `-GameDir` if the game isn't in the default Steam folder. The script stops if the versions in `plugin/src/Plugin.cs` and `thunderstore/manifest.json` differ.

## Files

| Path | Purpose |
|---|---|
| `plugin/Quickplay.csproj` | Project file for editors. `build.ps1` doesn't need it. |
| `plugin/src/Plugin.cs` | BepInEx entry point, configuration bindings, Harmony registration, and live locale-change hook. |
| `plugin/src/MainMenuPatches.cs` | Harmony patches on `MainMenu`, `PauseMenu`, `BNetworkManager`, `CourseManager`, and `DrivingRangeManager`. |
| `plugin/src/MainMenuQuickplayUI.cs` | Clones the `Start game` button, compacts the main menu layout, refreshes navigation, and updates localized labels. |
| `plugin/src/PauseMenuQuickplayUI.cs` | Injects the client-only `Find new match` button above `Exit to Main Menu` in `PauseMenu`, dynamically compacts 7+ button layouts, and maintains safe left label margins. |
| `plugin/src/QuickplayLobbySearcher.cs` | Adaptive two-pass EOS lobby search with Steam SDR warmup wait, rate-limit cooldown, timeout, and cancellation. |
| `plugin/src/QuickplayLobbyScorer.cs` | Eligibility/hard-filter checks, Steam SDR/timezone ping estimation, and soft-latency lobby scoring. |
| `plugin/src/QuickplayController.cs` | Orchestrates offline prompts, matched lobby status display, EOS join + Mirror connect auto-fallback, host sanction checks, and modals. |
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

MIT © 2026 lmkHenlo
