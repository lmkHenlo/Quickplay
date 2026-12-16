# Playtest Checklist

Target build: Super Battle Golf `1.5.0-850`.

## 1. Main Menu UI & Localization

- [ ] **Placement**: `Quickplay` appears directly above `Start game`.
- [ ] **Visual parity**: Pill shape, font, color, hover slide/highlight animation, and hover/click FMOD SFX match `Start game` and `Join game`.
- [ ] **Curve alignment**: All 7 buttons follow the left curved backdrop (`Buttons Bg`) cleanly at `1440p` (`16:9`) and `1080p`.
- [ ] **No overlap**: `Logo` does not clip at the top, and `Exit game` stays clear of `Game version label` and `Offline label` (check both online and offline).
- [ ] **Menu transitions**: Opening `Settings`, `Credits`, `Achievements`, `Start game`, and `Join game` hides/shows the `Quickplay` button cleanly alongside the other buttons.
- [ ] **Live language switching**: Switch languages in `Settings` (test Latin e.g. `de`/`fr`/`es-ES`, Cyrillic `ru`, CJK `ja`/`zh-CN`/`ko`, and `th`/`vi`) both on the Main Menu and from inside the Pause Menu; verify the main menu button, pause menu button, progress messages, and modals update cleanly to the selected language while keeping compacted button widths and compacted vanilla sibling font sizes intact.
- [ ] **Live `[1. General] Enabled` toggle**: Toggle `[1. General] Enabled` off via an in-game config editor (e.g., ReConfig) on both the Main Menu and Pause Menu; verify the button hides live without restarting and active countdowns cancel cleanly.
- [ ] **Gamepad navigation**: D-pad / left stick Up and Down step cleanly through `Quickplay <-> Start game <-> ... <-> Exit game` with wrap-around between `Exit game` and `Quickplay`, and A/Cross submits `Quickplay`.

## 2. Quickplay Matchmaking, Hard Filters & Fallback

- [ ] **Online Quickplay & lobby info**: Clicking `Quickplay` shows `"Searching for a lobby..."` -> two-line joining status (`Joining "<name>"...` over `<players>/<max> players | <ping> ms | <rules> | Hole <cur>/<len> / Driving Range`, omitting `<ping> ms` if unknown and showing `(2/3)` only on fallback retries) -> fades in `LoadingScreen` -> spawns into a public lobby as a player (not spectator). Verify long names truncate cleanly, TMP tags (e.g. `<color=red>`) are stripped, and literal unclosed `<` characters (e.g. `<3 golf`) display intact instead of truncating.
- [ ] **Mode preference (`[2. Preferences] PreferredMode`)**: Enable `[5. Advanced] DebugLogging = true` and verify `FreeForAll`, `Teams`, and `Any` apply the expected mode bias in candidate logs while keeping active match and player-count scaling intact.
- [ ] **Hard filters (`[3. Filters]`: `ClassicOnly`, `ExcludeProGolf`, `ExcludeDevConsole`, `MaxPingMs`, `MinPlayers`, `MaxCourseLength`, `SkipFinalHole`, `LocalRegionOnly`)**:
  - Set `ClassicOnly = true` and verify custom/Pro Golf/custom-items/dev-console lobbies are excluded (including post-join fresh-attribute validation); set `ClassicOnly = false` + `ExcludeProGolf = true` to exclude only Pro Golf; set `ClassicOnly = false` + `ExcludeDevConsole = true` to exclude only dev-console lobbies while keeping normal custom lobbies.
  - Set `MaxPingMs = 60` and verify higher-ping (and unknown-ping) lobbies are excluded; set `LocalRegionOnly = true` and verify Pass 2 global fallback is skipped.
  - Set `MinPlayers = 2` (or higher) and verify under-populated lobbies are excluded.
  - Set `SkipFinalHole = true` and verify active lobbies on their final hole (`cur >= len`) are excluded (and with `SkipFinalHole = false`, verify final-hole lobbies take the `-45` soft penalty).
  - Set `MaxCourseLength = 18` and verify marathon lobbies (e.g., `78–81` holes) are excluded across both active matches and Driving Range lobbies.
  - Configure an overly strict filter (e.g., `MaxPingMs = 1` or `MinPlayers = 16`) when open public lobbies exist and verify the modal displays `"No public lobbies matched your Quickplay filters (X filtered out)."` instead of `"No available public lobbies found."`.
- [ ] **Cold-start Steam SDR ping wait**: Launch the game fresh and click `Quickplay` right after EOS login; verify `"Measuring latency..."` appears briefly (up to 5 s) while Steam SDR initializes and ranked lobbies report `(SDR)` pings (or no wait if warmup already finished on the main menu).
- [ ] **Mirror connect auto-fallback**: When a top candidate accepts EOS join but disconnects during Mirror connect before loading the host's scene (e.g., lobby fills up mid-handshake), verify Quickplay cleanly leaves EOS, caches that lobby for 30 s (without polluting the 120 s `RecentlyLeftLobbies` cooldown), and automatically tries candidate `2/3` without dumping you back on the main menu.
- [ ] **Offline prompt**: Disconnect / log out of EOS, click `Quickplay`, verify native offline reconnect prompt appears, and verify clicking `Connect` resumes Quickplay after login succeeds.
- [ ] **Legacy config migration (`0.1.0`/`0.1.1` → `0.2.0`)**: Launch once with a customized legacy `com.lmkhenlo.quickplay.cfg` (including `AllowProGolf = false`); verify all 18 settings migrate into `[1. General]`–`[5. Advanced]` (`ExcludeProGolf = true`), legacy `[Debug]`/`[General]`/`[Matchmaking]` sections are stripped on save, and a second launch does not rewrite the `.cfg` file.
- [ ] **Stalled EOS `BeingJoined` wait & recovery**: If an EOS `JoinLobby` stalls past 10 s (or after pressing **Cancel** mid-join), verify clicking **Retry** or **Quickplay** immediately shows the cancelable `"Waiting for previous connection to finish..."` modal instead of silently ignoring clicks, resumes cleanly when EOS settles, or recovers stale `BeingJoined` after 25 s.
- [ ] **Cancel mid-search / mid-join & pre-fade grace**: Press `Cancel`, `Esc`, or gamepad `B` during `"Searching for a lobby..."`, `"Measuring latency..."`, and `"Joining ..."` (including during the `0.5 s` pre-fade grace window on fast EOS joins); verify modal closes, no error appears, canceled lobbies are not penalized in `RecentlyLeftLobbies`, and clicking `Quickplay` again immediately (even during teardown) queues a clean restart.
- [ ] **No-lobbies-found 4-button modal**: When no eligible lobbies exist (or all attempts fail), verify all 4 buttons appear cleanly and work with mouse and gamepad:
  - `Retry` restarts Quickplay search.
  - `Browse Lobbies` opens the standard `LobbyBrowser`.
  - `Host Game` opens `LobbyInitializationMenu`.
  - `Cancel` dismisses the modal.
- [ ] **Return to main menu & lobby hopping**: Leave a lobby joined via Quickplay, return to main menu, verify `Quickplay` button is present once (not duplicated), click `Quickplay` again within `RecentlyLeftCooldownSeconds`, and verify it connects to a different lobby when another is available.

## 3. Pause Menu "Find new match" & Auto-Requeue

- [ ] **Pause menu button visibility**:
  - As a **client** in an online lobby (joined via Quickplay or `Join game`), open the pause menu and verify **Find new match** appears directly above **Exit to Main Menu**, aligned with the curved button widths and keyboard/gamepad Up/Down navigation (including right-navigation to player volume sliders).
  - As a **host** or in an **offline** session, verify **Find new match** is hidden.
- [ ] **Pause menu resolution / aspect-ratio change**: While paused as an online client (e.g., in `fr` `Trouver une partie`), open Settings, switch between `16:9`, `16:10` (`1280×800`), and `21:9`, return to the Pause Menu without unpausing, and verify the left text margin updates cleanly with no left-edge clipping.
- [ ] **Pause menu 1-click hop**: Click **Find new match** as a client (test with `[4. Auto-Requeue] AfterMatch = true` AND `AfterMatch = false`); verify it leaves the current lobby, returns to the main menu, and immediately starts Quickplay into a different lobby.
- [ ] **Countdown after course end (`[4. Auto-Requeue] DelaySeconds = 5`)**: Finish a course (or have the host return everyone to the Driving Range mid-course) in a Quickplay-joined lobby; verify the Driving Range loads and displays `"Match ended. Finding a new lobby in 5s..."` counting down cleanly in place without replaying open SFX, and automatically leaves and starts Quickplay at `0s` into a different lobby.
- [ ] **Countdown actions (`Find Now` / `Stay in Lobby`)**: Verify clicking `Find Now` (`Enter` / gamepad `A`) immediately exits to the main menu and starts Quickplay, and clicking `Stay in Lobby` (`Esc` / gamepad `B`) dismisses the prompt and keeps you in the lobby.
- [ ] **Instant skip (`[4. Auto-Requeue] DelaySeconds = 0`)**: Set delay to `0`, finish a course in a Quickplay-joined lobby, and verify Quickplay exits directly to the main menu without loading the Driving Range and immediately searches for a new lobby.
- [ ] **Host closes lobby / host timeout**:
  - In a Quickplay-joined lobby (including one currently waiting on the Driving Range right after join), have the host close/exit the lobby (`DisconnectReason.LobbyClosed`); verify `"Host closed the lobby. Finding a new lobby in Xs..."` (or immediate search at `0s`) appears on the main menu and can be submitted (`Find Now`) or canceled (`Cancel`).
  - With `[4. Auto-Requeue] OnTimeout = true`, verify a host connection timeout (`DisconnectReason.TimedOut`) shows `"Connection to host timed out. Finding a new lobby in Xs..."` (and does **not** trigger when `OnTimeout = false` or on `KickedFromLobby`).
  - With `[4. Auto-Requeue] AfterMatch = false` (or `OnTimeout = false` on timeout, or in a lobby joined manually via `Join game`), verify `LobbyClosed` / `TimedOut` displays the native disconnect message with **Find new match** (`Enter`) alongside **OK** (`Esc`/`B`), and clicking **Find new match** (both mid-transition and after Main Menu finishes loading) starts Quickplay cleanly; verify `KickedFromLobby` / `HostSanction` still show the vanilla 1-button `OK` dialog only.
  - Accept a Steam/EOS friend invite while the 5 s `LobbyClosed` countdown is running on the main menu; verify the countdown cancels cleanly instead of racing the invite join (and logs the skip/abort reason when `DebugLogging = true`).
- [ ] **VR / HUD-scaling compatibility** *(if using SBGVR / LightGreen)*: Open the Pause Menu as an online client in VR (World-Space canvas) and with HUD scaling active; verify `Find new match` renders cleanly with no text squishing or layout overflow.
- [ ] **Non-interference guards**: Verify auto-requeue does **not** trigger when:
  - Joining a lobby via `Join game` (Browse Lobbies) or friend invite.
  - Hosting your own lobby.
  - Initially joining a lobby that is already in the Driving Range (before playing a course).
  - Manually clicking `Exit to Main Menu` mid-match.
  - The host starts a new course while the Driving Range countdown is ticking.

## 4. Lobby Browser Non-Interference

- [ ] Open `Join game` before and after using `Quickplay`; verify saved filters (`LobbyBrowser.json`), sorting, refreshing, and manual lobby joining behave identically to vanilla.
