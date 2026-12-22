# Quickplay

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square)](https://github.com/lmkHenlo/Quickplay/blob/master/LICENSE)

Adds a **Quickplay** button directly above **Start game** on the main menu and a **Find new match** button to the in-game pause menu so you can jump straight into the best available public multiplayer lobby.

**Client-side only.** Works with vanilla public lobbies, supports all 19 game languages, and leaves **Join game** (the lobby browser) completely intact.

## How it works

- Searches public, non-password lobbies matching your game version and platform/crossplay settings, checking your local region first and automatically expanding worldwide if no strong nearby match is found or if local candidates fail (unless `LocalRegionOnly` is enabled).
- Uses Steam SDR ping estimates (with `~` timezone fallback) for latency scoring, plus filters for max ping (`MaxPingMs`), player range (`MinPlayers`/`MaxPlayers`), late-match skipping (`SkipFinalHole`, `MaxMatchProgressPercent`), strict mode (`RequirePreferredMode`), Classic-only (`ClassicOnly`), Pro Golf (`ExcludeProGolf`), custom items (`ExcludeCustomItems`), dev-console (`ExcludeDevConsole`), custom courses (`ExcludeCustomCourses`), blocked hosts (`ExcludeBlockedHosts`), and max hole count (`MaxCourseLength`).
- Supports 3-way match state preference (`ActiveMatches`, `DrivingRange`, `Any`), 4-way lobby size preference (`Any`, `Small`, `Medium`, `Large`), **FreeForAll** / **Teams** / **Any** mode preference, session-scoped host reputation (`HostReputation`: skips hosts who kicked you and penalizes timeout/jittery hosts), bounded near-tie score jitter, and recently-left lobby avoidance (soft penalty or hard-skip via `StrictLobbyHop`).
- Shows the matched lobby's name, player count, estimated ping (`39 ms` SDR or `~50 ms` TZ), rules preset, and hole progress / Driving Range status while connecting, with a brief `0.5 s` cancel grace window before the loading screen fades in.
- Automatically tries up to `MaxFallbackAttempts` top-ranked lobbies in a row (default `3`, range `1`–`5`) if a join fails, a lobby closes/locks mid-handshake, or a connection drops before the match loads—and recovers cleanly with a cancelable wait modal if a prior connection is still settling.
- Adds a client-only **Find new match** button to the pause menu for 1-click lobby hopping, adds a one-click **Find new match** button alongside **OK** on `LobbyClosed`/`TimedOut` disconnect dialogs when auto-requeue is off, and optionally auto-requeues Quickplay lobbies when a match ends, the host aborts a course, the host closes the lobby, the host times out, or a populated lobby empties out (`BelowPlayers`).
- If no joinable lobby is available, offers **Keep Searching** (continuous 12 s polling queue), **Retry**, **Browse Lobbies**, and **Cancel**.

## Settings

`BepInEx/config/com.lmkhenlo.quickplay.cfg` (existing `0.1.x` and `0.2.0` configs auto-migrate on first launch):

| Section | Key | Default | Description |
|---|---|---|---|
| **`[1. General]`** | `Enabled` | `true` | Master toggle for Quickplay (main menu button, pause menu button, and auto-requeue). Disabling updates live; re-enabling after a disabled startup applies on the next scene load |
| **`[2. Preferences]`** | `PreferredMode` | `FreeForAll` | Game mode to prioritize (`FreeForAll`, `Teams`, or `Any`) |
| | `PreferredMatchState` | `ActiveMatches` | Match state to prioritize (`ActiveMatches`, `DrivingRange`, or `Any`) |
| | `PreferredLobbySize` | `Any` | Preferred player count tier (`Any`, `Small` 2–6p, `Medium` 6–12p, `Large` 10+p) |
| | `DeprioritizeCustomLobbies` | `true` | Prefer Classic lobbies over Custom, Pro Golf, custom-item, and Console Commands lobbies while keeping them as fallbacks (ignored when `ClassicOnly` is `true`) |
| | `RecentlyLeftCooldownSeconds` | `120` | Seconds (`0`–`600`) to avoid rejoining a lobby you just left (`0` = disabled) |
| | `StrictLobbyHop` | `false` | Hard-skip recently left lobbies during `RecentlyLeftCooldownSeconds` instead of allowing fallback |
| **`[3. Filters]`** | `ClassicOnly` | `false` | Only join Classic lobbies (overrides `DeprioritizeCustomLobbies`, `ExcludeProGolf`, `ExcludeCustomItems`, and `ExcludeDevConsole`; `ExcludeCustomCourses` stays independent) |
| | `RequirePreferredMode` | `false` | Only join lobbies matching `PreferredMode` instead of falling back to other modes (ignored when `PreferredMode` is `Any`) |
| | `ExcludeProGolf` | `false` | Skip Pro Golf preset lobbies (ignored when `ClassicOnly` is `true`) |
| | `ExcludeCustomItems` | `false` | Skip lobbies using the Custom items preset (ignored when `ClassicOnly` is `true`) |
| | `ExcludeDevConsole` | `false` | Skip lobbies with Console Commands (cheats) enabled (ignored when `ClassicOnly` is `true`) |
| | `ExcludeCustomCourses` | `false` | Skip active matches playing a Custom course (independent of `ClassicOnly`) |
| | `ExcludeBlockedHosts` | `false` | Skip lobbies hosted by players on your Super Battle Golf or Steam block list |
| | `MaxPingMs` | `0` | Max estimated ping in ms (`0`–`500`; `0` = no limit; also skips unknown-ping lobbies when `> 0`) |
| | `MinPlayers` | `1` | Minimum current players required in a lobby (`1`–`16`) |
| | `MaxPlayers` | `0` | Maximum current players allowed in a lobby (`0`–`64`; `0` = no limit) |
| | `MaxCourseLength` | `0` | Max course hole count across active matches and Driving Range lobbies (`0`–`100`; `0` = no limit, e.g., `18` skips marathon courses) |
| | `SkipFinalHole` | `false` | Skip active matches currently on their final hole |
| | `MaxMatchProgressPercent` | `0` | Skip active matches at or past this completed-hole % (`0`–`99`; `0` = disabled; Hole 1 is always 0%) |
| | `LocalRegionOnly` | `false` | Only search lobbies in your region instead of expanding worldwide |
| **`[4. Auto-Requeue]`** | `AfterMatch` | `true` | Automatically leave Quickplay lobbies and find a new match when a course ends, the host aborts mid-course, or the host closes the lobby |
| | `OnTimeout` | `false` | Also auto-requeue on host connection timeout (requires `AfterMatch = true`; kicks remain manual) |
| | `BelowPlayers` | `0` | Auto-requeue if a Quickplay lobby drops from above this count to or below it (`0`–`16`; `0` = disabled; active range `2`–`16`; independent of `AfterMatch`) |
| | `DelaySeconds` | `5` | Seconds (`0`–`15`) to wait with a cancelable countdown before auto-requeuing (`0` = requeue immediately) |
| **`[5. Advanced]`** | `MaxFallbackAttempts` | `3` | Max top-ranked lobbies (`1`–`5`) to try in a row if connecting to one fails or gets rejected |
| | `HostReputation` | `true` | Session-scoped host tracking: 20 min skip on kicks and 10 min decaying penalties on timeouts or sustained poor/jittery connections |
| | `DebugLogging` | `false` | Log lobby discovery, ping estimates, scores, and fallback attempts |

Built for Super Battle Golf `1.5.1-868` (Windows Steam / Linux via Proton). Source & issues: [GitHub](https://github.com/lmkHenlo/Quickplay).

## License

[MIT](https://github.com/lmkHenlo/Quickplay/blob/master/LICENSE) © 2026 lmkHenlo
