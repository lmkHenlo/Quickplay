using System;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using Epic.OnlineServices;
using Epic.OnlineServices.Lobby;
using HarmonyLib;
using Mirror;
using PlayEveryWare.EpicOnlineServices;
using UnityEngine;

namespace Quickplay
{
    internal static class QuickplayEosSession
    {
        private const float JoinLobbyTimeoutSeconds = 10.0f;
        private const float StaleJoinProcessRecoverySeconds = 25.0f;
        private const float ExternalStaleJoinRecoverySeconds = 15.0f;
        private const float OngoingOtherEosProcessWaitSeconds = 10.0f;
        private const float LeaveLobbyTimeoutSeconds = 5.0f;

        private static readonly MethodInfo ClearLobbyMethod =
            AccessTools.Method(typeof(BEosLobby), "Clear");

        private static readonly MethodInfo SetLobbyProcessStatusMethod =
            AccessTools.Method(typeof(BEosLobby), "SetProcessStatus", new[] { typeof(BEosLobby.OngoingProcessStatus) });

        private static bool _hasPendingAbandonedJoin;
        private static string _abandonedJoinLobbyId;
        private static double _abandonedJoinStartedAt;
        private static int _abandonedJoinGeneration;
        private static bool _isWaitingForOngoingEosProcess;
        private static string _activeMatchedLobbyId;

        internal static void Cleanup()
        {
            _hasPendingAbandonedJoin = false;
            _abandonedJoinLobbyId = null;
            _abandonedJoinStartedAt = 0.0;
            _isWaitingForOngoingEosProcess = false;
            _activeMatchedLobbyId = null;
        }

        internal static void SetActiveMatchedLobby(string lobbyId)
        {
            _activeMatchedLobbyId = !string.IsNullOrEmpty(lobbyId) ? lobbyId : null;
        }

        internal static void ClearActiveMatchedLobby()
        {
            _activeMatchedLobbyId = null;
        }

        internal static bool IsCurrentLobbyMatching(string expectedLobbyId)
        {
            return !string.IsNullOrEmpty(expectedLobbyId)
                && BEosLobbyManager.CurrentLobby != null
                && BEosLobbyManager.CurrentLobby.IsValid()
                && string.Equals(BEosLobbyManager.CurrentLobby.Id, expectedLobbyId, StringComparison.Ordinal);
        }

        internal static async UniTask<bool> WaitForOngoingProcessBeforeStartAsync(
            Action<string> showProgress,
            CancellationToken cancellationToken)
        {
            if (CanRecoverStaleBeingJoined(0.0))
            {
                RecoverStaleBeingJoinedStatus();
                return true;
            }

            Plugin.LogDebug($"Waiting for ongoing EOS lobby process '{BEosLobbyManager.CurrentLobby.ProcessStatus}' before starting Quickplay.");
            showProgress?.Invoke(QuickplayLocalization.Get(QuickplayTextKey.WaitingForPreviousConnection));

            _isWaitingForOngoingEosProcess = true;
            try
            {
                double waitStart = Time.realtimeSinceStartupAsDouble;
                while (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.None)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    double waitElapsed = Time.realtimeSinceStartupAsDouble - waitStart;
                    if (CanRecoverStaleBeingJoined(waitElapsed))
                    {
                        RecoverStaleBeingJoinedStatus();
                        return true;
                    }

                    if (BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.BeingJoined
                        && waitElapsed >= OngoingOtherEosProcessWaitSeconds)
                    {
                        Plugin.Log.LogWarning($"EOS lobby process '{BEosLobbyManager.CurrentLobby.ProcessStatus}' did not finish within {OngoingOtherEosProcessWaitSeconds:F0}s; aborting Quickplay start.");
                        return false;
                    }

                    await UniTask.Delay(50, true, PlayerLoopTiming.Update, cancellationToken);
                }
            }
            finally
            {
                _isWaitingForOngoingEosProcess = false;
            }

            if (BEosLobbyManager.CurrentLobby.IsValid())
            {
                Plugin.LogDebug($"Clearing leftover EOS lobby {BEosLobbyManager.CurrentLobby.Id} after ongoing process settled.");
                await SafeLeaveCurrentLobbyAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return BEosLobbyManager.CurrentLobby.ProcessStatus == BEosLobby.OngoingProcessStatus.None;
        }

        internal static async UniTask<(Result, BEosLobbyManager.JoinFailureReason)> JoinLobbyAsync(
            string lobbyId,
            Func<bool> isControllerRunning,
            CancellationToken cancellationToken)
        {
            bool abandoned = false;
            int abandonedGen = 0;
            double joinStartedAt = Time.realtimeSinceStartupAsDouble;
            UniTaskCompletionSource<(Result, BEosLobbyManager.JoinFailureReason)> tcs =
                new UniTaskCompletionSource<(Result, BEosLobbyManager.JoinFailureReason)>();

            BEosLobbyManager.JoinLobby(lobbyId, GameManager.IsCrossplayAllowedBySystem, (result, reason) =>
            {
                if (abandoned)
                {
                    if (abandonedGen != 0 && _abandonedJoinGeneration == abandonedGen)
                    {
                        _hasPendingAbandonedJoin = false;
                        _abandonedJoinLobbyId = null;
                        _abandonedJoinStartedAt = 0.0;
                    }

                    if (result == Result.Success)
                    {
                        HandleLateAbandonedJoinSuccess(lobbyId, isControllerRunning);
                    }
                    else
                    {
                        Plugin.LogDebug($"Abandoned EOS JoinLobby({lobbyId}) completed late with {result} ({reason}).");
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
                        abandonedGen = MarkAbandonedJoin(lobbyId, joinStartedAt);
                    }
                }
                else if (!tcs.Task.Status.IsCompleted())
                {
                    abandoned = true;
                }

                throw;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                if (!hasResult)
                {
                    abandoned = true;
                    if (BEosLobbyManager.CurrentLobby.ProcessStatus == BEosLobby.OngoingProcessStatus.BeingJoined)
                    {
                        abandonedGen = MarkAbandonedJoin(lobbyId, joinStartedAt);
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!hasResult)
            {
                abandoned = true;
                abandonedGen = MarkAbandonedJoin(lobbyId, joinStartedAt);
                Plugin.Log.LogWarning($"EOS JoinLobby({lobbyId}) timed out after {JoinLobbyTimeoutSeconds:F1}s.");
                return (Result.TimedOut, BEosLobbyManager.JoinFailureReason.EosResult);
            }

            return outcome;
        }

        internal static async UniTask SafeLeaveCurrentLobbyAsync()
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

                await ForceDirectLeaveLobbyAsync(targetLobbyId, localUserId);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Unexpected error while leaving current EOS lobby: " + ex);
            }
        }

        private static bool CanRecoverStaleBeingJoined(double waitElapsed)
        {
            if (BEosLobbyManager.CurrentLobby == null
                || BEosLobbyManager.CurrentLobby.ProcessStatus != BEosLobby.OngoingProcessStatus.BeingJoined
                || BEosLobbyManager.CurrentLobby.IsValid())
            {
                return false;
            }

            if (_hasPendingAbandonedJoin)
            {
                return Time.realtimeSinceStartupAsDouble - _abandonedJoinStartedAt >= StaleJoinProcessRecoverySeconds;
            }

            // Non-Quickplay BeingJoined (e.g., a canceled/stalled vanilla Lobby Browser join): allow time before recovering.
            return waitElapsed >= ExternalStaleJoinRecoverySeconds;
        }

        private static void RecoverStaleBeingJoinedStatus()
        {
            if (_hasPendingAbandonedJoin)
            {
                double elapsed = Time.realtimeSinceStartupAsDouble - _abandonedJoinStartedAt;
                string lobbyInfo = !string.IsNullOrEmpty(_abandonedJoinLobbyId) ? _abandonedJoinLobbyId : "unknown";
                Plugin.Log.LogWarning($"Recovering stale EOS BeingJoined state for abandoned Quickplay join ({lobbyInfo}) after {elapsed:F1}s.");
            }
            else
            {
                Plugin.Log.LogWarning("Recovering stale EOS BeingJoined state with no valid CurrentLobby.");
            }

            _hasPendingAbandonedJoin = false;
            _abandonedJoinLobbyId = null;
            _abandonedJoinStartedAt = 0.0;
            SetCurrentLobbyProcessStatus(BEosLobby.OngoingProcessStatus.None, null);
        }

        private static int MarkAbandonedJoin(string lobbyId, double joinStartedAt)
        {
            int generation = ++_abandonedJoinGeneration;
            _hasPendingAbandonedJoin = true;
            _abandonedJoinLobbyId = lobbyId;
            _abandonedJoinStartedAt = joinStartedAt;
            return generation;
        }

        private static void HandleLateAbandonedJoinSuccess(string abandonedLobbyId, Func<bool> isControllerRunning)
        {
            if (string.IsNullOrEmpty(abandonedLobbyId))
            {
                return;
            }

            bool isCurrentLobbyThisOrphan = IsCurrentLobbyMatching(abandonedLobbyId);

            if (isCurrentLobbyThisOrphan && _isWaitingForOngoingEosProcess)
            {
                // WaitForOngoingProcessBeforeStartAsync is actively awaiting ProcessStatus == None and will
                // leave CurrentLobby cleanly on its next tick; avoid issuing a duplicate LeaveLobby call.
                Plugin.LogDebug($"Abandoned EOS JoinLobby({abandonedLobbyId}) completed late while waiting to restart; deferring leave to wait handler.");
                return;
            }

            bool controllerActive = isControllerRunning != null && isControllerRunning();
            if (isCurrentLobbyThisOrphan && !NetworkClient.active && !NetworkServer.active && !controllerActive)
            {
                Plugin.Log.LogWarning($"Abandoned EOS JoinLobby({abandonedLobbyId}) completed late with Success; leaving orphan lobby.");
                SafeLeaveCurrentLobbyAsync().Forget();
                return;
            }

            Plugin.Log.LogWarning($"Abandoned EOS JoinLobby({abandonedLobbyId}) completed late with Success while another session is active; leaving orphan lobby directly.");
            LeaveOrphanLobbyDirectlyAsync(abandonedLobbyId, isControllerRunning).Forget();
        }

        private static async UniTaskVoid LeaveOrphanLobbyDirectlyAsync(string lobbyId, Func<bool> isControllerRunning)
        {
            try
            {
                LobbyInterface lobbyInterface = EOSManager.Instance != null
                    ? EOSManager.Instance.GetEOSLobbyInterface()
                    : null;
                ProductUserId localUserId = EOSManager.Instance != null
                    ? EOSManager.Instance.GetProductUserId()
                    : null;

                if (lobbyInterface == null || localUserId == null || !localUserId.IsValid())
                {
                    return;
                }

                UniTaskCompletionSource<Result> leaveTcs = new UniTaskCompletionSource<Result>();
                LeaveLobbyOptions options = new LeaveLobbyOptions
                {
                    LobbyId = lobbyId,
                    LocalUserId = localUserId
                };

                lobbyInterface.LeaveLobby(ref options, null, (ref LeaveLobbyCallbackInfo info) =>
                {
                    leaveTcs.TrySetResult(info.ResultCode);
                });

                UniTask timeoutTask = UniTask.WaitForSeconds(LeaveLobbyTimeoutSeconds, true, PlayerLoopTiming.Update, CancellationToken.None, false);
                var (done, leaveResult) = await UniTask.WhenAny(leaveTcs.Task, timeoutTask);
                Plugin.LogDebug($"Direct orphan EOS LeaveLobby({lobbyId}) finished (done={done}, result={leaveResult}).");

                // If BEosLobbyManager's internal OnJoinLobbyCompleted overwrote CurrentLobby with this late orphan
                // while we are connected to a real active match, restore CurrentLobby's cached data to the active lobby.
                if ((NetworkClient.active || NetworkServer.active)
                    && !string.IsNullOrEmpty(_activeMatchedLobbyId)
                    && !string.Equals(_activeMatchedLobbyId, lobbyId, StringComparison.Ordinal)
                    && IsCurrentLobbyMatching(lobbyId))
                {
                    Plugin.Log.LogWarning($"Restoring BEosLobbyManager.CurrentLobby to active lobby {_activeMatchedLobbyId} after leaving late orphan {lobbyId}.");
                    BEosLobbyManager.CurrentLobby.UpdateCachedData(_activeMatchedLobbyId);
                    return;
                }

                bool controllerActive = isControllerRunning != null && isControllerRunning();
                if (done
                    && (leaveResult == Result.Success || leaveResult == Result.NotFound || leaveResult == Result.InvalidParameters)
                    && !NetworkClient.active
                    && !NetworkServer.active
                    && !controllerActive
                    && IsCurrentLobbyMatching(lobbyId))
                {
                    ClearCurrentLobbyState(lobbyId);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Unexpected error while leaving orphan EOS lobby {lobbyId}: " + ex);
            }
        }

        private static async UniTask ForceDirectLeaveLobbyAsync(string lobbyId, ProductUserId localUserId)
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
    }
}
