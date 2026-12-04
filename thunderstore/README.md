# Quickplay

Adds a **Quickplay** button directly above **Start game** on the main menu and a **Find new match** button to the in-game pause menu so you can jump straight into the best available public multiplayer lobby.

**Client-side only.** Works with vanilla public lobbies, supports all 19 game languages, and leaves **Join game** (the lobby browser) completely intact.

## How it works

- Searches public, non-password lobbies matching your game version and platform/crossplay settings (checking your local region first, with an optional `LocalRegionOnly` lock).
- Uses Steam SDR ping estimates (with timezone fallback) for soft latency scoring, plus optional hard filters for max ping (`MaxPingMs`), minimum players (`MinPlayers`), final-hole skipping (`SkipFinalHole`), Classic-only (`ClassicOnly`), Pro Golf (`AllowProGolf`), dev-console exclusion (`ExcludeDevConsole`), and max hole count (`MaxCourseLength`).
- Prioritizes lobbies actively playing a course over lobbies waiting on the Driving Range, favors populated rooms with open slot headroom, supports **FreeForAll**, **Teams**, or **Any** mode preference, and deprioritizes lobbies you just left so Quickplay puts you into a fresh room when hopping lobbies.
- Displays the matched lobby's name, player count, estimated ping, rules preset, and hole progress / Driving Range status while connecting, and automatically falls back across up to the top `MaxFallbackAttempts` ranked lobbies (default `3`, configurable `1`–`5`) if an EOS join fails, a lobby becomes locked/private or fails rule filters, a host is sanctioned, or Mirror disconnects before loading into the host's scene.
- Adds a client-only **Find new match** button to the pause menu (with dynamic layout compaction and responsive text sizing) for 1-click lobby hopping, adds a one-click **Find new match** button alongside **OK** on `LobbyClosed`/`TimedOut` disconnect dialogs when auto-requeue isn't active, and automatically requeues Quickplay lobbies when a match ends, when the host aborts a course mid-way, when the host closes the lobby, or optionally on host timeout (with a cancelable countdown prompt, or instant skip at `0` seconds).
- If no joinable lobby is available, offers **Retry**, **Browse Lobbies**, **Host Game**, and **Cancel**.

## Settings

`BepInEx/config/com.lmkhenlo.quickplay.cfg`:

- `General.Enabled` (default `true`): enable Quickplay (main menu Quickplay button, pause menu Find new match button, and post-match auto-requeue). Toggling off updates live; enabling after a disabled startup takes effect on the next scene load.
- `Matchmaking.MaxFallbackAttempts` (default `3`, range `1`–`5`): how many top lobbies to try sequentially if an EOS join fails, a lobby becomes locked/private or fails rule filters, a host is sanctioned, or Mirror disconnects before scene load.
- `Matchmaking.PreferActiveMatches` (default `true`): prioritize lobbies actively playing a course over Driving Range lobbies.
- `Matchmaking.PreferredMode` (default `FreeForAll`): `FreeForAll`, `Teams`, or `Any`.
- `Matchmaking.DeprioritizeCustomLobbies` (default `true`): softly deprioritize Custom/Pro Golf rules, custom items, and dev-console lobbies.
- `Matchmaking.ClassicOnly` (default `false`): hard-exclude Custom/Pro Golf, custom-item, and dev-console lobbies.
- `Matchmaking.AllowProGolf` (default `true`): allow joining Pro Golf preset lobbies (ignored when `ClassicOnly` is `true`).
- `Matchmaking.ExcludeDevConsole` (default `false`): hard-exclude lobbies with Console Commands / cheats enabled without blocking other custom lobbies.
- `Matchmaking.MaxPingMs` (default `0`, range `0`–`500`): hard maximum estimated ping in ms (`0` disables the hard cap; when `> 0`, lobbies whose ping cannot be estimated are also excluded).
- `Matchmaking.MinPlayers` (default `1`, range `1`–`16`): minimum current players required in a lobby.
- `Matchmaking.SkipFinalHole` (default `false`): hard-exclude active lobbies currently on their final hole.
- `Matchmaking.LocalRegionOnly` (default `false`): only search your local EOS region and skip the global fallback pass.
- `Matchmaking.MaxCourseLength` (default `0`, range `0`–`100`): hard maximum configured course hole count across active matches and Driving Range lobbies (`0` disables; e.g., `18` skips marathon courses).
- `Matchmaking.RecentlyLeftCooldownSeconds` (default `120`, range `0`–`600`): seconds to deprioritize a lobby you just left (`0` disables).
- `Matchmaking.AutoRequeueAfterMatch` (default `true`): automatically leave Quickplay lobbies and find a new match when a course ends, the host aborts a course, or the host closes the lobby.
- `Matchmaking.AutoRequeueOnTimeout` (default `false`): also auto-requeue on host connection timeout (requires `AutoRequeueAfterMatch = true`; kicks remain manual).
- `Matchmaking.AutoRequeueDelaySeconds` (default `5`, range `0`–`15`): seconds to wait with a cancelable countdown before auto-requeuing (`0` skips straight out without loading the Driving Range).
- `Debug.DebugLogging` (default `false`): log lobby discovery, ping estimates, scores, and fallback attempts.

Built for Super Battle Golf `1.4.1-823` (Windows Steam / Linux via Proton). Source: https://github.com/lmkHenlo/Quickplay
