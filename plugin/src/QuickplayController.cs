using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using Epic.OnlineServices;
using Epic.OnlineServices.Lobby;
using HarmonyLib;
using Mirror;
using PlayEveryWare.EpicOnlineServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Quickplay
{
    internal static class QuickplayController
    {
        private enum MirrorConnectOutcome
        {
            Connected,
            Disconnected,
            Canceled
        }

        private const float JoinLobbyTimeoutSeconds = 10.0f;
        private const float LeaveLobbyTimeoutSeconds = 5.0f;
        private const float SanctionCheckTimeoutSeconds = 6.0f;
        private const float MirrorConnectTimeoutSeconds = 15.0f;
        private const float PreFadeCancelGraceSeconds = 0.5f;
        private const double FailedLobbyCacheDurationSeconds = 30.0;

        private static readonly Regex RichTextTagRegex = new Regex("<[^>]+>", RegexOptions.Compiled);

        private static readonly MethodInfo SetTransportMethod =
            AccessTools.Method(typeof(BNetworkManager), "SetTransport", new[] { typeof(TransportType) });

        private static readonly MethodInfo ClearLobbyMethod =
            AccessTools.Method(typeof(BEosLobby), "Clear");

        private static readonly MethodInfo SetLobbyProcessStatusMethod =
            AccessTools.Method(typeof(BEosLobby), "SetProcessStatus", new[] { typeof(BEosLobby.OngoingProcessStatus) });

        private static readonly Dictionary<string, double> RecentlyFailedLobbies =
            new Dictionary<string, double>(StringComparer.Ordinal);

        private static readonly Dictionary<string, double> RecentlyLeftLobbies =
            new Dictionary<string, double>(StringComparer.Ordinal);

        private static CancellationTokenSource _activeCts;
        private static bool _isRunning;
        private static bool _awaitingMirrorConnect;
        private static bool _mirrorDisconnectedSignal;
        private static bool _mirrorSceneLoadedSignal;
        private static bool _mirrorHooksAttached;
        private static Transport _hookedTransport;

        internal static bool IsRunning => _isRunning;

        internal static void Cleanup()
        {
            CancelActiveSession("Plugin unloaded");
            RecentlyFailedLobbies.Clear();
            RecentlyLeftLobbies.Clear();
        }

        internal static void RecordRecentlyLeftLobby(string lobbyId)
        {
            if (string.IsNullOrEmpty(lobbyId))
            {
                return;
            }

            int cooldownSeconds = Plugin.RecentlyLeftCooldownSeconds != null
                ? Mathf.Clamp(Plugin.RecentlyLeftCooldownSeconds.Value, 0, 600)
                : 120;

            if (cooldownSeconds <= 0)
            {
                return;
            }

            if (RecentlyLeftLobbies.Count > 32)
            {
                PruneExpiredCache(RecentlyLeftLobbies);
            }

            RecentlyLeftLobbies[lobbyId] = Time.realtimeSinceStartupAsDouble + cooldownSeconds;
            Plugin.LogDebug($"Recorded recently left lobby {lobbyId} (deprioritized for {cooldownSeconds}s).");
        }

        internal static void StartQuickplay(MainMenu mainMenu)
        {
            if (mainMenu == null || (Plugin.Enabled != null && !Plugin.Enabled.Value))
            {
                return;
            }

            if (_isRunning)
            {
                Plugin.LogDebug("Quickplay is already in progress; ignoring duplicate click.");
                return;
            }

            QuickplayAutoRequeue.CancelActiveCountdown("Quickplay started");

            if (NetworkClient.active || NetworkServer.active)
            {
                Plugin.Log.LogWarning("Cannot start Quickplay while a network session is already active.");
                return;
            }

            if (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
            {
                Plugin.Log.LogWarning($"Cannot start Quickplay while EOS lobby process '{BEosLobbyManager.CurrentLobby.ProcessStatus}' is ongoing.");
                return;
            }

            if (BNetworkManager.singleton == null)
            {
                Plugin.Log.LogWarning("BNetworkManager.singleton is null; cannot start Quickplay.");
                return;
            }

            if (BNetworkManager.IsOfflineOrLoggedOut)
            {
                ShowOfflinePrompt(mainMenu);
                return;
            }

            RunQuickplayAsync(mainMenu).Forget();
        }

        internal static void CancelActiveSession(string reason)
        {
            // When Mirror succeeds and unloads MainMenu to load the course/Driving Range scene,
            // MainMenu.OnDestroy fires before SceneManager.sceneLoaded; do not cancel the successful handoff.
            if (_awaitingMirrorConnect
                && string.Equals(reason, "MainMenu destroyed", StringComparison.Ordinal)
                && (BNetworkManager.IsChangingScene || NetworkClient.isConnected))
            {
                Plugin.LogDebug("Ignoring MainMenu destroyed during successful Mirror scene transition.");
                return;
            }

            if (_activeCts != null)
            {
                Plugin.LogDebug($"Canceling active Quickplay session ({reason}).");
                try
                {
                    _activeCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            RemoveMirrorConnectHooks();
        }

        private static void ShowOfflinePrompt(MainMenu mainMenu)
        {
            FullScreenMessage.Show(
                new FullScreenMessage.MessageOptions(Localization.UI.INITIALIZATION_Message_CannotJoinWhenOffline, null, false),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.INITIALIZATION_Button_Connect,
                    () => MainMenu.RetryConnecting(() => StartQuickplay(mainMenu)),
                    false,
                    true,
                    false
                ),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.MISC_Cancel,
                    FullScreenMessage.Hide,
                    true,
                    false,
                    false
                )
            );
        }

        private static async UniTaskVoid RunQuickplayAsync(MainMenu mainMenu)
        {
            _isRunning = true;
            _activeCts = new CancellationTokenSource();
            CancellationToken ct = _activeCts.Token;

            bool handedOffToMirror = false;

            try
            {
                PruneExpiredCache(RecentlyFailedLobbies);
                PruneExpiredCache(RecentlyLeftLobbies);

                ShowProgressMessage(QuickplayLocalization.Get(QuickplayTextKey.Searching), ct);

                HashSet<string> failedIds = new HashSet<string>(RecentlyFailedLobbies.Keys, StringComparer.Ordinal);
                HashSet<string> recentlyLeftIds = RecentlyLeftLobbies.Count > 0 && Plugin.RecentlyLeftCooldownSeconds.Value > 0
                    ? new HashSet<string>(RecentlyLeftLobbies.Keys, StringComparer.Ordinal)
                    : null;

                Action<string> updateStatus = status => ShowProgressMessage(status, ct);
                QuickplaySearchResult searchResult = await QuickplayLobbySearcher.SearchAndRankAsync(
                    failedIds,
                    recentlyLeftIds,
                    updateStatus,
                    ct,
                    allowInMemoryFailureCacheRetry: true
                );

                if (searchResult.UsedFailureCacheFallback)
                {
                    RecentlyFailedLobbies.Clear();
                }

                List<QuickplayCandidate> candidates = searchResult.Candidates;

                if (ct.IsCancellationRequested || mainMenu == null)
                {
                    return;
                }

                if (candidates.Count == 0)
                {
                    string noLobbiesMsg = searchResult.FilteredOutByConfigCount > 0
                        ? QuickplayLocalization.Format(QuickplayTextKey.NoLobbiesMatchedFilters, searchResult.FilteredOutByConfigCount)
                        : QuickplayLocalization.Get(QuickplayTextKey.NoLobbiesFound);
                    ShowNoLobbiesFoundModal(mainMenu, noLobbiesMsg);
                    return;
                }

                int maxAttempts = Mathf.Clamp(Plugin.MaxFallbackAttempts.Value, 1, 5);
                int attempts = Math.Min(maxAttempts, candidates.Count);

                ProductUserId localUserId = EOSManager.Instance != null
                    ? EOSManager.Instance.GetProductUserId()
                    : null;

                for (int i = 0; i < attempts; i++)
                {
                    ct.ThrowIfCancellationRequested();

                    // If a previous EOS join/leave is still settling (e.g., after a JoinLobby timeout), wait briefly
                    // before firing another EOS request; abort fallback if EOS stays stuck in an ongoing process.
                    if (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
                    {
                        double settleStart = Time.realtimeSinceStartupAsDouble;
                        while (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None
                            && Time.realtimeSinceStartupAsDouble - settleStart < 3.0)
                        {
                            ct.ThrowIfCancellationRequested();
                            await UniTask.Delay(50, true, PlayerLoopTiming.Update, ct);
                        }

                        if (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
                        {
                            Plugin.Log.LogWarning($"Aborting Quickplay fallback: EOS lobby process '{BEosLobbyManager.CurrentLobby.ProcessStatus}' did not finish.");
                            break;
                        }
                    }

                    // Ensure any stale EOS lobby from a prior disconnect or failed attempt is cleanly exited before joining.
                    if (BEosLobbyManager.CurrentLobby.IsValid())
                    {
                        Plugin.Log.LogWarning($"Clearing stale EOS lobby {BEosLobbyManager.CurrentLobby.Id} before joining Quickplay candidate {i + 1}/{attempts}.");
                        await SafeLeaveCurrentEosLobbyAsync();
                        if (ct.IsCancellationRequested || mainMenu == null)
                        {
                            return;
                        }

                        if (BEosLobbyManager.CurrentLobby.IsValid()
                            || BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
                        {
                            Plugin.Log.LogWarning("Could not leave stale EOS lobby cleanly; aborting remaining Quickplay attempts.");
                            break;
                        }
                    }

                    QuickplayCandidate candidate = candidates[i];
                    double joiningStatusShownAt = Time.realtimeSinceStartupAsDouble;
                    ShowProgressMessage(FormatJoiningStatus(candidate, i + 1, attempts), ct);

                    string searchOwnerStr = candidate.Lobby.OwnerId != null && candidate.Lobby.OwnerId.IsValid()
                        ? candidate.Lobby.OwnerId.ToString()
                        : "invalid";
                    Plugin.LogDebug($"Attempting candidate {i + 1}/{attempts}: \"{candidate.Name}\" ({candidate.Lobby.Id}), owner={searchOwnerStr}, ping={candidate.EstimatedPingMs}ms({candidate.PingSource}), players={candidate.CurrentPlayers}/{candidate.MaxPlayers}, active={candidate.IsActiveMatch}");

                    (Result joinResult, BEosLobbyManager.JoinFailureReason failureReason) =
                        await JoinEosLobbyAsync(candidate.Lobby.Id, ct);

                    if (ct.IsCancellationRequested || mainMenu == null)
                    {
                        await SafeLeaveCurrentEosLobbyAsync();
                        return;
                    }

                    if (joinResult != Result.Success)
                    {
                        Plugin.LogDebug($"Candidate {candidate.Lobby.Id} EOS join failed: result={joinResult}, reason={failureReason}.");
                        RecordFailedLobby(candidate.Lobby.Id);
                        continue;
                    }

                    // Guard against EOS reporting an invalid owner or the local player as owner after joining someone else's lobby.
                    // Handing our own PUID to Mirror causes an immediate KCP loopback failure and traps BEosLobbyManager.LeaveLobby
                    // in a LobbyNotOwner DestroyLobby loop.
                    ProductUserId joinedOwner = BEosLobbyManager.CurrentLobby.OwnerId;
                    if (joinedOwner == null || !joinedOwner.IsValid() || (localUserId != null && joinedOwner == localUserId))
                    {
                        string joinedOwnerStr = joinedOwner != null && joinedOwner.IsValid() ? joinedOwner.ToString() : "invalid";
                        Plugin.Log.LogWarning($"Candidate {candidate.Lobby.Id} reported invalid/local lobby owner after join (joinedOwner={joinedOwnerStr}, searchOwner={searchOwnerStr}); leaving lobby and trying next candidate.");
                        RecordFailedLobby(candidate.Lobby.Id);
                        await SafeLeaveCurrentEosLobbyAsync();
                        continue;
                    }

                    // Verify fresh attributes after joining (password or visibility may have changed mid-flight).
                    string rejectReason;
                    if (!QuickplayLobbyScorer.IsFreshJoinedLobbyStillValid(BEosLobbyManager.CurrentLobby, out rejectReason))
                    {
                        Plugin.LogDebug($"Candidate {candidate.Lobby.Id} rejected after EOS join: {rejectReason}.");
                        RecordFailedLobby(candidate.Lobby.Id);
                        await SafeLeaveCurrentEosLobbyAsync();
                        continue;
                    }

                    // Check host multiplayer sanctions (mirroring BNetworkManager.ConnectToServer).
                    bool hostSanctioned = await CheckHostSanctionAsync(joinedOwner, ct);
                    if (ct.IsCancellationRequested || mainMenu == null)
                    {
                        await SafeLeaveCurrentEosLobbyAsync();
                        return;
                    }

                    if (hostSanctioned)
                    {
                        Plugin.LogDebug($"Candidate {candidate.Lobby.Id} host is sanctioned; recording code and falling back.");
                        string joinCode = QuickplayLobbyScorer.GetStringAttribute(BEosLobbyManager.CurrentLobby, "JOIN_CODE", null);
                        if (QuickplayLobbySearcher.IsValidJoinCodeForQuery(joinCode))
                        {
                            LobbyBrowser.AddSanctionedLobbyCode(joinCode);
                        }

                        RecordFailedLobby(candidate.Lobby.Id);
                        await SafeLeaveCurrentEosLobbyAsync();
                        continue;
                    }

                    // Keep the matched-lobby info modal visible and cancelable (Esc / B / Cancel) for at least
                    // PreFadeCancelGraceSeconds before LoadingScreen fades in and locks input (0 ms extra delay if
                    // EOS join + sanction check already took >= 0.5s).
                    double remainingCancelGrace = PreFadeCancelGraceSeconds - (Time.realtimeSinceStartupAsDouble - joiningStatusShownAt);
                    if (remainingCancelGrace > 0.01)
                    {
                        Plugin.LogDebug($"Holding {remainingCancelGrace:F2}s pre-fade cancel grace before loading screen fade-in.");
                        await UniTask.WaitForSeconds((float)remainingCancelGrace, true, PlayerLoopTiming.Update, ct, false);
                        if (ct.IsCancellationRequested || mainMenu == null)
                        {
                            await SafeLeaveCurrentEosLobbyAsync();
                            return;
                        }
                    }

                    // EOS lobby joined and verified clean -> hand off directly to Mirror over EosKcpTransport
                    // and await connect outcome so pre-scene Mirror disconnects can auto-fallback to the next candidate.
                    MirrorConnectOutcome mirrorOutcome = await HandOffToMirrorClientAsync(ct);
                    if (mirrorOutcome == MirrorConnectOutcome.Connected)
                    {
                        handedOffToMirror = true;
                        return;
                    }

                    if (mirrorOutcome == MirrorConnectOutcome.Canceled || ct.IsCancellationRequested || mainMenu == null)
                    {
                        return;
                    }

                    // Mirror disconnected before loading into the host's scene (e.g., lobby filled during fade-in).
                    RecordFailedLobby(candidate.Lobby.Id);
                    if (i + 1 < attempts)
                    {
                        Plugin.LogDebug($"Mirror connect failed for {candidate.Lobby.Id}; falling back to candidate {i + 2}/{attempts}.");
                        // Yield one frame so any deferred auth-rejection error modal from candidate i finishes displaying
                        // before we clear it and show candidate i+1's joining progress.
                        await UniTask.Yield(PlayerLoopTiming.Update, ct);
                        FullScreenMessage.Hide();
                        continue;
                    }

                    // Last candidate failed during Mirror connect; preserve any specific auth rejection error if shown,
                    // otherwise present our 4-button modal with Retry.
                    if (FullScreenMessage.IsDisplayingError)
                    {
                        return;
                    }

                    ShowNoLobbiesFoundModal(mainMenu, QuickplayLocalization.Get(QuickplayTextKey.CouldNotJoin));
                    return;
                }

                // All K candidates failed EOS join or checks.
                ShowNoLobbiesFoundModal(mainMenu, QuickplayLocalization.Get(QuickplayTextKey.CouldNotJoin));
            }
            catch (OperationCanceledException)
            {
                if (!FullScreenMessage.IsDisplayingError)
                {
                    FullScreenMessage.Hide();
                }

                await SafeLeaveCurrentEosLobbyAsync();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Unexpected error during Quickplay: " + ex);
                await SafeLeaveCurrentEosLobbyAsync();
                if (mainMenu != null)
                {
                    ShowNoLobbiesFoundModal(mainMenu, QuickplayLocalization.Get(QuickplayTextKey.SearchError));
                }
            }
            finally
            {
                if (!handedOffToMirror)
                {
                    InputManager.DisableMode(InputMode.ForceDisabled);
                }

                if (_activeCts != null)
                {
                    _activeCts.Dispose();
                    _activeCts = null;
                }

                _isRunning = false;
            }
        }

        private static void ShowProgressMessage(string message, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            FullScreenMessage.Show(
                new FullScreenMessage.MessageOptions(message, QuickplayLocalization.Get(QuickplayTextKey.Quickplay), false),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.MISC_Cancel,
                    () =>
                    {
                        CancelActiveSession("Canceled by user");
                        FullScreenMessage.Hide();
                        if (NetworkClient.active && BNetworkManager.singleton != null)
                        {
                            BNetworkManager.singleton.StopClient();
                        }
                    },
                    true,
                    false,
                    false
                )
            );
        }

        private static void ShowNoLobbiesFoundModal(MainMenu mainMenu, string message)
        {
            // Verified against ui_assets_all (Full-screen message.prefab): FullScreenMessage.buttons.Length == 4.
            FullScreenMessage.Show(
                new FullScreenMessage.MessageOptions(message, QuickplayLocalization.Get(QuickplayTextKey.Quickplay), false),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.MISC_Retry,
                    () =>
                    {
                        FullScreenMessage.Hide();
                        StartQuickplay(mainMenu);
                    },
                    false,
                    true,
                    false
                ),
                new FullScreenMessage.ButtonEntry(
                    QuickplayLocalization.Get(QuickplayTextKey.BrowseLobbies),
                    () =>
                    {
                        FullScreenMessage.Hide();
                        if (mainMenu != null)
                        {
                            mainMenu.OpenLobbyBrowser();
                        }
                    },
                    false,
                    false,
                    false
                ),
                new FullScreenMessage.ButtonEntry(
                    QuickplayLocalization.Get(QuickplayTextKey.HostGame),
                    () =>
                    {
                        FullScreenMessage.Hide();
                        LobbyInitializationMenu initMenu = MainMenuQuickplayUI.GetLobbyInitializationMenu(mainMenu);
                        if (initMenu != null)
                        {
                            initMenu.OpenMenu();
                        }
                    },
                    false,
                    false,
                    false
                ),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.MISC_Cancel,
                    FullScreenMessage.Hide,
                    true,
                    false,
                    false
                )
            );
        }

        private static async UniTask<(Result, BEosLobbyManager.JoinFailureReason)> JoinEosLobbyAsync(
            string lobbyId,
            CancellationToken cancellationToken)
        {
            bool abandoned = false;
            UniTaskCompletionSource<(Result, BEosLobbyManager.JoinFailureReason)> tcs =
                new UniTaskCompletionSource<(Result, BEosLobbyManager.JoinFailureReason)>();

            BEosLobbyManager.JoinLobby(lobbyId, GameManager.IsCrossplayAllowedBySystem, (result, reason) =>
            {
                if (abandoned)
                {
                    if (result == Result.Success)
                    {
                        Plugin.Log.LogWarning($"Abandoned EOS JoinLobby({lobbyId}) completed late with Success; leaving orphan lobby.");
                        SafeLeaveCurrentEosLobbyAsync().Forget();
                    }

                    return;
                }

                tcs.TrySetResult((result, reason));
            });

            UniTask timeoutTask = UniTask.WaitForSeconds(JoinLobbyTimeoutSeconds, true, PlayerLoopTiming.Update, cancellationToken, false);
            bool hasResult = false;
            (Result, BEosLobbyManager.JoinFailureReason) outcome = (Result.UnexpectedError, BEosLobbyManager.JoinFailureReason.None);

            try
            {
                (hasResult, outcome) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            }
            catch (OperationCanceledException)
            {
                // Wait briefly if EOS join is still settling so we can leave cleanly, then rethrow cancellation.
                if (BEosLobbyManager.CurrentLobby.ProcessStatus == BEosLobby.OngoingProcessStatus.BeingJoined)
                {
                    UniTask cancelSettleTimeout = UniTask.WaitForSeconds(3.0f, true, PlayerLoopTiming.Update, CancellationToken.None, false);
                    var (settled, _) = await UniTask.WhenAny(tcs.Task, cancelSettleTimeout);
                    if (!settled)
                    {
                        abandoned = true;
                    }
                }
                else
                {
                    abandoned = true;
                }

                throw;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                abandoned = !hasResult;
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!hasResult)
            {
                abandoned = true;
                Plugin.Log.LogWarning($"EOS JoinLobby({lobbyId}) timed out after {JoinLobbyTimeoutSeconds:F1}s.");
                return (Result.TimedOut, BEosLobbyManager.JoinFailureReason.EosResult);
            }

            return outcome;
        }

        private static async UniTask<bool> CheckHostSanctionAsync(ProductUserId hostId, CancellationToken cancellationToken)
        {
            if (hostId == null || !hostId.IsValid())
            {
                return false;
            }

            // Wrap CheckHasMultiplayerSanction so any late fault after timeout/cancel is caught inside the single
            // UniTask continuation registered by UniTask.WhenAny (UniTask<T> cannot be awaited/Forgotten twice).
            UniTask<bool> sanctionTask = CheckHostSanctionSafeAsync(hostId);
            UniTask timeoutTask = UniTask.WaitForSeconds(SanctionCheckTimeoutSeconds, true, PlayerLoopTiming.Update, cancellationToken, false);

            var (hasResultLeft, isSanctioned) = await UniTask.WhenAny(sanctionTask, timeoutTask);
            if (!hasResultLeft)
            {
                Plugin.Log.LogWarning("Host sanction check timed out; proceeding cautiously.");
                return false;
            }

            return isSanctioned;
        }

        private static async UniTask<bool> CheckHostSanctionSafeAsync(ProductUserId hostId)
        {
            try
            {
                return await BClientAuthenticator.CheckHasMultiplayerSanction(hostId);
            }
            catch (Exception ex)
            {
                Plugin.LogDebug("Host sanction check faulted: " + ex.Message);
                return false;
            }
        }

        private static async UniTask SafeLeaveCurrentEosLobbyAsync()
        {
            try
            {
                if (!BEosLobbyManager.CurrentLobby.IsValid())
                {
                    return;
                }

                // Wait briefly if a join/leave is still finalizing.
                double waitStart = Time.realtimeSinceStartupAsDouble;
                while (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None
                    && Time.realtimeSinceStartupAsDouble - waitStart < 3.0)
                {
                    await UniTask.Delay(50, true, PlayerLoopTiming.Update);
                }

                if (!BEosLobbyManager.CurrentLobby.IsValid()
                    || BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
                {
                    return;
                }

                string targetLobbyId = BEosLobbyManager.CurrentLobby.Id;
                ProductUserId localUserId = EOSManager.Instance != null
                    ? EOSManager.Instance.GetProductUserId()
                    : null;

                // If we are not hosting a server, never let BEosLobbyManager.LeaveLobby redirect into DestroyLobby
                // when CurrentLobby.OwnerId erroneously equals the local user (EOS rejects DestroyLobby with
                // LobbyNotOwner and leaves CurrentLobby permanently stuck).
                bool erroneouslyMarkedAsOwner = !NetworkServer.active
                    && localUserId != null
                    && localUserId.IsValid()
                    && BEosLobbyManager.CurrentLobby.IsOwner(localUserId);

                if (!erroneouslyMarkedAsOwner)
                {
                    UniTaskCompletionSource<Result> leaveTcs = new UniTaskCompletionSource<Result>();
                    BEosLobbyManager.LeaveLobby(result => leaveTcs.TrySetResult(result));

                    UniTask timeoutTask = UniTask.WaitForSeconds(LeaveLobbyTimeoutSeconds, true, PlayerLoopTiming.Update, CancellationToken.None, false);
                    var (completed, leaveResult) = await UniTask.WhenAny(leaveTcs.Task, timeoutTask);

                    if (!BEosLobbyManager.CurrentLobby.IsValid()
                        || !string.Equals(BEosLobbyManager.CurrentLobby.Id, targetLobbyId, StringComparison.Ordinal))
                    {
                        return;
                    }

                    Plugin.Log.LogWarning($"BEosLobbyManager.LeaveLobby {(completed ? "returned " + leaveResult : "timed out")} with CurrentLobby still valid ({targetLobbyId}); attempting direct EOS LeaveLobby.");
                }
                else
                {
                    Plugin.Log.LogWarning($"CurrentLobby ({targetLobbyId}) marks local user as owner while not hosting; invoking direct EOS LeaveLobby to avoid LobbyNotOwner lock.");
                }

                await ForceDirectEosLeaveLobbyAsync(targetLobbyId, localUserId);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Unexpected error while leaving current EOS lobby: " + ex);
            }
        }

        private static async UniTask ForceDirectEosLeaveLobbyAsync(string lobbyId, ProductUserId localUserId)
        {
            if (string.IsNullOrEmpty(lobbyId))
            {
                return;
            }

            LobbyInterface lobbyInterface = EOSManager.Instance != null
                ? EOSManager.Instance.GetEOSLobbyInterface()
                : null;

            if (lobbyInterface == null || localUserId == null || !localUserId.IsValid())
            {
                ClearCurrentLobbyState(lobbyId);
                return;
            }

            SetCurrentLobbyProcessStatus(BEosLobby.OngoingProcessStatus.BeingLeft, lobbyId);

            UniTaskCompletionSource<Result> directTcs = new UniTaskCompletionSource<Result>();
            LeaveLobbyOptions options = new LeaveLobbyOptions
            {
                LobbyId = lobbyId,
                LocalUserId = localUserId
            };

            lobbyInterface.LeaveLobby(ref options, null, (ref LeaveLobbyCallbackInfo info) =>
            {
                directTcs.TrySetResult(info.ResultCode);
            });

            UniTask timeoutTask = UniTask.WaitForSeconds(LeaveLobbyTimeoutSeconds, true, PlayerLoopTiming.Update, CancellationToken.None, false);
            var (done, directResult) = await UniTask.WhenAny(directTcs.Task, timeoutTask);

            if (done && (directResult == Result.Success || directResult == Result.NotFound || directResult == Result.InvalidParameters))
            {
                Plugin.LogDebug($"Direct EOS LeaveLobby({lobbyId}) completed with {directResult}; cleared CurrentLobby.");
                ClearCurrentLobbyState(lobbyId);
            }
            else
            {
                // Do not unconditionally wipe CurrentLobby when native EOS LeaveLobby timed out or failed transiently:
                // only reset ProcessStatus if CurrentLobby still refers to this lobby so a later leave can retry cleanly.
                SetCurrentLobbyProcessStatus(BEosLobby.OngoingProcessStatus.None, lobbyId);
                Plugin.Log.LogWarning($"Direct EOS LeaveLobby({lobbyId}) did not complete cleanly (done={done}, result={directResult}); leaving CurrentLobby state intact to avoid EOS membership desync.");
            }
        }

        private static void ClearCurrentLobbyState(string expectedLobbyId)
        {
            if (BEosLobbyManager.CurrentLobby == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(expectedLobbyId)
                && !string.Equals(BEosLobbyManager.CurrentLobby.Id, expectedLobbyId, StringComparison.Ordinal))
            {
                return;
            }

            SetCurrentLobbyProcessStatus(BEosLobby.OngoingProcessStatus.None, expectedLobbyId);
            if (ClearLobbyMethod != null)
            {
                ClearLobbyMethod.Invoke(BEosLobbyManager.CurrentLobby, null);
            }
        }

        private static void SetCurrentLobbyProcessStatus(BEosLobby.OngoingProcessStatus status, string expectedLobbyId)
        {
            if (SetLobbyProcessStatusMethod == null || BEosLobbyManager.CurrentLobby == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(expectedLobbyId)
                && !string.Equals(BEosLobbyManager.CurrentLobby.Id, expectedLobbyId, StringComparison.Ordinal))
            {
                return;
            }

            SetLobbyProcessStatusMethod.Invoke(BEosLobbyManager.CurrentLobby, new object[] { status });
        }

        private static string FormatJoiningStatus(QuickplayCandidate candidate, int attemptNumber, int totalAttempts)
        {
            string safeName = SanitizeLobbyNameForDisplay(candidate.Name);
            string headline = attemptNumber > 1 && totalAttempts > 1
                ? QuickplayLocalization.Format(QuickplayTextKey.JoiningAttempt, safeName, attemptNumber, totalAttempts)
                : QuickplayLocalization.Format(QuickplayTextKey.Joining, safeName);

            List<string> metaParts = new List<string>(4);
            metaParts.Add(QuickplayLocalization.Format(
                QuickplayTextKey.PlayersCount,
                candidate.CurrentPlayers,
                candidate.MaxPlayers
            ));

            if (candidate.EstimatedPingMs >= 0)
            {
                metaParts.Add($"{candidate.EstimatedPingMs} ms");
            }

            string rulesTag = candidate.IsProGolf
                ? QuickplayLocalization.Get(QuickplayTextKey.RulesProGolf)
                : (candidate.IsCustomOrDevConsole
                    ? QuickplayLocalization.Get(QuickplayTextKey.RulesCustom)
                    : QuickplayLocalization.Get(QuickplayTextKey.RulesClassic));
            metaParts.Add(rulesTag);

            if (candidate.IsActiveMatch && candidate.CourseProgress > 0 && candidate.CourseLength > 0)
            {
                metaParts.Add(QuickplayLocalization.Format(
                    QuickplayTextKey.HoleProgress,
                    candidate.CourseProgress,
                    candidate.CourseLength
                ));
            }
            else if (!candidate.IsActiveMatch)
            {
                metaParts.Add(QuickplayLocalization.Get(QuickplayTextKey.DrivingRange));
            }

            const string separator = "  <color=#B0A594>|</color>  ";
            string detailsLine = string.Join(separator, metaParts);
            return $"{headline}\n<size=82%><color=#5C5549>{detailsLine}</color></size>";
        }

        private static string SanitizeLobbyNameForDisplay(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return "-";
            }

            // Strip closed TMP rich-text tags (<...>), control characters, and Unicode format/bidi overrides,
            // while preserving literal unclosed '<' characters (e.g. "<3 golf", "Ping < 60") safely neutralized for TMP.
            string withoutTags = RichTextTagRegex.Replace(rawName, string.Empty);
            StringBuilder sb = new StringBuilder(withoutTags.Length);
            for (int i = 0; i < withoutTags.Length; i++)
            {
                char ch = withoutTags[i];
                if (char.IsControl(ch) || CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.Format)
                {
                    continue;
                }

                sb.Append(ch);
                if (ch == '<')
                {
                    sb.Append('\u200B');
                }
            }

            string cleaned = sb.ToString().Trim();
            if (string.IsNullOrEmpty(cleaned))
            {
                return "-";
            }

            const int maxLength = 34;
            if (cleaned.Length > maxLength)
            {
                return cleaned.Substring(0, maxLength - 1).TrimEnd() + "…";
            }

            return cleaned;
        }

        private static async UniTask<MirrorConnectOutcome> HandOffToMirrorClientAsync(CancellationToken cancellationToken)
        {
            BNetworkManager nm = BNetworkManager.singleton;
            if (nm == null || !BEosLobbyManager.CurrentLobby.IsValid())
            {
                return MirrorConnectOutcome.Disconnected;
            }

            ProductUserId hostId = BEosLobbyManager.CurrentLobby.OwnerId;
            if (hostId == null || !hostId.IsValid())
            {
                await SafeLeaveCurrentEosLobbyAsync();
                return MirrorConnectOutcome.Disconnected;
            }

            if (SetTransportMethod == null)
            {
                Plugin.Log.LogError("Could not reflect BNetworkManager.SetTransport(TransportType); aborting Quickplay Mirror handoff.");
                await SafeLeaveCurrentEosLobbyAsync();
                return MirrorConnectOutcome.Canceled;
            }

            PlayerGolfer.JoinAsSpectator = false;
            SetTransportMethod.Invoke(nm, new object[] { TransportType.Eos });

            BClientAuthenticator auth = nm.authenticator as BClientAuthenticator;
            if (auth != null)
            {
                auth.eosPrivateLobbyCode = -1;
            }

            try
            {
                InputManager.EnableMode(InputMode.ForceDisabled);
                LoadingScreen.Show(Time.timeScale <= 0.25f);
                while (LoadingScreen.IsFadingScreenIn)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    await UniTask.Yield(PlayerLoopTiming.Update);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Exception while fading in loading screen for Quickplay: " + ex);
            }
            finally
            {
                InputManager.DisableMode(InputMode.ForceDisabled);
            }

            if (cancellationToken.IsCancellationRequested || BNetworkManager.singleton == null)
            {
                LoadingScreen.Hide(false);
                await SafeLeaveCurrentEosLobbyAsync();
                return MirrorConnectOutcome.Canceled;
            }

            _awaitingMirrorConnect = true;
            _mirrorDisconnectedSignal = false;
            _mirrorSceneLoadedSignal = false;
            bool sawUserAuthCancel = false;

            nm.networkAddress = hostId.ToString();
            QuickplayAutoRequeue.MarkQuickplaySessionStarted();
            AttachMirrorConnectHooks();
            nm.StartClient();

            Plugin.LogDebug($"Handed off Quickplay connection to Mirror client for host {hostId}.");

            try
            {
                double startTime = Time.realtimeSinceStartupAsDouble;
                while (true)
                {
                    if (auth != null && auth.IsClientCancelingAuthentication)
                    {
                        sawUserAuthCancel = true;
                    }

                    if (_mirrorSceneLoadedSignal || BNetworkManager.IsChangingScene)
                    {
                        QuickplayAutoRequeue.MarkEnteredOnlineGameScene();
                        if (!FullScreenMessage.SuppressClearOnNonOfflineSceneLoad)
                        {
                            FullScreenMessage.Hide();
                        }

                        return MirrorConnectOutcome.Connected;
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        if (NetworkClient.active && BNetworkManager.singleton != null)
                        {
                            BNetworkManager.singleton.StopClient();
                        }

                        LoadingScreen.Hide(false);
                        QuickplayAutoRequeue.ClearQuickplaySession("Canceled during Mirror connect");
                        await SafeLeaveCurrentEosLobbyAsync();
                        return MirrorConnectOutcome.Canceled;
                    }

                    if (_mirrorDisconnectedSignal || !NetworkClient.active)
                    {
                        break;
                    }

                    if (Time.realtimeSinceStartupAsDouble - startTime >= MirrorConnectTimeoutSeconds)
                    {
                        Plugin.Log.LogWarning($"Mirror connect to host {hostId} timed out after {MirrorConnectTimeoutSeconds:F1}s.");
                        if (NetworkClient.active && BNetworkManager.singleton != null)
                        {
                            BNetworkManager.singleton.StopClient();
                        }

                        break;
                    }

                    await UniTask.Yield(PlayerLoopTiming.Update);
                }
            }
            finally
            {
                _awaitingMirrorConnect = false;
                RemoveMirrorConnectHooks();
            }

            InputManager.DisableMode(InputMode.ForceDisabled);
            LoadingScreen.Hide(false);
            QuickplayAutoRequeue.ClearQuickplaySession("Mirror client disconnected during connect");

            bool userCanceledAuth = sawUserAuthCancel || (auth != null && auth.IsClientCancelingAuthentication);
            await SafeLeaveCurrentEosLobbyAsync();

            if (userCanceledAuth || cancellationToken.IsCancellationRequested)
            {
                FullScreenMessage.Hide();
                return MirrorConnectOutcome.Canceled;
            }

            return MirrorConnectOutcome.Disconnected;
        }

        private static void AttachMirrorConnectHooks()
        {
            if (_mirrorHooksAttached || BNetworkManager.singleton == null)
            {
                return;
            }

            _mirrorHooksAttached = true;
            SceneManager.sceneLoaded += OnMirrorSceneLoaded;
            Transport transport = BNetworkManager.singleton.transport;
            if (transport != null)
            {
                _hookedTransport = transport;
                transport.OnClientDisconnected = (Action)Delegate.Combine(transport.OnClientDisconnected, new Action(OnMirrorClientDisconnectedDuringConnect));
            }
        }

        private static void RemoveMirrorConnectHooks()
        {
            if (!_mirrorHooksAttached)
            {
                return;
            }

            _mirrorHooksAttached = false;
            SceneManager.sceneLoaded -= OnMirrorSceneLoaded;

            Transport transport = _hookedTransport != null
                ? _hookedTransport
                : (BNetworkManager.singleton != null ? BNetworkManager.singleton.transport : null);
            _hookedTransport = null;

            if (transport != null)
            {
                transport.OnClientDisconnected = (Action)Delegate.Remove(transport.OnClientDisconnected, new Action(OnMirrorClientDisconnectedDuringConnect));
            }
        }

        private static void OnMirrorSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _mirrorSceneLoadedSignal = true;
            RemoveMirrorConnectHooks();
            QuickplayAutoRequeue.MarkEnteredOnlineGameScene();
            if (!FullScreenMessage.SuppressClearOnNonOfflineSceneLoad)
            {
                FullScreenMessage.Hide();
            }
        }

        private static void OnMirrorClientDisconnectedDuringConnect()
        {
            _mirrorDisconnectedSignal = true;
        }

        private static void RecordFailedLobby(string lobbyId)
        {
            if (!string.IsNullOrEmpty(lobbyId))
            {
                RecentlyFailedLobbies[lobbyId] = Time.realtimeSinceStartupAsDouble + FailedLobbyCacheDurationSeconds;
            }
        }

        private static void PruneExpiredCache(Dictionary<string, double> cache)
        {
            if (cache.Count == 0)
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            List<string> expired = null;
            foreach (KeyValuePair<string, double> kvp in cache)
            {
                if (now >= kvp.Value)
                {
                    if (expired == null)
                    {
                        expired = new List<string>();
                    }

                    expired.Add(kvp.Key);
                }
            }

            if (expired != null)
            {
                for (int i = 0; i < expired.Count; i++)
                {
                    cache.Remove(expired[i]);
                }
            }
        }
    }
}
