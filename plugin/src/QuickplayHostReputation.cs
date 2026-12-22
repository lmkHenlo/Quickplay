using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Epic.OnlineServices;
using Mirror;
using PlayEveryWare.EpicOnlineServices;
using UnityEngine;

namespace Quickplay
{
    internal static class QuickplayHostReputation
    {
        private readonly struct HostPenaltyEntry
        {
            internal readonly float InitialPenalty;
            internal readonly double ExpiresAt;

            internal HostPenaltyEntry(float initialPenalty, double expiresAt)
            {
                InitialPenalty = initialPenalty;
                ExpiresAt = expiresAt;
            }
        }

        private const double KickCooldownSeconds = 1200.0;
        private const double PenaltyDurationSeconds = 600.0;
        private const float TimeoutPenalty = 250f;
        private const float PoorQualityPenalty = 160f;
        private const float MaxStackedPenalty = 400f;
        private const float WarmupSeconds = 15.0f;
        private const float SampleIntervalSeconds = 3.0f;
        private const int DegradedStreakRequired = 3;
        private const double JitterStdDevThresholdSeconds = 0.08;
        private const double DegradedLogThrottleSeconds = 30.0;
        private const int MaxEntriesBeforePrune = 64;

        private static readonly Dictionary<string, double> KickedHosts =
            new Dictionary<string, double>(StringComparer.Ordinal);

        private static readonly Dictionary<string, HostPenaltyEntry> PenalizedHosts =
            new Dictionary<string, HostPenaltyEntry>(StringComparer.Ordinal);

        private static string _activeHostOwnerId;
        private static CancellationTokenSource _monitorCts;

        private static bool IsEnabled()
        {
            return (Plugin.Enabled == null || Plugin.Enabled.Value)
                && (Plugin.HostReputation == null || Plugin.HostReputation.Value);
        }

        internal static void Cleanup()
        {
            StopMonitor();
            _activeHostOwnerId = null;
            KickedHosts.Clear();
            PenalizedHosts.Clear();
        }

        internal static void OnConfigChanged(bool enabled)
        {
            if (!enabled)
            {
                StopMonitor();
            }
            else if (!string.IsNullOrEmpty(_activeHostOwnerId)
                && NetworkClient.active
                && !NetworkServer.active)
            {
                StartMonitor(_activeHostOwnerId);
            }
        }

        internal static void OnEnteredOnlineClientSession()
        {
            if (!NetworkClient.active || NetworkServer.active)
            {
                return;
            }

            string hostOwnerId = ResolveCurrentLobbyRemoteOwnerId();
            if (string.IsNullOrEmpty(hostOwnerId))
            {
                return;
            }

            if (string.Equals(_activeHostOwnerId, hostOwnerId, StringComparison.Ordinal) && _monitorCts != null)
            {
                return;
            }

            _activeHostOwnerId = hostOwnerId;
            if (IsEnabled())
            {
                StartMonitor(hostOwnerId);
            }
        }

        internal static void OnClientStopped()
        {
            StopMonitor();
            _activeHostOwnerId = null;
        }

        internal static void OnDisconnectReason(DisconnectReason reason)
        {
            if (!IsEnabled())
            {
                return;
            }

            if (reason != DisconnectReason.KickedFromLobby && reason != DisconnectReason.TimedOut)
            {
                return;
            }

            if (NetworkServer.active)
            {
                return;
            }

            string hostOwnerId = !string.IsNullOrEmpty(_activeHostOwnerId)
                ? _activeHostOwnerId
                : ResolveCurrentLobbyRemoteOwnerId();

            if (string.IsNullOrEmpty(hostOwnerId))
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (reason == DisconnectReason.KickedFromLobby)
            {
                RecordHostKicked(hostOwnerId, now);
                Plugin.LogDebug($"Recorded kicked host {hostOwnerId} (hard-skipped for {KickCooldownSeconds:F0}s).");
            }
            else if (reason == DisconnectReason.TimedOut)
            {
                RecordHostTimeout(hostOwnerId, now);
                Plugin.LogDebug($"Recorded timeout penalty for host {hostOwnerId} (current={GetHostPenalty(hostOwnerId, now):F0} pts).");
            }
        }

        internal static void RecordHostTimeout(ProductUserId hostId)
        {
            if (!IsEnabled() || hostId == null || !hostId.IsValid())
            {
                return;
            }

            ProductUserId localUserId = EOSManager.Instance != null
                ? EOSManager.Instance.GetProductUserId()
                : null;
            if (localUserId != null && hostId == localUserId)
            {
                return;
            }

            string hostOwnerId = hostId.ToString();
            if (string.IsNullOrEmpty(hostOwnerId))
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            RecordHostTimeout(hostOwnerId, now);
            Plugin.LogDebug($"Recorded pre-scene connect timeout penalty for host {hostOwnerId} (current={GetHostPenalty(hostOwnerId, now):F0} pts).");
        }

        internal static bool IsHostKicked(ProductUserId ownerId)
        {
            if (!IsEnabled() || ownerId == null || !ownerId.IsValid())
            {
                return false;
            }

            return IsHostKicked(ownerId.ToString(), Time.realtimeSinceStartupAsDouble);
        }

        internal static float GetHostPenalty(ProductUserId ownerId)
        {
            if (!IsEnabled() || ownerId == null || !ownerId.IsValid())
            {
                return 0f;
            }

            return GetHostPenalty(ownerId.ToString(), Time.realtimeSinceStartupAsDouble);
        }

        internal static void PruneExpired()
        {
            PruneExpired(Time.realtimeSinceStartupAsDouble);
        }

        internal static void RecordHostKicked(string hostOwnerId, double now)
        {
            if (!IsEnabled() || string.IsNullOrEmpty(hostOwnerId))
            {
                return;
            }

            if (KickedHosts.Count >= MaxEntriesBeforePrune)
            {
                PruneExpired(now);
            }

            KickedHosts[hostOwnerId] = now + KickCooldownSeconds;
        }

        internal static void RecordHostTimeout(string hostOwnerId, double now)
        {
            if (!IsEnabled() || string.IsNullOrEmpty(hostOwnerId))
            {
                return;
            }

            if (PenalizedHosts.Count >= MaxEntriesBeforePrune)
            {
                PruneExpired(now);
            }

            float remaining = GetHostPenalty(hostOwnerId, now);
            float stacked = Math.Min(MaxStackedPenalty, remaining + TimeoutPenalty);
            PenalizedHosts[hostOwnerId] = new HostPenaltyEntry(stacked, now + PenaltyDurationSeconds);
        }

        internal static bool RecordPoorQualitySample(
            string hostOwnerId,
            bool isDegraded,
            ref int consecutiveDegraded,
            ref bool episodePenalized,
            double now)
        {
            if (!isDegraded)
            {
                consecutiveDegraded = 0;
                episodePenalized = false;
                return false;
            }

            consecutiveDegraded++;
            if (consecutiveDegraded < DegradedStreakRequired)
            {
                return false;
            }

            if (!IsEnabled() || string.IsNullOrEmpty(hostOwnerId))
            {
                return false;
            }

            if (PenalizedHosts.Count >= MaxEntriesBeforePrune)
            {
                PruneExpired(now);
            }

            float remaining = GetHostPenalty(hostOwnerId, now);
            if (!episodePenalized)
            {
                float stacked = Math.Min(MaxStackedPenalty, remaining + PoorQualityPenalty);
                PenalizedHosts[hostOwnerId] = new HostPenaltyEntry(stacked, now + PenaltyDurationSeconds);
                episodePenalized = true;
                return true;
            }

            float refreshed = PenalizedHosts.TryGetValue(hostOwnerId, out HostPenaltyEntry existing) && now < existing.ExpiresAt
                ? Math.Min(MaxStackedPenalty, Math.Max(existing.InitialPenalty, PoorQualityPenalty))
                : PoorQualityPenalty;
            PenalizedHosts[hostOwnerId] = new HostPenaltyEntry(refreshed, now + PenaltyDurationSeconds);
            return false;
        }

        internal static bool IsConnectionDegraded(ConnectionQuality quality, double rttVariance)
        {
            if (quality == ConnectionQuality.POOR)
            {
                return true;
            }

            double rttStdDevSec = Math.Sqrt(Math.Max(0.0, rttVariance));
            return rttStdDevSec >= JitterStdDevThresholdSeconds;
        }

        internal static bool IsHostKicked(string hostOwnerId, double now)
        {
            if (!IsEnabled() || string.IsNullOrEmpty(hostOwnerId))
            {
                return false;
            }

            if (!KickedHosts.TryGetValue(hostOwnerId, out double expiresAt))
            {
                return false;
            }

            if (now >= expiresAt)
            {
                KickedHosts.Remove(hostOwnerId);
                return false;
            }

            return true;
        }

        internal static float GetHostPenalty(string hostOwnerId, double now)
        {
            if (!IsEnabled() || string.IsNullOrEmpty(hostOwnerId))
            {
                return 0f;
            }

            if (!PenalizedHosts.TryGetValue(hostOwnerId, out HostPenaltyEntry entry))
            {
                return 0f;
            }

            double remainingSeconds = entry.ExpiresAt - now;
            if (remainingSeconds <= 0.0)
            {
                PenalizedHosts.Remove(hostOwnerId);
                return 0f;
            }

            double ratio = Math.Min(1.0, remainingSeconds / PenaltyDurationSeconds);
            float penalty = (float)(entry.InitialPenalty * ratio);
            if (penalty < 0f)
            {
                return 0f;
            }

            return penalty > MaxStackedPenalty ? MaxStackedPenalty : penalty;
        }

        internal static void PruneExpired(double now)
        {
            if (KickedHosts.Count > 0)
            {
                List<string> expiredKicks = null;
                foreach (KeyValuePair<string, double> kvp in KickedHosts)
                {
                    if (now >= kvp.Value)
                    {
                        if (expiredKicks == null)
                        {
                            expiredKicks = new List<string>();
                        }

                        expiredKicks.Add(kvp.Key);
                    }
                }

                if (expiredKicks != null)
                {
                    for (int i = 0; i < expiredKicks.Count; i++)
                    {
                        KickedHosts.Remove(expiredKicks[i]);
                    }
                }
            }

            if (PenalizedHosts.Count > 0)
            {
                List<string> expiredPenalties = null;
                foreach (KeyValuePair<string, HostPenaltyEntry> kvp in PenalizedHosts)
                {
                    if (now >= kvp.Value.ExpiresAt)
                    {
                        if (expiredPenalties == null)
                        {
                            expiredPenalties = new List<string>();
                        }

                        expiredPenalties.Add(kvp.Key);
                    }
                }

                if (expiredPenalties != null)
                {
                    for (int i = 0; i < expiredPenalties.Count; i++)
                    {
                        PenalizedHosts.Remove(expiredPenalties[i]);
                    }
                }
            }
        }

        private static string ResolveCurrentLobbyRemoteOwnerId()
        {
            BEosLobby currentLobby = BEosLobbyManager.CurrentLobby;
            if (currentLobby == null || !currentLobby.IsValid())
            {
                return null;
            }

            ProductUserId ownerId = currentLobby.OwnerId;
            if (ownerId == null || !ownerId.IsValid())
            {
                return null;
            }

            ProductUserId localUserId = EOSManager.Instance != null
                ? EOSManager.Instance.GetProductUserId()
                : null;
            if (localUserId != null && ownerId == localUserId)
            {
                return null;
            }

            return ownerId.ToString();
        }

        private static void StartMonitor(string hostOwnerId)
        {
            StopMonitor();
            CancellationTokenSource cts = new CancellationTokenSource();
            _monitorCts = cts;
            MonitorConnectionQualityAsync(hostOwnerId, cts).Forget();
        }

        private static void StopMonitor()
        {
            if (_monitorCts != null)
            {
                CancellationTokenSource cts = _monitorCts;
                _monitorCts = null;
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

        private static async UniTaskVoid MonitorConnectionQualityAsync(string hostOwnerId, CancellationTokenSource cts)
        {
            CancellationToken ct = cts.Token;
            try
            {
                await UniTask.WaitForSeconds(WarmupSeconds, true, PlayerLoopTiming.Update, ct, false);

                int consecutiveDegraded = 0;
                bool episodePenalized = false;
                double lastDegradedLogAt = double.MinValue;

                while (!ct.IsCancellationRequested
                    && IsEnabled()
                    && NetworkClient.active
                    && !NetworkServer.active
                    && string.Equals(_activeHostOwnerId, hostOwnerId, StringComparison.Ordinal))
                {
                    if (NetworkClient.isConnected
                        && !BNetworkManager.IsChangingScene
                        && !LoadingScreen.IsVisible
                        && !LoadingScreen.IsFadingScreenIn
                        && !LoadingScreen.IsFadingScreenOut)
                    {
                        ConnectionQuality quality = NetworkClient.connectionQuality;
                        double rttVariance = NetworkTime.rttVariance;
                        bool degraded = IsConnectionDegraded(quality, rttVariance);
                        double now = Time.realtimeSinceStartupAsDouble;

                        bool newlyPenalized = RecordPoorQualitySample(
                            hostOwnerId,
                            degraded,
                            ref consecutiveDegraded,
                            ref episodePenalized,
                            now
                        );

                        if (newlyPenalized || (degraded && episodePenalized && now - lastDegradedLogAt >= DegradedLogThrottleSeconds))
                        {
                            lastDegradedLogAt = now;
                            double rttMs = NetworkTime.rtt * 1000.0;
                            double jitterMs = Math.Sqrt(Math.Max(0.0, rttVariance)) * 1000.0;
                            Plugin.LogDebug($"Poor connection to host {hostOwnerId} (quality={quality}, rtt={rttMs:F0}ms, jitter={jitterMs:F0}ms, penalty={GetHostPenalty(hostOwnerId, now):F0} pts).");
                        }
                    }
                    else
                    {
                        consecutiveDegraded = 0;
                    }

                    await UniTask.WaitForSeconds(SampleIntervalSeconds, true, PlayerLoopTiming.Update, ct, false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError("Error in host connection quality monitor: " + ex);
            }
            finally
            {
                if (ReferenceEquals(_monitorCts, cts))
                {
                    _monitorCts = null;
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
}
