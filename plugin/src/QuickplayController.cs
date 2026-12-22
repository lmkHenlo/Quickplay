using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using Epic.OnlineServices;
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

        private readonly struct CandidateBatchOutcome
        {
            internal readonly bool HandedOffToMirror;
            internal readonly bool CanceledOrAborted;
            internal readonly bool PreservedErrorModal;
            internal readonly int AttemptsUsed;

            internal CandidateBatchOutcome(bool handedOffToMirror, bool canceledOrAborted, bool preservedErrorModal, int attemptsUsed)
            {
                HandedOffToMirror = handedOffToMirror;
                CanceledOrAborted = canceledOrAborted;
                PreservedErrorModal = preservedErrorModal;
                AttemptsUsed = attemptsUsed;
            }
        }

        private const float SanctionCheckTimeoutSeconds = 6.0f;
        private const float MirrorConnectTimeoutSeconds = 15.0f;
        private const float PreFadeCancelGraceSeconds = 0.5f;
        private const double FailedLobbyCacheDurationSeconds = 30.0;
        private const int KeepSearchingIntervalSeconds = 12;
        private const int KeepSearchingPollIntervalMs = 100;

        private static readonly Regex RichTextTagRegex = new Regex("<[^>]+>", RegexOptions.Compiled);

        private static readonly MethodInfo SetTransportMethod =
            AccessTools.Method(typeof(BNetworkManager), "SetTransport", new[] { typeof(TransportType) });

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
        private static MainMenu _pendingRestartMainMenu;
        private static bool _pendingRestartKeepSearching;
        private static string _lastProgressMessage;
        private static bool _ownsProgressModal;

        internal static bool IsRunning => _isRunning;

        internal static void Cleanup()
        {
            _pendingRestartMainMenu = null;
            _pendingRestartKeepSearching = false;
            _lastProgressMessage = null;
            _ownsProgressModal = false;
            CancelActiveSession("Plugin unloaded");
            QuickplayEosSession.Cleanup();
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

        internal static void StartQuickplay(MainMenu mainMenu, bool keepSearching = false)
        {
            if (mainMenu == null || (Plugin.Enabled != null && !Plugin.Enabled.Value))
            {
                return;
            }

            if (_isRunning)
            {
                if (_activeCts != null && _activeCts.IsCancellationRequested)
                {
                    _pendingRestartMainMenu = mainMenu;
                    _pendingRestartKeepSearching = keepSearching;
                    ShowProgressMessage(QuickplayLocalization.Get(QuickplayTextKey.WaitingForPreviousConnection), CancellationToken.None);
                    Plugin.LogDebug("Quickplay clicked during cancellation teardown; queued immediate restart.");
                    return;
                }

                Plugin.LogDebug("Quickplay is already in progress; ignoring duplicate click.");
                return;
            }

            QuickplayAutoRequeue.CancelActiveCountdown("Quickplay started");

            if (NetworkClient.active || NetworkServer.active)
            {
                Plugin.Log.LogWarning("Cannot start Quickplay while a network session is already active.");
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

            RunQuickplayAsync(mainMenu, keepSearching).Forget();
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

            _pendingRestartMainMenu = null;
            _pendingRestartKeepSearching = false;
            _lastProgressMessage = null;
            _ownsProgressModal = false;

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
            _lastProgressMessage = null;
            _ownsProgressModal = false;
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

        private static async UniTaskVoid RunQuickplayAsync(MainMenu mainMenu, bool keepSearching)
        {
            _isRunning = true;
            _pendingRestartMainMenu = null;
            _pendingRestartKeepSearching = false;
            _lastProgressMessage = null;
            _ownsProgressModal = false;
            _activeCts = new CancellationTokenSource();
            CancellationToken ct = _activeCts.Token;

            bool handedOffToMirror = false;

            try
            {
                Action<string> updateStatus = status => ShowProgressMessage(status, ct);
                int searchCycle = 0;

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (keepSearching && ShouldAbortKeepSearching(mainMenu, checkModalDismissed: false))
                    {
                        return;
                    }

                    searchCycle++;

                    PruneExpiredCache(RecentlyFailedLobbies);
                    PruneExpiredCache(RecentlyLeftLobbies);
                    QuickplayHostReputation.PruneExpired();

                    if (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
                    {
                        bool eosReady = await QuickplayEosSession.WaitForOngoingProcessBeforeStartAsync(updateStatus, ct);
                        if (ct.IsCancellationRequested || mainMenu == null)
                        {
                            return;
                        }

                        if (keepSearching && ShouldAbortKeepSearching(mainMenu, checkModalDismissed: false))
                        {
                            return;
                        }

                        if (!eosReady)
                        {
                            ShowNoLobbiesFoundModal(mainMenu, QuickplayLocalization.Get(QuickplayTextKey.CouldNotJoin));
                            return;
                        }
                    }

                    ShowProgressMessage(QuickplayLocalization.Get(QuickplayTextKey.Searching), ct);

                    HashSet<string> failedIds = new HashSet<string>(RecentlyFailedLobbies.Keys, StringComparer.Ordinal);
                    HashSet<string> recentlyLeftIds = RecentlyLeftLobbies.Count > 0 && Plugin.RecentlyLeftCooldownSeconds.Value > 0
                        ? new HashSet<string>(RecentlyLeftLobbies.Keys, StringComparer.Ordinal)
                        : null;

                    QuickplaySearchResult searchResult = await QuickplayLobbySearcher.SearchAndRankAsync(
                        failedIds,
                        recentlyLeftIds,
                        updateStatus,
                        ct,
                        allowInMemoryFailureCacheRetry: !keepSearching
                    );

                    if (searchResult.UsedFailureCacheFallback)
                    {
                        RecentlyFailedLobbies.Clear();
                    }

                    if (ct.IsCancellationRequested || mainMenu == null)
                    {
                        return;
                    }

                    if (keepSearching && ShouldAbortKeepSearching(mainMenu, checkModalDismissed: false))
                    {
                        return;
                    }

                    bool joinAttemptsFailed = false;
                    if (searchResult.Candidates.Count > 0)
                    {
                        int maxAttempts = Mathf.Clamp(Plugin.MaxFallbackAttempts.Value, 1, 5);
                        ProductUserId localUserId = EOSManager.Instance != null
                            ? EOSManager.Instance.GetProductUserId()
                            : null;

                        CandidateBatchOutcome firstOutcome = await TryJoinCandidateBatchAsync(
                            mainMenu,
                            searchResult.Candidates,
                            attemptsSoFar: 0,
                            maxTotalAttempts: maxAttempts,
                            localUserId,
                            ct
                        );

                        if (firstOutcome.HandedOffToMirror)
                        {
                            handedOffToMirror = true;
                            return;
                        }

                        if (firstOutcome.CanceledOrAborted || firstOutcome.PreservedErrorModal)
                        {
                            return;
                        }

                        if (keepSearching && ShouldAbortKeepSearching(mainMenu, checkModalDismissed: false))
                        {
                            return;
                        }

                        // If Pass 1 skipped Pass 2 on a small local candidate pool and all local attempts failed,
                        // run a deferred Pass-2 global search with the remaining fallback budget (when !LocalRegionOnly).
                        bool canRunDeferredPass2 = searchResult.UsedPass1Only
                            && !(Plugin.LocalRegionOnly != null && Plugin.LocalRegionOnly.Value)
                            && firstOutcome.AttemptsUsed < maxAttempts
                            && !ct.IsCancellationRequested
                            && mainMenu != null
                            && BEosLobbyManager.CurrentLobby.ProcessStatus == BEosLobby.OngoingProcessStatus.None;

                        if (canRunDeferredPass2)
                        {
                            Plugin.LogDebug($"Pass-1 regional candidates exhausted ({firstOutcome.AttemptsUsed}/{maxAttempts} attempts); running deferred Pass-2 global fallback.");
                            ShowProgressMessage(QuickplayLocalization.Get(QuickplayTextKey.Searching), ct);

                            HashSet<string> updatedFailedIds = new HashSet<string>(RecentlyFailedLobbies.Keys, StringComparer.Ordinal);
                            QuickplaySearchResult pass2Result = await QuickplayLobbySearcher.SearchAndRankAsync(
                                updatedFailedIds,
                                recentlyLeftIds,
                                updateStatus,
                                ct,
                                allowInMemoryFailureCacheRetry: false,
                                skipPass1Regional: true
                            );

                            if (ct.IsCancellationRequested || mainMenu == null)
                            {
                                return;
                            }

                            if (keepSearching && ShouldAbortKeepSearching(mainMenu, checkModalDismissed: false))
                            {
                                return;
                            }

                            if (pass2Result.Candidates.Count > 0)
                            {
                                CandidateBatchOutcome secondOutcome = await TryJoinCandidateBatchAsync(
                                    mainMenu,
                                    pass2Result.Candidates,
                                    attemptsSoFar: firstOutcome.AttemptsUsed,
                                    maxTotalAttempts: maxAttempts,
                                    localUserId,
                                    ct
                                );

                                if (secondOutcome.HandedOffToMirror)
                                {
                                    handedOffToMirror = true;
                                    return;
                                }

                                if (secondOutcome.CanceledOrAborted || secondOutcome.PreservedErrorModal)
                                {
                                    return;
                                }
                            }
                        }

                        joinAttemptsFailed = true;
                    }

                    if (!keepSearching)
                    {
                        if (searchResult.Candidates.Count == 0)
                        {
                            string noLobbiesMsg = searchResult.FilteredOutByConfigCount > 0
                                ? QuickplayLocalization.Format(QuickplayTextKey.NoLobbiesMatchedFilters, searchResult.FilteredOutByConfigCount)
                                : QuickplayLocalization.Get(QuickplayTextKey.NoLobbiesFound);
                            ShowNoLobbiesFoundModal(mainMenu, noLobbiesMsg);
                        }
                        else
                        {
                            ShowNoLobbiesFoundModal(mainMenu, QuickplayLocalization.Get(QuickplayTextKey.CouldNotJoin));
                        }

                        return;
                    }

                    Func<int, string> formatWait;
                    if (joinAttemptsFailed || searchResult.ExcludedByFailureCacheCount > 0)
                    {
                        formatWait = secs => QuickplayLocalization.Format(QuickplayTextKey.KeepSearchingJoinFailedCountdown, secs);
                    }
                    else if (searchResult.FilteredOutByConfigCount > 0)
                    {
                        int filteredCount = searchResult.FilteredOutByConfigCount;
                        formatWait = secs => QuickplayLocalization.Format(QuickplayTextKey.KeepSearchingFilteredCountdown, secs, filteredCount);
                    }
                    else
                    {
                        formatWait = secs => QuickplayLocalization.Format(QuickplayTextKey.KeepSearchingNoLobbiesCountdown, secs);
                    }

                    Plugin.LogDebug($"Keep Searching cycle #{searchCycle} found no joinable lobby; waiting {KeepSearchingIntervalSeconds}s before retrying.");
                    bool shouldContinue = await WaitForNextKeepSearchingCycleAsync(mainMenu, KeepSearchingIntervalSeconds, formatWait, ct);
                    if (!shouldContinue)
                    {
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (_pendingRestartMainMenu == null && !FullScreenMessage.IsDisplayingError)
                {
                    _lastProgressMessage = null;
                    _ownsProgressModal = false;
                    FullScreenMessage.Hide();
                }

                await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Unexpected error during Quickplay: " + ex);
                await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                if (mainMenu != null)
                {
                    ShowNoLobbiesFoundModal(mainMenu, QuickplayLocalization.Get(QuickplayTextKey.SearchError));
                }
            }
            finally
            {
                if (!handedOffToMirror)
                {
                    SafeDisableForceDisabledInput();
                }

                if (_activeCts != null)
                {
                    _activeCts.Dispose();
                    _activeCts = null;
                }

                _isRunning = false;

                MainMenu restartMenu = _pendingRestartMainMenu;
                bool restartKeepSearching = _pendingRestartKeepSearching;
                _pendingRestartMainMenu = null;
                _pendingRestartKeepSearching = false;
                if (restartMenu != null && !handedOffToMirror && Plugin.Enabled != null && Plugin.Enabled.Value)
                {
                    StartQuickplay(restartMenu, restartKeepSearching);
                }
                else
                {
                    _lastProgressMessage = null;
                    _ownsProgressModal = false;
                }
            }
        }

        private static async UniTask<bool> WaitForNextKeepSearchingCycleAsync(
            MainMenu mainMenu,
            int waitSeconds,
            Func<int, string> formatMessage,
            CancellationToken ct)
        {
            ShowProgressMessage(formatMessage(waitSeconds), ct);

            double waitEnd = Time.realtimeSinceStartupAsDouble + waitSeconds;
            int lastDisplayedSeconds = waitSeconds;

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (ShouldAbortKeepSearching(mainMenu, checkModalDismissed: true))
                {
                    return false;
                }

                double remaining = waitEnd - Time.realtimeSinceStartupAsDouble;
                if (remaining <= 0.0)
                {
                    return true;
                }

                int wholeSeconds = Math.Max(1, (int)Math.Ceiling(remaining));
                if (wholeSeconds != lastDisplayedSeconds)
                {
                    lastDisplayedSeconds = wholeSeconds;
                    string updated = formatMessage(wholeSeconds);
                    _lastProgressMessage = updated;
                    QuickplayAutoRequeue.UpdateFullScreenMessageTextInPlace(updated);
                }

                await UniTask.Delay(KeepSearchingPollIntervalMs, true, PlayerLoopTiming.Update, ct);
            }
        }

        private static bool ShouldAbortKeepSearching(MainMenu mainMenu, bool checkModalDismissed)
        {
            string abortReason = EvaluateKeepSearchingAbort(
                mainMenuNull: mainMenu == null,
                enabled: Plugin.Enabled != null && Plugin.Enabled.Value,
                isOfflineOrLoggedOut: BNetworkManager.IsOfflineOrLoggedOut,
                hasPendingInvite: !string.IsNullOrEmpty(BNetworkManager.EosLobbyToConnectToFromMainMenu),
                networkActive: NetworkClient.active || NetworkServer.active,
                displayingError: FullScreenMessage.IsDisplayingError,
                checkModalDismissed: checkModalDismissed,
                displayingAnyMessage: FullScreenMessage.IsDisplayingAnyMessage,
                out bool shouldHideModal
            );

            if (abortReason == null)
            {
                return false;
            }

            Plugin.LogDebug($"Stopping Keep Searching queue: {abortReason}.");
            _ownsProgressModal = false;
            _lastProgressMessage = null;
            if (shouldHideModal && !FullScreenMessage.IsDisplayingError && FullScreenMessage.IsDisplayingAnyMessage)
            {
                FullScreenMessage.Hide();
            }

            return true;
        }

        internal static string EvaluateKeepSearchingAbort(
            bool mainMenuNull,
            bool enabled,
            bool isOfflineOrLoggedOut,
            bool hasPendingInvite,
            bool networkActive,
            bool displayingError,
            bool checkModalDismissed,
            bool displayingAnyMessage,
            out bool shouldHideModal)
        {
            shouldHideModal = false;

            if (mainMenuNull)
            {
                return "main menu destroyed";
            }

            if (!enabled)
            {
                shouldHideModal = true;
                return "Quickplay disabled in config";
            }

            if (isOfflineOrLoggedOut)
            {
                shouldHideModal = true;
                return "offline or logged out";
            }

            if (hasPendingInvite)
            {
                return "Steam/EOS preset lobby invite is pending";
            }

            if (networkActive)
            {
                return "a network session became active";
            }

            if (displayingError)
            {
                return "an error dialog appeared";
            }

            if (checkModalDismissed && !displayingAnyMessage)
            {
                return "progress modal was dismissed";
            }

            return null;
        }

        private static async UniTask<CandidateBatchOutcome> TryJoinCandidateBatchAsync(
            MainMenu mainMenu,
            List<QuickplayCandidate> candidates,
            int attemptsSoFar,
            int maxTotalAttempts,
            ProductUserId localUserId,
            CancellationToken ct)
        {
            int remainingBudget = Math.Max(0, maxTotalAttempts - attemptsSoFar);
            int batchAttempts = Math.Min(remainingBudget, candidates.Count);
            int totalDisplayAttempts = Math.Min(maxTotalAttempts, attemptsSoFar + candidates.Count);
            int attemptsUsed = attemptsSoFar;

            for (int i = 0; i < batchAttempts; i++)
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
                    Plugin.Log.LogWarning($"Clearing stale EOS lobby {BEosLobbyManager.CurrentLobby.Id} before joining Quickplay candidate {attemptsUsed + 1}/{totalDisplayAttempts}.");
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    if (ct.IsCancellationRequested || mainMenu == null)
                    {
                        return new CandidateBatchOutcome(false, true, false, attemptsUsed);
                    }

                    if (BEosLobbyManager.CurrentLobby.IsValid()
                        || BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
                    {
                        Plugin.Log.LogWarning("Could not leave stale EOS lobby cleanly; aborting remaining Quickplay attempts.");
                        break;
                    }
                }

                QuickplayCandidate candidate = candidates[i];
                attemptsUsed++;
                double joiningStatusShownAt = Time.realtimeSinceStartupAsDouble;
                ShowProgressMessage(FormatJoiningStatus(candidate, attemptsUsed, totalDisplayAttempts), ct);

                string searchOwnerStr = candidate.Lobby.OwnerId != null && candidate.Lobby.OwnerId.IsValid()
                    ? candidate.Lobby.OwnerId.ToString()
                    : "invalid";
                Plugin.LogDebug($"Attempting candidate {attemptsUsed}/{totalDisplayAttempts}: \"{candidate.Name}\" ({candidate.Lobby.Id}), owner={searchOwnerStr}, ping={candidate.EstimatedPingMs}ms({candidate.PingSource}), players={candidate.CurrentPlayers}/{candidate.MaxPlayers}, active={candidate.IsActiveMatch}");

                (Result joinResult, BEosLobbyManager.JoinFailureReason failureReason) =
                    await QuickplayEosSession.JoinLobbyAsync(candidate.Lobby.Id, () => _isRunning, ct);

                if (ct.IsCancellationRequested || mainMenu == null)
                {
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    return new CandidateBatchOutcome(false, true, false, attemptsUsed);
                }

                if (joinResult != Result.Success)
                {
                    Plugin.LogDebug($"Candidate {candidate.Lobby.Id} EOS join failed: result={joinResult}, reason={failureReason}.");
                    RecordFailedLobby(candidate.Lobby.Id);
                    continue;
                }

                if (!QuickplayEosSession.IsCurrentLobbyMatching(candidate.Lobby.Id))
                {
                    Plugin.Log.LogWarning($"CurrentLobby changed unexpectedly after joining {candidate.Lobby.Id} (actual={BEosLobbyManager.CurrentLobby.Id ?? "null"}); falling back.");
                    RecordFailedLobby(candidate.Lobby.Id);
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    continue;
                }

                // Guard against EOS reporting an invalid owner or the local player as owner after joining someone else's lobby.
                ProductUserId joinedOwner = BEosLobbyManager.CurrentLobby.OwnerId;
                if (joinedOwner == null || !joinedOwner.IsValid() || (localUserId != null && joinedOwner == localUserId))
                {
                    string joinedOwnerStr = joinedOwner != null && joinedOwner.IsValid() ? joinedOwner.ToString() : "invalid";
                    Plugin.Log.LogWarning($"Candidate {candidate.Lobby.Id} reported invalid/local lobby owner after join (joinedOwner={joinedOwnerStr}, searchOwner={searchOwnerStr}); leaving lobby and trying next candidate.");
                    RecordFailedLobby(candidate.Lobby.Id);
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    continue;
                }

                // Verify fresh attributes after joining (password or visibility may have changed mid-flight).
                string rejectReason;
                if (!QuickplayLobbyScorer.IsFreshJoinedLobbyStillValid(BEosLobbyManager.CurrentLobby, out rejectReason))
                {
                    Plugin.LogDebug($"Candidate {candidate.Lobby.Id} rejected after EOS join: {rejectReason}.");
                    RecordFailedLobby(candidate.Lobby.Id);
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    continue;
                }

                // Check host multiplayer sanctions (mirroring BNetworkManager.ConnectToServer) and optional block list in parallel.
                UniTask<bool> sanctionTask = CheckHostSanctionAsync(joinedOwner, ct);
                UniTask<bool> blockedTask = QuickplayBlockedHosts.IsEnabled
                    ? QuickplayBlockedHosts.IsJoinedHostBlockedAsync(joinedOwner, ct)
                    : UniTask.FromResult(false);
                (bool hostSanctioned, bool hostBlocked) = await UniTask.WhenAll(sanctionTask, blockedTask);
                if (ct.IsCancellationRequested || mainMenu == null)
                {
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    return new CandidateBatchOutcome(false, true, false, attemptsUsed);
                }

                if (hostSanctioned)
                {
                    Plugin.LogDebug($"Candidate {candidate.Lobby.Id} host is sanctioned; recording code and falling back.");
                    string joinCode = QuickplayLobbyScorer.GetStringAttribute(BEosLobbyManager.CurrentLobby, BEosLobbyManager.lobbyJoinCodeKey, null);
                    if (QuickplayLobbySearcher.IsValidJoinCodeForQuery(joinCode))
                    {
                        LobbyBrowser.AddSanctionedLobbyCode(joinCode);
                    }

                    RecordFailedLobby(candidate.Lobby.Id);
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    continue;
                }

                if (hostBlocked)
                {
                    Plugin.LogDebug($"Candidate {candidate.Lobby.Id} host is on your block list; leaving lobby and trying next candidate.");
                    RecordFailedLobby(candidate.Lobby.Id);
                    await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                    continue;
                }

                if (!QuickplayEosSession.IsCurrentLobbyMatching(candidate.Lobby.Id))
                {
                    Plugin.LogDebug($"Candidate {candidate.Lobby.Id} closed or changed during host sanction check; falling back.");
                    RecordFailedLobby(candidate.Lobby.Id);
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
                        await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                        return new CandidateBatchOutcome(false, true, false, attemptsUsed);
                    }
                }

                if (!QuickplayEosSession.IsCurrentLobbyMatching(candidate.Lobby.Id))
                {
                    Plugin.LogDebug($"Candidate {candidate.Lobby.Id} closed or changed before loading screen fade-in; falling back.");
                    RecordFailedLobby(candidate.Lobby.Id);
                    continue;
                }

                // EOS lobby joined and verified clean -> hand off directly to Mirror over EosKcpTransport
                // and await connect outcome so pre-scene Mirror disconnects can auto-fallback to the next candidate.
                MirrorConnectOutcome mirrorOutcome = await HandOffToMirrorClientAsync(candidate.Lobby.Id, ct);
                if (mirrorOutcome == MirrorConnectOutcome.Connected)
                {
                    QuickplayEosSession.SetActiveMatchedLobby(candidate.Lobby.Id);
                    return new CandidateBatchOutcome(true, false, false, attemptsUsed);
                }

                if (mirrorOutcome == MirrorConnectOutcome.Canceled || ct.IsCancellationRequested || mainMenu == null)
                {
                    return new CandidateBatchOutcome(false, true, false, attemptsUsed);
                }

                // Mirror disconnected before loading into the host's scene (e.g., lobby filled during fade-in).
                RecordFailedLobby(candidate.Lobby.Id);
                if (i + 1 < batchAttempts)
                {
                    Plugin.LogDebug($"Mirror connect failed for {candidate.Lobby.Id}; falling back to candidate {attemptsUsed + 1}/{totalDisplayAttempts}.");
                    // Yield one frame so any deferred auth-rejection error modal from candidate i finishes displaying
                    // before we clear it and show candidate i+1's joining progress.
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    _lastProgressMessage = null;
                    _ownsProgressModal = false;
                    FullScreenMessage.Hide();
                    continue;
                }

                // Last candidate in this batch failed during Mirror connect; preserve any specific auth rejection error if shown.
                if (FullScreenMessage.IsDisplayingError)
                {
                    return new CandidateBatchOutcome(false, false, true, attemptsUsed);
                }
            }

            return new CandidateBatchOutcome(false, false, false, attemptsUsed);
        }

        internal static bool CanUpdateProgressModalInPlace(bool ownsProgressModal, bool displayingAnyMessage, bool displayingError)
        {
            return ownsProgressModal && displayingAnyMessage && !displayingError;
        }

        private static void ShowProgressMessage(string message, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (CanUpdateProgressModalInPlace(_ownsProgressModal, FullScreenMessage.IsDisplayingAnyMessage, FullScreenMessage.IsDisplayingError))
            {
                if (!string.Equals(_lastProgressMessage, message, StringComparison.Ordinal))
                {
                    _lastProgressMessage = message;
                    QuickplayAutoRequeue.UpdateFullScreenMessageTextInPlace(message);
                }

                return;
            }

            _lastProgressMessage = message;
            _ownsProgressModal = true;
            FullScreenMessage.Show(
                new FullScreenMessage.MessageOptions(message, QuickplayLocalization.Get(QuickplayTextKey.Quickplay), false),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.MISC_Cancel,
                    () =>
                    {
                        _ownsProgressModal = false;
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
            _lastProgressMessage = null;
            _ownsProgressModal = false;
            // Verified against ui_assets_all (Full-screen message.prefab): FullScreenMessage.buttons.Length == 4.
            FullScreenMessage.Show(
                new FullScreenMessage.MessageOptions(message, QuickplayLocalization.Get(QuickplayTextKey.Quickplay), false),
                new FullScreenMessage.ButtonEntry(
                    QuickplayLocalization.Get(QuickplayTextKey.KeepSearching),
                    () =>
                    {
                        FullScreenMessage.Hide();
                        StartQuickplay(mainMenu, keepSearching: true);
                    },
                    false,
                    true,
                    false
                ),
                new FullScreenMessage.ButtonEntry(
                    Localization.UI.MISC_Retry,
                    () =>
                    {
                        FullScreenMessage.Hide();
                        StartQuickplay(mainMenu, keepSearching: false);
                    },
                    false,
                    false,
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
                    Localization.UI.MISC_Cancel,
                    FullScreenMessage.Hide,
                    true,
                    false,
                    false
                )
            );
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

            string formattedPing = FormatEstimatedPing(candidate.EstimatedPingMs, candidate.PingSource);
            if (!string.IsNullOrEmpty(formattedPing))
            {
                metaParts.Add(formattedPing);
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

        internal static string FormatEstimatedPing(int pingMs, string pingSource)
        {
            if (pingMs < 0)
            {
                return null;
            }

            return string.Equals(pingSource, "SDR", StringComparison.Ordinal)
                ? $"{pingMs} ms"
                : $"~{pingMs} ms";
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

        private static async UniTask<MirrorConnectOutcome> HandOffToMirrorClientAsync(string expectedLobbyId, CancellationToken cancellationToken)
        {
            BNetworkManager nm = BNetworkManager.singleton;
            if (nm == null || !QuickplayEosSession.IsCurrentLobbyMatching(expectedLobbyId))
            {
                return MirrorConnectOutcome.Disconnected;
            }

            ProductUserId hostId = BEosLobbyManager.CurrentLobby.OwnerId;
            if (hostId == null || !hostId.IsValid())
            {
                await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                return MirrorConnectOutcome.Disconnected;
            }

            if (SetTransportMethod == null)
            {
                Plugin.Log.LogError("Could not reflect BNetworkManager.SetTransport(TransportType); aborting Quickplay Mirror handoff.");
                await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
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
                SafeDisableForceDisabledInput();
            }

            if (cancellationToken.IsCancellationRequested || BNetworkManager.singleton == null)
            {
                LoadingScreen.Hide(false);
                await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                return MirrorConnectOutcome.Canceled;
            }

            // Mirror SBG 1.5.0 BNetworkManager.ConnectToServer's post-fade EnsureEosLobbyValid check and guard against
            // a late abandoned join overwriting CurrentLobby during fade-in.
            if (!QuickplayEosSession.IsCurrentLobbyMatching(expectedLobbyId))
            {
                Plugin.LogDebug($"EOS lobby {expectedLobbyId} closed or changed during loading screen fade-in before Mirror StartClient; falling back.");
                LoadingScreen.Hide(false);
                return MirrorConnectOutcome.Disconnected;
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
                            _lastProgressMessage = null;
                            _ownsProgressModal = false;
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
                        await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();
                        return MirrorConnectOutcome.Canceled;
                    }

                    if (_mirrorDisconnectedSignal || !NetworkClient.active)
                    {
                        break;
                    }

                    if (Time.realtimeSinceStartupAsDouble - startTime >= MirrorConnectTimeoutSeconds)
                    {
                        Plugin.Log.LogWarning($"Mirror connect to host {hostId} timed out after {MirrorConnectTimeoutSeconds:F1}s.");
                        QuickplayHostReputation.RecordHostTimeout(hostId);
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

            SafeDisableForceDisabledInput();
            LoadingScreen.Hide(false);
            QuickplayAutoRequeue.ClearQuickplaySession("Mirror client disconnected during connect");

            bool userCanceledAuth = sawUserAuthCancel || (auth != null && auth.IsClientCancelingAuthentication);
            await QuickplayEosSession.SafeLeaveCurrentLobbyAsync();

            if (userCanceledAuth || cancellationToken.IsCancellationRequested)
            {
                _lastProgressMessage = null;
                _ownsProgressModal = false;
                FullScreenMessage.Hide();
                return MirrorConnectOutcome.Canceled;
            }

            return MirrorConnectOutcome.Disconnected;
        }

        private static void SafeDisableForceDisabledInput()
        {
            try
            {
                InputManager.DisableMode(InputMode.ForceDisabled);
            }
            catch (NullReferenceException)
            {
            }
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
                _lastProgressMessage = null;
                _ownsProgressModal = false;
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
