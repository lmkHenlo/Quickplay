using System;
using System.Collections;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using Epic.OnlineServices;
using HarmonyLib;
using Mirror;
using PlayEveryWare.EpicOnlineServices;
using TMPro;
using UnityEngine;

namespace Quickplay
{
    internal static class QuickplayAutoRequeue
    {
        private enum PendingMainMenuAction
        {
            None,
            ImmediateRequeue,
            LowPopulationImmediateRequeue,
            PauseMenuRequeue,
            ManualDisconnectRequeue,
            LobbyClosedCountdown,
            TimedOutCountdown
        }

        private const float SceneReadyTimeoutSeconds = 8.0f;
        private const int CountdownPollIntervalMs = 100;
        private const float LowPopPollIntervalSeconds = 2.0f;
        private const int LowPopWakePollSliceMs = 200;
        private const float LowPopDebounceSeconds = 3.0f;

        private static readonly FieldInfo FullScreenMessageTextField =
            AccessTools.Field(typeof(FullScreenMessage), "message");

        private static readonly FieldInfo MainMenuSanctionsQueueField =
            AccessTools.Field(typeof(MainMenu), "sanctionsQueue");

        private static readonly FieldInfo IsExitingToMainMenuField =
            AccessTools.Field(typeof(GameManager), "isExitingToMainMenu");

        private static bool _isQuickplaySession;
        private static bool _hasEnteredOnlineGameScene;
        private static bool _playedActiveCourse;
        private static bool _pendingDrivingRangeCountdown;
        private static PendingMainMenuAction _pendingMainMenuAction = PendingMainMenuAction.None;
        private static CancellationTokenSource _countdownCts;
        private static CancellationTokenSource _lowPopMonitorCts;
        private static int _peakSessionPlayers;
        private static bool _suppressedLowPopForCurrentLobby;
        private static bool _userLeftWakeup;
        private static bool _userLeftSubscribed;
        private static bool _ownsCountdownModal;
        private static FullScreenMessage _cachedMessageInstance;
        private static TMP_Text _cachedMessageText;

        internal static void Cleanup()
        {
            UnsubscribeUserLeftLobby();
            ClearQuickplaySession("Plugin unloaded");
            _cachedMessageInstance = null;
            _cachedMessageText = null;
        }

        internal static void MarkQuickplaySessionStarted()
        {
            CancelActiveCountdown("New Quickplay session started");
            StopLowPopulationMonitor();
            _isQuickplaySession = true;
            _hasEnteredOnlineGameScene = false;
            _playedActiveCourse = false;
            _pendingDrivingRangeCountdown = false;
            _peakSessionPlayers = 0;
            _suppressedLowPopForCurrentLobby = false;
            _userLeftWakeup = false;
            _ownsCountdownModal = false;
            _pendingMainMenuAction = PendingMainMenuAction.None;
        }

        internal static void MarkEnteredOnlineGameScene()
        {
            if (_isQuickplaySession)
            {
                _hasEnteredOnlineGameScene = true;
                QuickplayHostReputation.OnEnteredOnlineClientSession();
                EnsureLowPopulationMonitorRunning();
            }
        }

        internal static void ClearQuickplaySession(string reason)
        {
            CancelActiveCountdown(reason);
            StopLowPopulationMonitor();
            _isQuickplaySession = false;
            _hasEnteredOnlineGameScene = false;
            _playedActiveCourse = false;
            _pendingDrivingRangeCountdown = false;
            _peakSessionPlayers = 0;
            _suppressedLowPopForCurrentLobby = false;
            _userLeftWakeup = false;
            _ownsCountdownModal = false;
            _pendingMainMenuAction = PendingMainMenuAction.None;
        }

        internal static void OnPluginDisabled()
        {
            bool hideModal = _ownsCountdownModal;
            _ownsCountdownModal = false;
            _pendingMainMenuAction = PendingMainMenuAction.None;
            _pendingDrivingRangeCountdown = false;
            CancelActiveCountdown("Quickplay disabled in config");
            StopLowPopulationMonitor();
            if (hideModal && !FullScreenMessage.IsDisplayingError && FullScreenMessage.IsDisplayingAnyMessage)
            {
                FullScreenMessage.Hide();
            }
        }

        internal static void CancelActiveCountdown(string reason)
        {
            if (_countdownCts != null)
            {
                Plugin.LogDebug($"Canceling auto-requeue countdown ({reason}).");
                try
                {
                    _countdownCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        internal static void OnCourseStartClient()
        {
            if (!_isQuickplaySession || NetworkServer.active)
            {
                return;
            }

            if (!SingletonBehaviour<DrivingRangeManager>.HasInstance)
            {
                _hasEnteredOnlineGameScene = true;
                _playedActiveCourse = true;
                _pendingDrivingRangeCountdown = false;
                CancelActiveCountdown("Entered active course");
                EnsureLowPopulationMonitorRunning();
            }
        }

        /// <summary>
        /// Harmony prefix for CourseManager.UserCode_RpcInformEndingCourse.
        /// Returns false only when Delay == 0 and we immediately exit to MainMenu instead of loading the Driving Range.
        /// </summary>
        internal static bool OnCourseEndingRpc()
        {
            if (!CanAutoRequeueInGameSession())
            {
                return true;
            }

            int delay = GetDelaySeconds();
            if (delay <= 0)
            {
                if (IsExitingToMainMenu())
                {
                    return true;
                }

                Plugin.LogDebug("Course ended in Quickplay lobby (delay=0s); exiting immediately to main menu to auto-requeue.");
                CancelActiveCountdown("Immediate auto-requeue on course end");
                _pendingDrivingRangeCountdown = false;
                _playedActiveCourse = false;
                _pendingMainMenuAction = PendingMainMenuAction.ImmediateRequeue;
                LoadingScreen.Show(false);
                GameManager.ExitToMainMenu(false, true, null);
                return false;
            }

            Plugin.LogDebug($"Course ended in Quickplay lobby; scheduling {delay}s Driving Range auto-requeue countdown.");
            _pendingDrivingRangeCountdown = true;
            return true;
        }

        internal static void OnDrivingRangeEntered()
        {
            if (_isQuickplaySession && NetworkClient.active && !NetworkServer.active)
            {
                // Ensure _hasEnteredOnlineGameScene is marked even if BNetworkManager.IsChangingScene
                // beat SceneManager.sceneLoaded during Mirror handoff.
                MarkEnteredOnlineGameScene();
            }

            if (!CanAutoRequeueInGameSession())
            {
                return;
            }

            if (!_pendingDrivingRangeCountdown && !_playedActiveCourse)
            {
                return;
            }

            _pendingDrivingRangeCountdown = false;
            _playedActiveCourse = false;

            int delay = GetDelaySeconds();
            if (delay <= 0)
            {
                Plugin.LogDebug("Entered Driving Range after course in Quickplay lobby (delay=0s); exiting to main menu to auto-requeue.");
                _pendingMainMenuAction = PendingMainMenuAction.ImmediateRequeue;
                GameManager.ExitToMainMenu(false, false, null);
                return;
            }

            RunDrivingRangeCountdownAsync(delay).Forget();
        }

        /// <summary>
        /// Harmony prefix for BNetworkManager.DisplayDisconnectReasonMessage(DisconnectReason).
        /// Returns false only when Quickplay replaces the vanilla 1-button disconnect modal with a
        /// 2-button modal offering one-click "Find new match" alongside "OK".
        /// </summary>
        internal static bool OnDisconnectReason(DisconnectReason reason)
        {
            if (reason == DisconnectReason.KickedFromLobby || reason == DisconnectReason.HostSanction)
            {
                // Never let a pending pause-menu or auto-requeue action wipe out a kick or sanction dialog.
                if (_pendingMainMenuAction != PendingMainMenuAction.None)
                {
                    Plugin.LogDebug($"Clearing pending main menu action ({_pendingMainMenuAction}) due to {reason}.");
                    _pendingMainMenuAction = PendingMainMenuAction.None;
                }

                CancelActiveCountdown($"Disconnected ({reason})");
                return true;
            }

            bool isLobbyClosed = reason == DisconnectReason.LobbyClosed;
            bool isTimedOut = reason == DisconnectReason.TimedOut;
            if (!isLobbyClosed && !isTimedOut)
            {
                return true;
            }

            if (Plugin.Enabled == null || !Plugin.Enabled.Value)
            {
                Plugin.LogDebug($"Skipping disconnect auto-requeue ({reason}): Quickplay is disabled.");
                return true;
            }

            if (NetworkServer.active)
            {
                Plugin.LogDebug($"Skipping disconnect auto-requeue ({reason}): local client is hosting.");
                return true;
            }

            if (QuickplayController.IsRunning)
            {
                // Pre-scene Quickplay fallback owns disconnect recovery; suppress both vanilla and manual disconnect modals.
                Plugin.LogDebug($"Suppressing disconnect modal ({reason}) while Quickplay fallback is active.");
                return false;
            }

            bool autoRequeueEligible = true;
            string skipReason = null;

            if (Plugin.AutoRequeueAfterMatch == null || !Plugin.AutoRequeueAfterMatch.Value)
            {
                autoRequeueEligible = false;
                skipReason = "Auto-Requeue AfterMatch is false";
            }
            else if (isTimedOut && (Plugin.AutoRequeueOnTimeout == null || !Plugin.AutoRequeueOnTimeout.Value))
            {
                autoRequeueEligible = false;
                skipReason = "Auto-Requeue OnTimeout is false";
            }
            else if (!_isQuickplaySession)
            {
                autoRequeueEligible = false;
                skipReason = "lobby was not joined via Quickplay";
            }
            else if (!_hasEnteredOnlineGameScene)
            {
                autoRequeueEligible = false;
                skipReason = "client had not entered an online game scene";
            }

            if (autoRequeueEligible)
            {
                CancelActiveCountdown(isLobbyClosed ? "Host closed lobby" : "Connection to host timed out");
                _pendingDrivingRangeCountdown = false;
                _playedActiveCourse = false;

                int delay = GetDelaySeconds();
                _pendingMainMenuAction = delay <= 0
                    ? PendingMainMenuAction.ImmediateRequeue
                    : (isLobbyClosed ? PendingMainMenuAction.LobbyClosedCountdown : PendingMainMenuAction.TimedOutCountdown);

                Plugin.LogDebug($"Quickplay lobby disconnected ({reason}); scheduled {_pendingMainMenuAction} on main menu (delay={delay}s).");
                return true;
            }

            Plugin.LogDebug($"Skipping disconnect auto-requeue ({reason}): {skipReason}.");

            // Offer a manual one-click "Find new match" button alongside "OK" on LobbyClosed/TimedOut modals
            // when auto-requeue is not active for this disconnect.
            if (!BNetworkManager.CurrentlyPlayingOffline
                && !BNetworkManager.IsOfflineOrLoggedOut
                && _pendingMainMenuAction == PendingMainMenuAction.None)
            {
                ShowManualDisconnectRequeueModal(reason);
                return false;
            }

            return true;
        }

        private static void ShowManualDisconnectRequeueModal(DisconnectReason reason)
        {
            Debug.Log($"Client is about to be disconnected due to reason: {reason}");
            string message = LocalizationManager.GetString(StringTable.UI, $"DISCONNECT_{reason}");
            bool acted = false;

            FullScreenMessage.Hide();
            FullScreenMessage.Show(
                new FullScreenMessage.MessageOptions(message, null, false),
                new FullScreenMessage.ButtonEntry(
                    QuickplayLocalization.Get(QuickplayTextKey.FindNewMatch),
                    () =>
                    {
                        if (acted)
                        {
                            return;
                        }

                        acted = true;
                        TriggerRequeueFromDisconnectModal(reason);
                    },
                    false,
                    true,
                    false
                ),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.MISC_Ok,
                    () =>
                    {
                        if (acted)
                        {
                            return;
                        }

                        acted = true;
                        FullScreenMessage.Hide();
                    },
                    true,
                    false,
                    false
                )
            );

            Plugin.LogDebug($"Displayed manual disconnect modal ({reason}) with one-click 'Find new match' button.");
        }

        private static void TriggerRequeueFromDisconnectModal(DisconnectReason reason)
        {
            FullScreenMessage.Hide();

            if (Plugin.Enabled == null || !Plugin.Enabled.Value)
            {
                Plugin.LogDebug($"Ignoring disconnect modal 'Find new match' ({reason}): Quickplay is disabled.");
                return;
            }

            CancelActiveCountdown($"Disconnect modal Find new match ({reason})");

            if (SingletonBehaviour<MainMenu>.HasInstance)
            {
                MainMenu mainMenu = SingletonBehaviour<MainMenu>.Instance;
                bool loadingDone = IsLoadingScreenIdle();
                bool networkIdle = !NetworkClient.active && !NetworkServer.active;
                bool eosIdle = BEosLobbyManager.CurrentLobby == null
                    || BEosLobbyManager.CurrentLobby.ProcessStatus == BEosLobby.OngoingProcessStatus.None;

                if (loadingDone && networkIdle && eosIdle && !QuickplayController.IsRunning)
                {
                    Plugin.LogDebug($"Disconnect modal 'Find new match' ({reason}) starting Quickplay immediately on main menu.");
                    QuickplayController.StartQuickplay(mainMenu);
                }
                else
                {
                    Plugin.LogDebug($"Disconnect modal 'Find new match' ({reason}) waiting for disconnect teardown before starting Quickplay.");
                    HandlePendingMainMenuActionAsync(mainMenu, PendingMainMenuAction.ManualDisconnectRequeue).Forget();
                }

                return;
            }

            // Clicked while still transitioning back to MainMenu; OnMainMenuLoaded will pick it up.
            Plugin.LogDebug($"Disconnect modal 'Find new match' ({reason}) queued for main menu load.");
            _pendingMainMenuAction = PendingMainMenuAction.ManualDisconnectRequeue;
        }

        internal static void TriggerImmediateRequeueFromPauseMenu()
        {
            if (NetworkServer.active || !NetworkClient.active)
            {
                return;
            }

            if (BNetworkManager.CurrentlyPlayingOffline || BNetworkManager.IsOfflineOrLoggedOut)
            {
                return;
            }

            Plugin.LogDebug("Pause Menu 'Find new match' clicked; exiting to main menu to start Quickplay.");
            CancelActiveCountdown("Pause menu Find new match");
            _pendingDrivingRangeCountdown = false;
            _playedActiveCourse = false;
            _pendingMainMenuAction = PendingMainMenuAction.PauseMenuRequeue;
            GameManager.ExitToMainMenu(false, false, null);
        }

        internal static void OnClientStopped()
        {
            CancelActiveCountdown("Client stopped");
            StopLowPopulationMonitor();
            _isQuickplaySession = false;
            _hasEnteredOnlineGameScene = false;
            _playedActiveCourse = false;
            _pendingDrivingRangeCountdown = false;
            _peakSessionPlayers = 0;
            _suppressedLowPopForCurrentLobby = false;
            _userLeftWakeup = false;
            // Intentionally preserve _pendingMainMenuAction across the transition to MainMenu.
        }

        internal static void OnMainMenuLoaded(MainMenu mainMenu)
        {
            if (mainMenu == null || _pendingMainMenuAction == PendingMainMenuAction.None)
            {
                return;
            }

            PendingMainMenuAction action = _pendingMainMenuAction;
            _pendingMainMenuAction = PendingMainMenuAction.None;

            HandlePendingMainMenuActionAsync(mainMenu, action).Forget();
        }

        private static bool CanAutoRequeueInGameSession()
        {
            if (Plugin.Enabled == null || !Plugin.Enabled.Value)
            {
                return false;
            }

            if (Plugin.AutoRequeueAfterMatch == null || !Plugin.AutoRequeueAfterMatch.Value)
            {
                return false;
            }

            if (!_isQuickplaySession)
            {
                return false;
            }

            if (NetworkServer.active || !NetworkClient.active)
            {
                return false;
            }

            if (BNetworkManager.CurrentlyPlayingOffline || BNetworkManager.IsOfflineOrLoggedOut)
            {
                return false;
            }

            return true;
        }

        private static int GetDelaySeconds()
        {
            return Plugin.AutoRequeueDelaySeconds != null
                ? Mathf.Clamp(Plugin.AutoRequeueDelaySeconds.Value, 0, 15)
                : 5;
        }

        private static async UniTaskVoid RunDrivingRangeCountdownAsync(int delaySeconds)
        {
            CancellationTokenSource cts = ResetCountdownCts();
            CancellationToken ct = cts.Token;

            try
            {
                // Wait for the Driving Range loading screen to finish fading out before showing the prompt.
                double waitStart = Time.realtimeSinceStartupAsDouble;
                while (!IsLoadingScreenIdle()
                    && Time.realtimeSinceStartupAsDouble - waitStart < SceneReadyTimeoutSeconds)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!SingletonBehaviour<DrivingRangeManager>.HasInstance || !NetworkClient.active || NetworkServer.active)
                    {
                        return;
                    }

                    await UniTask.Delay(CountdownPollIntervalMs, true, PlayerLoopTiming.Update, ct);
                }

                // Wait one frame for CourseManager.OnStartClient to finish setup.
                await UniTask.Yield(PlayerLoopTiming.Update, ct);

                if (!CanAutoRequeueInGameSession() || !SingletonBehaviour<DrivingRangeManager>.HasInstance)
                {
                    return;
                }

                // Don't clobber an active error/disconnect dialog.
                if (FullScreenMessage.IsDisplayingError)
                {
                    Plugin.LogDebug("Skipping Driving Range auto-requeue countdown: an error/disconnect dialog is displayed.");
                    return;
                }

                bool decided = false;
                _ownsCountdownModal = true;
                FullScreenMessage.Show(
                    new FullScreenMessage.MessageOptions(FormatDrivingRangeMessage(delaySeconds), QuickplayLocalization.Get(QuickplayTextKey.Quickplay), false),
                    new FullScreenMessage.ButtonEntry(
                        QuickplayLocalization.Get(QuickplayTextKey.FindNow),
                        () =>
                        {
                            if (decided)
                            {
                                return;
                            }

                            decided = true;
                            _ownsCountdownModal = false;
                            if (Plugin.Enabled != null && !Plugin.Enabled.Value)
                            {
                                FullScreenMessage.Hide();
                                return;
                            }

                            Plugin.LogDebug("User selected 'Find Now' on Driving Range auto-requeue prompt.");
                            CancelActiveCountdown("User chose Find Now");
                            _pendingMainMenuAction = PendingMainMenuAction.ImmediateRequeue;
                            GameManager.ExitToMainMenu(false, false, null);
                        },
                        false,
                        true,
                        false
                    ),
                    new FullScreenMessage.ButtonEntry(
                        QuickplayLocalization.Get(QuickplayTextKey.StayInLobby),
                        () =>
                        {
                            if (decided)
                            {
                                return;
                            }

                            decided = true;
                            _ownsCountdownModal = false;
                            Plugin.LogDebug("User selected 'Stay in Lobby' on Driving Range auto-requeue prompt.");
                            CancelActiveCountdown("User chose Stay in Lobby");
                            FullScreenMessage.Hide();
                        },
                        true,
                        false,
                        false
                    )
                );

                bool completed = await RunCountdownLoopAsync(
                    delaySeconds,
                    () => decided,
                    () =>
                    {
                        if (!SingletonBehaviour<DrivingRangeManager>.HasInstance)
                        {
                            return "left Driving Range";
                        }

                        if (!NetworkClient.active || NetworkServer.active)
                        {
                            return "client disconnected or hosting";
                        }

                        if (!FullScreenMessage.IsDisplayingAnyMessage)
                        {
                            return "prompt was dismissed";
                        }

                        if (FullScreenMessage.IsDisplayingError)
                        {
                            return "an error dialog appeared";
                        }

                        return null;
                    },
                    FormatDrivingRangeMessage,
                    "Driving Range auto-requeue",
                    ct
                );

                if (!completed || decided || ct.IsCancellationRequested)
                {
                    return;
                }

                if (!CanAutoRequeueInGameSession() || !SingletonBehaviour<DrivingRangeManager>.HasInstance)
                {
                    return;
                }

                decided = true;
                Plugin.LogDebug("Driving Range auto-requeue countdown finished; exiting to main menu.");
                _pendingMainMenuAction = PendingMainMenuAction.ImmediateRequeue;
                GameManager.ExitToMainMenu(false, false, null);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error during Driving Range auto-requeue countdown: " + ex);
            }
            finally
            {
                DisposeCountdownCtsIfCurrent(cts);
            }
        }

        private static async UniTaskVoid HandlePendingMainMenuActionAsync(MainMenu mainMenu, PendingMainMenuAction action)
        {
            CancellationTokenSource cts = ResetCountdownCts();
            CancellationToken ct = cts.Token;

            try
            {
                double waitStart = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - waitStart < SceneReadyTimeoutSeconds)
                {
                    ct.ThrowIfCancellationRequested();
                    if (mainMenu == null)
                    {
                        return;
                    }

                    bool loadingDone = IsLoadingScreenIdle();
                    bool networkIdle = !NetworkClient.active && !NetworkServer.active;
                    bool eosIdle = BEosLobbyManager.CurrentLobby == null
                        || BEosLobbyManager.CurrentLobby.ProcessStatus == BEosLobby.OngoingProcessStatus.None;

                    if (loadingDone && networkIdle && eosIdle)
                    {
                        break;
                    }

                    await UniTask.Delay(CountdownPollIntervalMs, true, PlayerLoopTiming.Update, ct);
                }

                // Yield one frame so MainMenu's own sanction/invite completion callbacks run first.
                await UniTask.Yield(PlayerLoopTiming.Update, ct);

                bool isManualRequeue = action == PendingMainMenuAction.PauseMenuRequeue
                    || action == PendingMainMenuAction.ManualDisconnectRequeue;
                bool bypassAfterMatchGate = isManualRequeue
                    || action == PendingMainMenuAction.LowPopulationImmediateRequeue;
                if (mainMenu == null || ct.IsCancellationRequested)
                {
                    return;
                }

                if (Plugin.Enabled == null || !Plugin.Enabled.Value)
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: Quickplay is disabled.");
                    return;
                }

                if (!bypassAfterMatchGate && (Plugin.AutoRequeueAfterMatch == null || !Plugin.AutoRequeueAfterMatch.Value))
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: Auto-Requeue AfterMatch is false.");
                    return;
                }

                if (BNetworkManager.IsOfflineOrLoggedOut)
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: offline or logged out.");
                    return;
                }

                if (!string.IsNullOrEmpty(BNetworkManager.EosLobbyToConnectToFromMainMenu))
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: Steam/EOS preset lobby connect is pending.");
                    return;
                }

                if (HasPendingSanctions(mainMenu))
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: player sanction message is pending.");
                    return;
                }

                if (FullScreenMessage.IsDisplayingError)
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: an error/kick dialog is displayed.");
                    return;
                }

                if (QuickplayController.IsRunning)
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: Quickplay is already running.");
                    return;
                }

                if (NetworkClient.active || NetworkServer.active)
                {
                    Plugin.LogDebug($"Skipping {action} on main menu: a network session is already active.");
                    return;
                }

                if (action == PendingMainMenuAction.ImmediateRequeue
                    || action == PendingMainMenuAction.LowPopulationImmediateRequeue
                    || isManualRequeue)
                {
                    Plugin.LogDebug(action == PendingMainMenuAction.PauseMenuRequeue
                        ? "Pause Menu 'Find new match' starting Quickplay on main menu."
                        : action == PendingMainMenuAction.ManualDisconnectRequeue
                            ? "Disconnect modal 'Find new match' starting Quickplay on main menu."
                            : action == PendingMainMenuAction.LowPopulationImmediateRequeue
                                ? "Low-population auto-requeue starting Quickplay on main menu."
                                : "Auto-requeue starting Quickplay on main menu.");
                    FullScreenMessage.Hide();
                    QuickplayController.StartQuickplay(mainMenu);
                    return;
                }

                int delaySeconds = GetDelaySeconds();
                if (delaySeconds <= 0)
                {
                    FullScreenMessage.Hide();
                    QuickplayController.StartQuickplay(mainMenu);
                    return;
                }

                bool decided = false;
                _ownsCountdownModal = true;
                FullScreenMessage.Show(
                    new FullScreenMessage.MessageOptions(FormatMainMenuDisconnectMessage(action, delaySeconds), QuickplayLocalization.Get(QuickplayTextKey.Quickplay), false),
                    new FullScreenMessage.ButtonEntry(
                        QuickplayLocalization.Get(QuickplayTextKey.FindNow),
                        () =>
                        {
                            if (decided)
                            {
                                return;
                            }

                            decided = true;
                            _ownsCountdownModal = false;
                            if (Plugin.Enabled != null && !Plugin.Enabled.Value)
                            {
                                FullScreenMessage.Hide();
                                return;
                            }

                            Plugin.LogDebug($"User selected 'Find Now' on {action} prompt.");
                            CancelActiveCountdown($"User chose Find Now ({action})");
                            FullScreenMessage.Hide();
                            QuickplayController.StartQuickplay(mainMenu);
                        },
                        false,
                        true,
                        false
                    ),
                    new FullScreenMessage.ButtonEntry(
                        Localization.UI.MISC_Cancel,
                        () =>
                        {
                            if (decided)
                            {
                                return;
                            }

                            decided = true;
                            _ownsCountdownModal = false;
                            Plugin.LogDebug($"User canceled {action} on main menu.");
                            CancelActiveCountdown($"User canceled ({action})");
                            FullScreenMessage.Hide();
                        },
                        true,
                        false,
                        false
                    )
                );

                bool completed = await RunCountdownLoopAsync(
                    delaySeconds,
                    () => decided,
                    () =>
                    {
                        if (mainMenu == null)
                        {
                            return "main menu destroyed";
                        }

                        if (!string.IsNullOrEmpty(BNetworkManager.EosLobbyToConnectToFromMainMenu))
                        {
                            return "Steam/EOS preset lobby invite is pending";
                        }

                        if (QuickplayController.IsRunning || NetworkClient.active || NetworkServer.active)
                        {
                            return "Quickplay or a network session became active";
                        }

                        if (FullScreenMessage.IsDisplayingError)
                        {
                            return "an error dialog appeared";
                        }

                        if (!FullScreenMessage.IsDisplayingAnyMessage)
                        {
                            return "prompt was dismissed";
                        }

                        return null;
                    },
                    secs => FormatMainMenuDisconnectMessage(action, secs),
                    action.ToString(),
                    ct
                );

                if (!completed || decided || ct.IsCancellationRequested || mainMenu == null)
                {
                    return;
                }

                if (BNetworkManager.IsOfflineOrLoggedOut)
                {
                    Plugin.LogDebug($"Aborted {action} after countdown: offline or logged out.");
                    return;
                }

                if (!string.IsNullOrEmpty(BNetworkManager.EosLobbyToConnectToFromMainMenu))
                {
                    Plugin.LogDebug($"Aborted {action} after countdown: Steam/EOS preset lobby invite is pending.");
                    return;
                }

                if (QuickplayController.IsRunning || NetworkClient.active || NetworkServer.active)
                {
                    Plugin.LogDebug($"Aborted {action} after countdown: Quickplay or a network session became active.");
                    return;
                }

                decided = true;
                Plugin.LogDebug($"{action} countdown finished; starting Quickplay.");
                FullScreenMessage.Hide();
                QuickplayController.StartQuickplay(mainMenu);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error during main menu auto-requeue handoff: " + ex);
            }
            finally
            {
                DisposeCountdownCtsIfCurrent(cts);
            }
        }

        private static bool IsLoadingScreenIdle()
        {
            return !LoadingScreen.IsVisible && !LoadingScreen.IsFadingScreenIn && !LoadingScreen.IsFadingScreenOut;
        }

        private static async UniTask<bool> RunCountdownLoopAsync(
            int delaySeconds,
            Func<bool> isDecided,
            Func<string> getAbortReason,
            Func<int, string> formatMessage,
            string countdownLabel,
            CancellationToken ct)
        {
            double countdownEnd = Time.realtimeSinceStartupAsDouble + delaySeconds;
            int lastDisplayedSeconds = delaySeconds;

            while (!isDecided())
            {
                ct.ThrowIfCancellationRequested();

                string abortReason = getAbortReason();
                if (abortReason != null)
                {
                    Plugin.LogDebug($"Aborted {countdownLabel} countdown: {abortReason}.");
                    return false;
                }

                double remaining = countdownEnd - Time.realtimeSinceStartupAsDouble;
                if (remaining <= 0.0)
                {
                    return true;
                }

                int wholeSeconds = Math.Max(1, (int)Math.Ceiling(remaining));
                if (wholeSeconds != lastDisplayedSeconds)
                {
                    lastDisplayedSeconds = wholeSeconds;
                    UpdateFullScreenMessageTextInPlace(formatMessage(wholeSeconds));
                }

                await UniTask.Delay(CountdownPollIntervalMs, true, PlayerLoopTiming.Update, ct);
            }

            return false;
        }

        private static string FormatDrivingRangeMessage(int secondsRemaining)
        {
            return QuickplayLocalization.Format(QuickplayTextKey.MatchEndedCountdown, secondsRemaining);
        }

        private static string FormatMainMenuDisconnectMessage(PendingMainMenuAction action, int secondsRemaining)
        {
            QuickplayTextKey key = action == PendingMainMenuAction.TimedOutCountdown
                ? QuickplayTextKey.TimedOutCountdown
                : QuickplayTextKey.LobbyClosedCountdown;
            return QuickplayLocalization.Format(key, secondsRemaining);
        }

        internal static bool ShouldTriggerLowPopulation(int currentPlayers, int peakPlayers, int threshold, bool suppressed)
        {
            return !suppressed
                && threshold >= 2
                && currentPlayers >= 1
                && peakPlayers > threshold
                && currentPlayers <= threshold;
        }

        internal static bool ShouldSuppressLowPopOnModalCleared(bool isChangingScene, bool isLoadingScreenIdle)
        {
            return !isChangingScene && isLoadingScreenIdle;
        }

        internal static bool CanEvaluateLowPopUiState(bool pauseMenuPaused, bool hasActiveCountdown, bool displayingAnyMessage)
        {
            return !pauseMenuPaused && !hasActiveCountdown && !displayingAnyMessage;
        }

        internal static bool ShouldCompleteLowPopulationExit(int finalPlayers, int liveThreshold)
        {
            return liveThreshold >= 2 && finalPlayers >= 1 && finalPlayers <= liveThreshold;
        }

        private static void EnsureUserLeftSubscribed()
        {
            if (_userLeftSubscribed)
            {
                return;
            }

            _userLeftSubscribed = true;
            BEosLobbyManager.UserLeftLobby += OnEosUserLeftLobby;
        }

        private static void UnsubscribeUserLeftLobby()
        {
            if (!_userLeftSubscribed)
            {
                return;
            }

            _userLeftSubscribed = false;
            BEosLobbyManager.UserLeftLobby -= OnEosUserLeftLobby;
        }

        private static void OnEosUserLeftLobby(ProductUserId userId)
        {
            ProductUserId localUserId = EOSManager.Instance != null
                ? EOSManager.Instance.GetProductUserId()
                : null;
            if (localUserId != null && userId == localUserId)
            {
                return;
            }

            _userLeftWakeup = true;
        }

        private static void EnsureLowPopulationMonitorRunning()
        {
            if (!_isQuickplaySession
                || !_hasEnteredOnlineGameScene
                || !NetworkClient.active
                || NetworkServer.active
                || _lowPopMonitorCts != null)
            {
                return;
            }

            EnsureUserLeftSubscribed();
            CancellationTokenSource cts = new CancellationTokenSource();
            _lowPopMonitorCts = cts;
            MonitorLowPopulationAsync(cts).Forget();
        }

        private static void StopLowPopulationMonitor()
        {
            if (_lowPopMonitorCts != null)
            {
                CancellationTokenSource cts = _lowPopMonitorCts;
                _lowPopMonitorCts = null;
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                try
                {
                    cts.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private static int GetCurrentLobbyMemberCount()
        {
            BEosLobby lobby = BEosLobbyManager.CurrentLobby;
            if (lobby == null || !lobby.IsValid())
            {
                return 0;
            }

            return lobby.MemberCount > (uint)int.MaxValue ? int.MaxValue : (int)lobby.MemberCount;
        }

        private static bool CanEvaluateLowPopulationNow(out int currentPlayers, out int threshold)
        {
            currentPlayers = 0;
            threshold = Plugin.AutoRequeueBelowPlayers != null
                ? Mathf.Clamp(Plugin.AutoRequeueBelowPlayers.Value, 0, 16)
                : 0;

            if (Plugin.Enabled == null || !Plugin.Enabled.Value)
            {
                return false;
            }

            if (!_isQuickplaySession || !_hasEnteredOnlineGameScene)
            {
                return false;
            }

            if (!NetworkClient.active || NetworkServer.active)
            {
                return false;
            }

            if (BNetworkManager.CurrentlyPlayingOffline || BNetworkManager.IsOfflineOrLoggedOut)
            {
                return false;
            }

            if (BNetworkManager.IsChangingScene || !IsLoadingScreenIdle())
            {
                return false;
            }

            currentPlayers = GetCurrentLobbyMemberCount();
            if (currentPlayers > _peakSessionPlayers)
            {
                _peakSessionPlayers = currentPlayers;
            }

            if (!CanEvaluateLowPopUiState(PauseMenu.IsPaused, _countdownCts != null, FullScreenMessage.IsDisplayingAnyMessage))
            {
                return false;
            }

            return ShouldTriggerLowPopulation(currentPlayers, _peakSessionPlayers, threshold, _suppressedLowPopForCurrentLobby);
        }

        private static async UniTaskVoid MonitorLowPopulationAsync(CancellationTokenSource cts)
        {
            CancellationToken ct = cts.Token;
            try
            {
                while (!ct.IsCancellationRequested
                    && _isQuickplaySession
                    && NetworkClient.active
                    && !NetworkServer.active)
                {
                    _userLeftWakeup = false;
                    if (CanEvaluateLowPopulationNow(out int currentPlayers, out int threshold))
                    {
                        Plugin.LogDebug($"Quickplay lobby dropped to {currentPlayers} players (peak={_peakSessionPlayers}, threshold={threshold}); waiting {LowPopDebounceSeconds:F0}s debounce.");
                        await UniTask.WaitForSeconds(LowPopDebounceSeconds, true, PlayerLoopTiming.Update, ct, false);

                        if (!ct.IsCancellationRequested
                            && CanEvaluateLowPopulationNow(out int confirmedPlayers, out int confirmedThreshold))
                        {
                            int delay = GetDelaySeconds();
                            if (delay <= 0)
                            {
                                if (!IsExitingToMainMenu())
                                {
                                    Plugin.LogDebug($"Lobby remained at {confirmedPlayers} players (delay=0s); exiting to main menu to auto-requeue.");
                                    _pendingMainMenuAction = PendingMainMenuAction.LowPopulationImmediateRequeue;
                                    GameManager.ExitToMainMenu(false, false, null);
                                }

                                return;
                            }

                            await RunLowPopulationCountdownAsync(confirmedPlayers, confirmedThreshold, delay);
                        }
                    }

                    double sliceEnd = Time.realtimeSinceStartupAsDouble + LowPopPollIntervalSeconds;
                    while (!ct.IsCancellationRequested
                        && !_userLeftWakeup
                        && Time.realtimeSinceStartupAsDouble < sliceEnd)
                    {
                        await UniTask.Delay(LowPopWakePollSliceMs, true, PlayerLoopTiming.Update, ct);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in low-population auto-requeue monitor: " + ex);
            }
            finally
            {
                if (ReferenceEquals(_lowPopMonitorCts, cts))
                {
                    _lowPopMonitorCts = null;
                }

                try
                {
                    cts.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private static async UniTask RunLowPopulationCountdownAsync(int initialPlayers, int threshold, int delaySeconds)
        {
            CancellationTokenSource cts = ResetCountdownCts();
            CancellationToken ct = cts.Token;

            try
            {
                if (FullScreenMessage.IsDisplayingAnyMessage || FullScreenMessage.IsDisplayingError)
                {
                    return;
                }

                bool decided = false;
                _ownsCountdownModal = true;
                FullScreenMessage.Show(
                    new FullScreenMessage.MessageOptions(FormatLowPopulationMessage(initialPlayers, delaySeconds), QuickplayLocalization.Get(QuickplayTextKey.Quickplay), false),
                    new FullScreenMessage.ButtonEntry(
                        QuickplayLocalization.Get(QuickplayTextKey.FindNow),
                        () =>
                        {
                            if (decided)
                            {
                                return;
                            }

                            decided = true;
                            _ownsCountdownModal = false;
                            if (Plugin.Enabled != null && !Plugin.Enabled.Value)
                            {
                                FullScreenMessage.Hide();
                                return;
                            }

                            Plugin.LogDebug("User selected 'Find Now' on low-population auto-requeue prompt.");
                            CancelActiveCountdown("User chose Find Now (low population)");
                            _pendingMainMenuAction = PendingMainMenuAction.LowPopulationImmediateRequeue;
                            GameManager.ExitToMainMenu(false, false, null);
                        },
                        false,
                        true,
                        false
                    ),
                    new FullScreenMessage.ButtonEntry(
                        QuickplayLocalization.Get(QuickplayTextKey.StayInLobby),
                        () =>
                        {
                            if (decided)
                            {
                                return;
                            }

                            decided = true;
                            _ownsCountdownModal = false;
                            _suppressedLowPopForCurrentLobby = true;
                            Plugin.LogDebug("User selected 'Stay in Lobby' on low-population auto-requeue prompt; suppressing further low-population prompts in this lobby.");
                            CancelActiveCountdown("User chose Stay in Lobby (low population)");
                            FullScreenMessage.Hide();
                        },
                        true,
                        false,
                        false
                    )
                );

                bool completed = await RunCountdownLoopAsync(
                    delaySeconds,
                    () => decided,
                    () =>
                    {
                        if (!_isQuickplaySession || !NetworkClient.active || NetworkServer.active)
                        {
                            return "client disconnected or hosting";
                        }

                        if (BNetworkManager.IsChangingScene || !IsLoadingScreenIdle())
                        {
                            if (!FullScreenMessage.IsDisplayingError && FullScreenMessage.IsDisplayingAnyMessage)
                            {
                                FullScreenMessage.Hide();
                            }

                            return "scene transition started";
                        }

                        int liveThreshold = Plugin.AutoRequeueBelowPlayers != null
                            ? Mathf.Clamp(Plugin.AutoRequeueBelowPlayers.Value, 0, 16)
                            : 0;
                        if (liveThreshold < 2)
                        {
                            if (!FullScreenMessage.IsDisplayingError && FullScreenMessage.IsDisplayingAnyMessage)
                            {
                                FullScreenMessage.Hide();
                            }

                            return "BelowPlayers disabled in config";
                        }

                        int nowPlayers = GetCurrentLobbyMemberCount();
                        if (nowPlayers > liveThreshold)
                        {
                            if (!FullScreenMessage.IsDisplayingError && FullScreenMessage.IsDisplayingAnyMessage)
                            {
                                FullScreenMessage.Hide();
                            }

                            return $"lobby refilled to {nowPlayers} players";
                        }

                        if (FullScreenMessage.IsDisplayingError)
                        {
                            return "an error dialog appeared";
                        }

                        if (!FullScreenMessage.IsDisplayingAnyMessage)
                        {
                            if (ShouldSuppressLowPopOnModalCleared(BNetworkManager.IsChangingScene, IsLoadingScreenIdle()))
                            {
                                _suppressedLowPopForCurrentLobby = true;
                            }

                            return "prompt was dismissed";
                        }

                        return null;
                    },
                    secs =>
                    {
                        int nowPlayers = GetCurrentLobbyMemberCount();
                        return FormatLowPopulationMessage(nowPlayers > 0 ? nowPlayers : initialPlayers, secs);
                    },
                    "Low-population auto-requeue",
                    ct
                );

                if (!completed || decided || ct.IsCancellationRequested)
                {
                    return;
                }

                if (!_isQuickplaySession
                    || !NetworkClient.active
                    || NetworkServer.active
                    || (Plugin.Enabled != null && !Plugin.Enabled.Value))
                {
                    return;
                }

                int finalThreshold = Plugin.AutoRequeueBelowPlayers != null
                    ? Mathf.Clamp(Plugin.AutoRequeueBelowPlayers.Value, 0, 16)
                    : 0;
                int finalPlayers = GetCurrentLobbyMemberCount();
                if (!ShouldCompleteLowPopulationExit(finalPlayers, finalThreshold))
                {
                    if (!FullScreenMessage.IsDisplayingError && FullScreenMessage.IsDisplayingAnyMessage)
                    {
                        FullScreenMessage.Hide();
                    }

                    return;
                }

                decided = true;
                Plugin.LogDebug($"Low-population auto-requeue countdown finished ({finalPlayers} players); exiting to main menu.");
                _pendingMainMenuAction = PendingMainMenuAction.LowPopulationImmediateRequeue;
                GameManager.ExitToMainMenu(false, false, null);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error during low-population auto-requeue countdown: " + ex);
            }
            finally
            {
                DisposeCountdownCtsIfCurrent(cts);
            }
        }

        private static string FormatLowPopulationMessage(int currentPlayers, int secondsRemaining)
        {
            return QuickplayLocalization.Format(QuickplayTextKey.LowPopulationCountdown, currentPlayers, secondsRemaining);
        }

        internal static void UpdateFullScreenMessageTextInPlace(string text)
        {
            FullScreenMessage instance = FullScreenMessage.Instance;
            if (FullScreenMessageTextField == null || instance == null)
            {
                return;
            }

            if (_cachedMessageInstance != instance || _cachedMessageText == null)
            {
                _cachedMessageInstance = instance;
                _cachedMessageText = FullScreenMessageTextField.GetValue(instance) as TMP_Text;
            }

            if (_cachedMessageText != null)
            {
                _cachedMessageText.text = text;
            }
        }

        private static bool IsExitingToMainMenu()
        {
            if (IsExitingToMainMenuField == null)
            {
                return false;
            }

            object value = IsExitingToMainMenuField.GetValue(null);
            return value is bool exiting && exiting;
        }

        private static bool HasPendingSanctions(MainMenu mainMenu)
        {
            if (MainMenuSanctionsQueueField == null || mainMenu == null)
            {
                return false;
            }

            ICollection queue = MainMenuSanctionsQueueField.GetValue(mainMenu) as ICollection;
            return queue != null && queue.Count > 0;
        }

        private static CancellationTokenSource ResetCountdownCts()
        {
            if (_countdownCts != null)
            {
                try
                {
                    _countdownCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                try
                {
                    _countdownCts.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            _countdownCts = new CancellationTokenSource();
            return _countdownCts;
        }

        private static void DisposeCountdownCtsIfCurrent(CancellationTokenSource cts)
        {
            if (ReferenceEquals(_countdownCts, cts))
            {
                _countdownCts = null;
                _ownsCountdownModal = false;
            }

            try
            {
                cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
