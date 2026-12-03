using System;
using System.Collections;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Mirror;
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
            PauseMenuRequeue,
            LobbyClosedCountdown,
            TimedOutCountdown
        }

        private const float SceneReadyTimeoutSeconds = 8.0f;
        private const int CountdownPollIntervalMs = 100;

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
        private static FullScreenMessage _cachedMessageInstance;
        private static TMP_Text _cachedMessageText;

        internal static void Cleanup()
        {
            ClearQuickplaySession("Plugin unloaded");
            _cachedMessageInstance = null;
            _cachedMessageText = null;
        }

        internal static void MarkQuickplaySessionStarted()
        {
            CancelActiveCountdown("New Quickplay session started");
            _isQuickplaySession = true;
            _hasEnteredOnlineGameScene = false;
            _playedActiveCourse = false;
            _pendingDrivingRangeCountdown = false;
            _pendingMainMenuAction = PendingMainMenuAction.None;
        }

        internal static void MarkEnteredOnlineGameScene()
        {
            if (_isQuickplaySession)
            {
                _hasEnteredOnlineGameScene = true;
            }
        }

        internal static void ClearQuickplaySession(string reason)
        {
            CancelActiveCountdown(reason);
            _isQuickplaySession = false;
            _hasEnteredOnlineGameScene = false;
            _playedActiveCourse = false;
            _pendingDrivingRangeCountdown = false;
            _pendingMainMenuAction = PendingMainMenuAction.None;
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

        internal static void OnDisconnectReason(DisconnectReason reason)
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
                return;
            }

            bool isLobbyClosed = reason == DisconnectReason.LobbyClosed;
            bool isTimedOut = reason == DisconnectReason.TimedOut
                && Plugin.AutoRequeueOnTimeout != null
                && Plugin.AutoRequeueOnTimeout.Value;

            if (!isLobbyClosed && !isTimedOut)
            {
                return;
            }

            if (!Plugin.Enabled.Value
                || !Plugin.AutoRequeueAfterMatch.Value
                || !_isQuickplaySession
                || !_hasEnteredOnlineGameScene
                || NetworkServer.active)
            {
                return;
            }

            CancelActiveCountdown(isLobbyClosed ? "Host closed lobby" : "Connection to host timed out");
            _pendingDrivingRangeCountdown = false;
            _playedActiveCourse = false;

            int delay = GetDelaySeconds();
            _pendingMainMenuAction = delay <= 0
                ? PendingMainMenuAction.ImmediateRequeue
                : (isLobbyClosed ? PendingMainMenuAction.LobbyClosedCountdown : PendingMainMenuAction.TimedOutCountdown);

            Plugin.LogDebug($"Quickplay lobby disconnected ({reason}); scheduled {_pendingMainMenuAction} on main menu (delay={delay}s).");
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

            Plugin.LogDebug("Pause Menu 'Find New Match' clicked; exiting to main menu to start Quickplay.");
            CancelActiveCountdown("Pause menu Find New Match");
            _pendingDrivingRangeCountdown = false;
            _playedActiveCourse = false;
            _pendingMainMenuAction = PendingMainMenuAction.PauseMenuRequeue;
            GameManager.ExitToMainMenu(false, false, null);
        }

        internal static void OnClientStopped()
        {
            CancelActiveCountdown("Client stopped");
            _isQuickplaySession = false;
            _hasEnteredOnlineGameScene = false;
            _playedActiveCourse = false;
            _pendingDrivingRangeCountdown = false;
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
                while ((LoadingScreen.IsVisible || LoadingScreen.IsFadingScreenIn || LoadingScreen.IsFadingScreenOut)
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
                    return;
                }

                bool decided = false;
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
                            Plugin.LogDebug("User selected 'Stay in Lobby' on Driving Range auto-requeue prompt.");
                            CancelActiveCountdown("User chose Stay in Lobby");
                            FullScreenMessage.Hide();
                        },
                        true,
                        false,
                        false
                    )
                );

                double countdownEnd = Time.realtimeSinceStartupAsDouble + delaySeconds;
                int lastDisplayedSeconds = delaySeconds;

                while (!decided)
                {
                    ct.ThrowIfCancellationRequested();

                    if (!SingletonBehaviour<DrivingRangeManager>.HasInstance
                        || !NetworkClient.active
                        || NetworkServer.active
                        || !FullScreenMessage.IsDisplayingAnyMessage
                        || FullScreenMessage.IsDisplayingError)
                    {
                        return;
                    }

                    double remaining = countdownEnd - Time.realtimeSinceStartupAsDouble;
                    if (remaining <= 0.0)
                    {
                        break;
                    }

                    int wholeSeconds = Math.Max(1, (int)Math.Ceiling(remaining));
                    if (wholeSeconds != lastDisplayedSeconds)
                    {
                        lastDisplayedSeconds = wholeSeconds;
                        UpdateFullScreenMessageTextInPlace(FormatDrivingRangeMessage(wholeSeconds));
                    }

                    await UniTask.Delay(CountdownPollIntervalMs, true, PlayerLoopTiming.Update, ct);
                }

                if (decided || ct.IsCancellationRequested)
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

                    bool loadingDone = !LoadingScreen.IsVisible && !LoadingScreen.IsFadingScreenIn && !LoadingScreen.IsFadingScreenOut;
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

                bool isManualPauseRequeue = action == PendingMainMenuAction.PauseMenuRequeue;
                if (mainMenu == null
                    || ct.IsCancellationRequested
                    || !Plugin.Enabled.Value
                    || (!isManualPauseRequeue && !Plugin.AutoRequeueAfterMatch.Value))
                {
                    return;
                }

                if (BNetworkManager.IsOfflineOrLoggedOut)
                {
                    Plugin.LogDebug("Skipping auto-requeue on main menu: offline or logged out.");
                    return;
                }

                if (!string.IsNullOrEmpty(BNetworkManager.EosLobbyToConnectToFromMainMenu))
                {
                    Plugin.LogDebug("Skipping auto-requeue on main menu: Steam/EOS preset lobby connect is pending.");
                    return;
                }

                if (HasPendingSanctions(mainMenu))
                {
                    Plugin.LogDebug("Skipping auto-requeue on main menu: player sanction message is pending.");
                    return;
                }

                if (isManualPauseRequeue && FullScreenMessage.IsDisplayingError)
                {
                    Plugin.LogDebug("Skipping Pause Menu requeue on main menu: an error/kick dialog is displayed.");
                    return;
                }

                if (QuickplayController.IsRunning || NetworkClient.active || NetworkServer.active)
                {
                    return;
                }

                if (action == PendingMainMenuAction.ImmediateRequeue || isManualPauseRequeue)
                {
                    Plugin.LogDebug(isManualPauseRequeue
                        ? "Pause Menu 'Find new match' starting Quickplay on main menu."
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
                            Plugin.LogDebug($"User canceled {action} on main menu.");
                            CancelActiveCountdown($"User canceled ({action})");
                            FullScreenMessage.Hide();
                        },
                        true,
                        false,
                        false
                    )
                );

                double countdownEnd = Time.realtimeSinceStartupAsDouble + delaySeconds;
                int lastDisplayedSeconds = delaySeconds;

                while (!decided)
                {
                    ct.ThrowIfCancellationRequested();

                    if (mainMenu == null
                        || QuickplayController.IsRunning
                        || NetworkClient.active
                        || NetworkServer.active
                        || !string.IsNullOrEmpty(BNetworkManager.EosLobbyToConnectToFromMainMenu)
                        || !FullScreenMessage.IsDisplayingAnyMessage
                        || FullScreenMessage.IsDisplayingError)
                    {
                        return;
                    }

                    double remaining = countdownEnd - Time.realtimeSinceStartupAsDouble;
                    if (remaining <= 0.0)
                    {
                        break;
                    }

                    int wholeSeconds = Math.Max(1, (int)Math.Ceiling(remaining));
                    if (wholeSeconds != lastDisplayedSeconds)
                    {
                        lastDisplayedSeconds = wholeSeconds;
                        UpdateFullScreenMessageTextInPlace(FormatMainMenuDisconnectMessage(action, wholeSeconds));
                    }

                    await UniTask.Delay(CountdownPollIntervalMs, true, PlayerLoopTiming.Update, ct);
                }

                if (decided || ct.IsCancellationRequested || mainMenu == null)
                {
                    return;
                }

                if (BNetworkManager.IsOfflineOrLoggedOut
                    || !string.IsNullOrEmpty(BNetworkManager.EosLobbyToConnectToFromMainMenu)
                    || QuickplayController.IsRunning
                    || NetworkClient.active
                    || NetworkServer.active)
                {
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

        private static void UpdateFullScreenMessageTextInPlace(string text)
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
