using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using Epic.OnlineServices;
using Epic.OnlineServices.Lobby;
using HarmonyLib;
using PlayEveryWare.EpicOnlineServices;
using UnityEngine;

namespace Quickplay
{
    internal readonly struct QuickplaySearchResult
    {
        public List<QuickplayCandidate> Candidates { get; }
        public int FilteredOutByConfigCount { get; }
        public int ExcludedByFailureCacheCount { get; }
        public bool UsedFailureCacheFallback { get; }
        public bool UsedPass1Only { get; }

        public QuickplaySearchResult(
            List<QuickplayCandidate> candidates,
            int filteredOutByConfigCount,
            int excludedByFailureCacheCount = 0,
            bool usedFailureCacheFallback = false,
            bool usedPass1Only = false)
        {
            Candidates = candidates ?? new List<QuickplayCandidate>();
            FilteredOutByConfigCount = filteredOutByConfigCount;
            ExcludedByFailureCacheCount = excludedByFailureCacheCount;
            UsedFailureCacheFallback = usedFailureCacheFallback;
            UsedPass1Only = usedPass1Only;
        }
    }

    internal static class QuickplayLobbySearcher
    {
        private const uint MaxResultsPerQuery = 50u;
        private const float QueryTimeoutSeconds = 8.0f;
        private const double RateLimitWindowSeconds = 60.0;
        private const int MaxQueriesPerWindow = 25;
        private const double MinDebounceSeconds = 0.5;
        private const float SteamPingReadyTimeoutSeconds = 5.0f;
        private const int SteamPingPollIntervalMs = 100;
        private const int MaxSanctionedCodesInQuery = 32;
        private const int MaxSanctionedJoinCodeLength = 32;
        private const int MaxSanctionedQueryParamLength = 512;

        private static readonly FieldInfo SanctionedLobbyCodesField =
            AccessTools.Field(typeof(LobbyBrowser), "sanctionedPublicLobbyCodes");

        private static readonly Queue<double> RecentQueryTimestamps = new Queue<double>(MaxQueriesPerWindow + 2);
        private static double _lastQueryTimestamp = double.MinValue;

        internal static List<string> GetSanctionedLobbyCodesSnapshot()
        {
            List<string> snapshot = new List<string>();
            if (SanctionedLobbyCodesField == null)
            {
                return snapshot;
            }

            List<string> codes = SanctionedLobbyCodesField.GetValue(null) as List<string>;
            if (codes != null && codes.Count > 0)
            {
                snapshot.AddRange(codes);
            }

            return snapshot;
        }

        internal static bool IsValidJoinCodeForQuery(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length > MaxSanctionedJoinCodeLength)
            {
                return false;
            }

            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c == ';' || char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    return false;
                }
            }

            return true;
        }

        internal static async UniTask<QuickplaySearchResult> SearchAndRankAsync(
            HashSet<string> recentlyFailedLobbyIds,
            HashSet<string> recentlyLeftLobbyIds,
            Action<string> onStatusChanged,
            CancellationToken cancellationToken,
            bool allowInMemoryFailureCacheRetry = true,
            bool skipPass1Regional = false)
        {
            ProductUserId localUserId = EOSManager.Instance != null
                ? EOSManager.Instance.GetProductUserId()
                : null;

            if (localUserId == null || !localUserId.IsValid())
            {
                Plugin.Log.LogWarning("EOS local product user ID is invalid; cannot search for lobbies.");
                return new QuickplaySearchResult(new List<QuickplayCandidate>(), 0);
            }

            await WaitForQueryRateLimitSlotAsync(cancellationToken, applyDebounce: !skipPass1Regional);

            Dictionary<string, BEosLobby> discoveredById = new Dictionary<string, BEosLobby>(StringComparer.Ordinal);
            List<string> sanctionedCodes = GetSanctionedLobbyCodesSnapshot();
            string localRegion;
            bool hasRegion = GameManager.TryGetRegion(out localRegion) && !string.IsNullOrEmpty(localRegion);
            bool localRegionOnly = Plugin.LocalRegionOnly != null && Plugin.LocalRegionOnly.Value;
            bool waitedForSteamPing = false;

            List<QuickplayCandidate> regionalRanked = null;
            int regionalFilteredOut = 0;
            int regionalExcludedByFailure = 0;

            // Pass 1: Local region first to minimize latency and EOS API calls.
            if (hasRegion && !skipPass1Regional)
            {
                List<LobbySearchSetParameterOptions> regionalParams = BuildBaseSearchParameters(sanctionedCodes);
                regionalParams.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyRegionKey, localRegion, ComparisonOp.Equal));

                List<BEosLobby> regionalLobbies = await ExecuteFindLobbiesAsync(regionalParams, cancellationToken);
                MergeLobbies(discoveredById, regionalLobbies);
                Plugin.LogDebug($"Pass 1 (REGION == {localRegion}) returned {regionalLobbies.Count} lobbies.");

                // Only block Pass 2 on Steam SDR warmup if Pass 1 actually has a lobby that could skip Pass 2
                // (or if LocalRegionOnly is enabled and we won't run Pass 2 at all).
                bool pass1CanPotentiallySkipPass2 = localRegionOnly || CanPass1StructurallySkipPass2(discoveredById.Values);
                if (pass1CanPotentiallySkipPass2 && !waitedForSteamPing && HasAnySteamPingLocation(discoveredById.Values))
                {
                    waitedForSteamPing = true;
                    await WaitForSteamPingLocationAsync(onStatusChanged, cancellationToken);
                }

                if (pass1CanPotentiallySkipPass2)
                {
                    regionalRanked = QuickplayLobbyScorer.RankCandidates(
                        discoveredById.Values,
                        localUserId,
                        sanctionedCodes,
                        recentlyFailedLobbyIds,
                        recentlyLeftLobbyIds,
                        out regionalFilteredOut,
                        out regionalExcludedByFailure
                    );

                    if (localRegionOnly)
                    {
                        Plugin.LogDebug($"LocalRegionOnly enabled; skipping global pass ({regionalRanked.Count} eligible regional lobbies).");
                        return FinalizeSearchResult(
                            regionalRanked,
                            regionalFilteredOut,
                            regionalExcludedByFailure,
                            discoveredById.Values,
                            localUserId,
                            sanctionedCodes,
                            recentlyLeftLobbyIds,
                            allowInMemoryFailureCacheRetry
                        );
                    }

                    if (HasStrongRegionalCandidate(regionalRanked))
                    {
                        Plugin.LogDebug($"Strong regional candidate found ({regionalRanked[0].Lobby.Id}, ping={regionalRanked[0].EstimatedPingMs}ms({regionalRanked[0].PingSource}), active={regionalRanked[0].IsActiveMatch}); skipping global pass.");
                        return new QuickplaySearchResult(
                            regionalRanked,
                            regionalFilteredOut,
                            regionalExcludedByFailure,
                            usedFailureCacheFallback: false,
                            usedPass1Only: true
                        );
                    }
                }
            }

            // Pass 2: Global fallback (non-local regions, or unfiltered if region lookup failed).
            if (waitedForSteamPing && onStatusChanged != null)
            {
                onStatusChanged(QuickplayLocalization.Get(QuickplayTextKey.Searching));
            }

            if (!skipPass1Regional)
            {
                await WaitForQueryRateLimitSlotAsync(cancellationToken, applyDebounce: false);
            }

            List<LobbySearchSetParameterOptions> fallbackParams = BuildBaseSearchParameters(sanctionedCodes);
            if (hasRegion)
            {
                fallbackParams.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyRegionKey, localRegion, ComparisonOp.Notequal));
            }

            List<BEosLobby> fallbackLobbies = await ExecuteFindLobbiesAsync(fallbackParams, cancellationToken);
            List<BEosLobby> newlyDiscovered = MergeLobbiesReturnNew(discoveredById, fallbackLobbies);
            Plugin.LogDebug($"Pass 2 ({(hasRegion ? "REGION != " + localRegion : "Global")}) returned {fallbackLobbies.Count} lobbies (total unique: {discoveredById.Count}).");

            bool sdrBecameReadyOnPass2 = false;
            if (!waitedForSteamPing && HasAnySteamPingLocation(discoveredById.Values))
            {
                bool hadSdrBefore = Steamworks.SteamClient.IsValid && Steamworks.SteamNetworkingUtils.LocalPingLocation.HasValue;
                waitedForSteamPing = true;
                await WaitForSteamPingLocationAsync(onStatusChanged, cancellationToken);
                sdrBecameReadyOnPass2 = !hadSdrBefore && Steamworks.SteamClient.IsValid && Steamworks.SteamNetworkingUtils.LocalPingLocation.HasValue;
            }

            List<QuickplayCandidate> ranked;
            int totalFilteredOut;
            int totalExcludedByFailure;

            if (regionalRanked != null && !sdrBecameReadyOnPass2)
            {
                // Reuse Pass-1 candidate evaluations and only score newly discovered Pass-2 lobbies.
                List<QuickplayCandidate> pass2Ranked = QuickplayLobbyScorer.RankCandidates(
                    newlyDiscovered,
                    localUserId,
                    sanctionedCodes,
                    recentlyFailedLobbyIds,
                    recentlyLeftLobbyIds,
                    out int pass2FilteredOut,
                    out int pass2ExcludedByFailure,
                    logResults: false
                );

                ranked = regionalRanked;
                ranked.AddRange(pass2Ranked);
                totalFilteredOut = regionalFilteredOut + pass2FilteredOut;
                totalExcludedByFailure = regionalExcludedByFailure + pass2ExcludedByFailure;
                QuickplayLobbyScorer.SortAndLogCandidates(ranked, totalFilteredOut);
            }
            else
            {
                ranked = QuickplayLobbyScorer.RankCandidates(
                    discoveredById.Values,
                    localUserId,
                    sanctionedCodes,
                    recentlyFailedLobbyIds,
                    recentlyLeftLobbyIds,
                    out totalFilteredOut,
                    out totalExcludedByFailure
                );
            }

            return FinalizeSearchResult(
                ranked,
                totalFilteredOut,
                totalExcludedByFailure,
                discoveredById.Values,
                localUserId,
                sanctionedCodes,
                recentlyLeftLobbyIds,
                allowInMemoryFailureCacheRetry
            );
        }

        private static QuickplaySearchResult FinalizeSearchResult(
            List<QuickplayCandidate> ranked,
            int filteredOutByConfigCount,
            int excludedByFailureCacheCount,
            IEnumerable<BEosLobby> allDiscoveredLobbies,
            ProductUserId localUserId,
            List<string> sanctionedCodes,
            HashSet<string> recentlyLeftLobbyIds,
            bool allowInMemoryFailureCacheRetry)
        {
            // If all eligible lobbies were excluded solely by the 30s failure cache, re-rank in memory
            // without discarding fetched lobbies or burning extra EOS network calls / cooldown waits.
            if (allowInMemoryFailureCacheRetry && ranked.Count == 0 && excludedByFailureCacheCount > 0)
            {
                Plugin.LogDebug($"All {excludedByFailureCacheCount} eligible lobby(s) were excluded by the 30s failure cache; re-ranking in memory without failure exclusions.");
                List<QuickplayCandidate> retried = QuickplayLobbyScorer.RankCandidates(
                    allDiscoveredLobbies,
                    localUserId,
                    sanctionedCodes,
                    null,
                    recentlyLeftLobbyIds,
                    out int retriedFilteredOut,
                    out _
                );
                return new QuickplaySearchResult(retried, retriedFilteredOut, excludedByFailureCacheCount, true);
            }

            return new QuickplaySearchResult(ranked, filteredOutByConfigCount, excludedByFailureCacheCount, false);
        }

        private static bool CanPass1StructurallySkipPass2(ICollection<BEosLobby> pass1Lobbies)
        {
            if (pass1Lobbies == null || pass1Lobbies.Count == 0)
            {
                return false;
            }

            PreferredMatchState matchState = Plugin.PreferredMatchState.Value;
            if (matchState == PreferredMatchState.Any)
            {
                return true;
            }

            bool wantActive = matchState == PreferredMatchState.ActiveMatches;
            foreach (BEosLobby lobby in pass1Lobbies)
            {
                string courseName = QuickplayLobbyScorer.GetStringAttribute(lobby, BEosLobbyManager.lobbyCourseKey, QuickplayLobbyScorer.DrivingRangeKey);
                bool isActive = !string.Equals(courseName, QuickplayLobbyScorer.DrivingRangeKey, StringComparison.Ordinal);
                if (isActive == wantActive)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAnySteamPingLocation(IEnumerable<BEosLobby> lobbies)
        {
            foreach (BEosLobby lobby in lobbies)
            {
                string pingStr = QuickplayLobbyScorer.GetStringAttribute(lobby, BEosLobbyManager.lobbySteamHostLocationKey, null);
                if (!string.IsNullOrEmpty(pingStr))
                {
                    return true;
                }
            }

            return false;
        }

        private static async UniTask WaitForSteamPingLocationAsync(
            Action<string> onStatusChanged,
            CancellationToken cancellationToken)
        {
            if (!Steamworks.SteamClient.IsValid || Steamworks.SteamNetworkingUtils.LocalPingLocation.HasValue)
            {
                return;
            }

            try
            {
                Steamworks.SteamNetworkingUtils.InitRelayNetworkAccess();
            }
            catch (Exception)
            {
            }

            if (onStatusChanged != null)
            {
                onStatusChanged(QuickplayLocalization.Get(QuickplayTextKey.MeasuringLatency));
            }

            Plugin.LogDebug($"Waiting up to {SteamPingReadyTimeoutSeconds:F1}s for Steam SDR ping location to initialize...");
            double startTime = Time.realtimeSinceStartupAsDouble;

            while (Steamworks.SteamClient.IsValid && !Steamworks.SteamNetworkingUtils.LocalPingLocation.HasValue)
            {
                cancellationToken.ThrowIfCancellationRequested();

                double elapsed = Time.realtimeSinceStartupAsDouble - startTime;
                if (elapsed >= SteamPingReadyTimeoutSeconds)
                {
                    Plugin.LogDebug($"Steam SDR ping location not ready after {elapsed:F2}s; proceeding with timezone ping fallback.");
                    return;
                }

                await UniTask.Delay(SteamPingPollIntervalMs, true, PlayerLoopTiming.Update, cancellationToken);
            }

            double readyElapsed = Time.realtimeSinceStartupAsDouble - startTime;
            Plugin.LogDebug($"Steam SDR ping location ready after {readyElapsed:F2}s.");
        }

        private static bool HasStrongRegionalCandidate(List<QuickplayCandidate> ranked)
        {
            if (ranked.Count == 0)
            {
                return false;
            }

            QuickplayCandidate best = ranked[0];
            if (best.IsRecentlyLeft || best.HostPenalty > 0f)
            {
                // Always check Pass 2 for a fresh, clean-reputation lobby before settling.
                return false;
            }

            if (best.CurrentPlayers < 2)
            {
                // Don't settle on a solo local room without checking adjacent regions for populated games.
                return false;
            }

            if (!QuickplayLobbyScorer.MatchesPreferredLobbySize(best.CurrentPlayers, Plugin.PreferredLobbySize.Value))
            {
                return false;
            }

            bool goodPing = best.EstimatedPingMs >= 0 && best.EstimatedPingMs <= 120;
            bool hasHeadroom = best.OpenSlots >= 2 || best.MaxPlayers <= 2;

            PreferredMatchState matchState = Plugin.PreferredMatchState.Value;
            if (matchState == PreferredMatchState.ActiveMatches && !best.IsActiveMatch)
            {
                return false;
            }

            if (matchState == PreferredMatchState.DrivingRange && best.IsActiveMatch)
            {
                return false;
            }

            if (best.IsActiveMatch && best.CourseLength > 0 && best.CourseProgress >= best.CourseLength)
            {
                // Don't settle on a match that is already on its final hole without checking Pass 2.
                return false;
            }

            PreferredGameMode preferredMode = Plugin.PreferredMode.Value;
            if (preferredMode == PreferredGameMode.Teams && best.GameMode != GameMode.Teams)
            {
                return false;
            }

            if (preferredMode == PreferredGameMode.FreeForAll && best.GameMode == GameMode.Teams)
            {
                return false;
            }

            if (Plugin.DeprioritizeCustomLobbies.Value && best.IsCustomOrDevConsole)
            {
                return false;
            }

            return goodPing && hasHeadroom;
        }

        private static async UniTask WaitForQueryRateLimitSlotAsync(CancellationToken cancellationToken, bool applyDebounce)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            while (RecentQueryTimestamps.Count > 0 && now - RecentQueryTimestamps.Peek() >= RateLimitWindowSeconds)
            {
                RecentQueryTimestamps.Dequeue();
            }

            double waitUntil = now;
            if (applyDebounce && _lastQueryTimestamp > double.MinValue)
            {
                double debounceUntil = _lastQueryTimestamp + MinDebounceSeconds;
                if (debounceUntil > waitUntil)
                {
                    waitUntil = debounceUntil;
                }
            }

            if (RecentQueryTimestamps.Count >= MaxQueriesPerWindow)
            {
                double windowSlotUntil = RecentQueryTimestamps.Peek() + RateLimitWindowSeconds;
                if (windowSlotUntil > waitUntil)
                {
                    waitUntil = windowSlotUntil;
                }
            }

            if (waitUntil > now)
            {
                float waitSeconds = (float)(waitUntil - now);
                Plugin.LogDebug($"Waiting {waitSeconds:F2}s for EOS FindLobbies rate-limit window.");
                await UniTask.WaitForSeconds(waitSeconds, true, PlayerLoopTiming.Update, cancellationToken, false);
            }
        }

        private static List<LobbySearchSetParameterOptions> BuildBaseSearchParameters(List<string> sanctionedCodes)
        {
            List<LobbySearchSetParameterOptions> parameters = new List<LobbySearchSetParameterOptions>(8);

            parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyGameVersionKey, Application.version, ComparisonOp.Equal));

            if (LobbyBrowser.CanViewCrossplayLobbies())
            {
                parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyPlatformKey, BEosLobbyManager.compatibleAccountTypesFilter, ComparisonOp.Anyof));
            }
            else
            {
                parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyCrossplayKey, false, ComparisonOp.Equal));
                ExternalAccountType localAccountType = !string.IsNullOrEmpty(BEosAuthManager.LocalUserExternalAccountInfo.AccountId)
                    ? BEosAuthManager.LocalUserExternalAccountInfo.AccountIdType
                    : (Steamworks.SteamClient.IsValid ? ExternalAccountType.Steam : BEosAuthManager.LocalUserExternalAccountInfo.AccountIdType);
                string localPlatform = ((int)localAccountType).ToString();
                parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyPlatformKey, localPlatform, ComparisonOp.Equal));
            }

            parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyNameKey, string.Empty, ComparisonOp.Notequal));
            parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyVisibilityKey, (long)LobbyMode.Public, ComparisonOp.Equal));
            parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyPasswordRequiredKey, false, ComparisonOp.Equal));

            if (sanctionedCodes != null && sanctionedCodes.Count > 0)
            {
                string sanctionedParam = BuildBoundedSanctionedCodesParam(sanctionedCodes);
                if (!string.IsNullOrEmpty(sanctionedParam))
                {
                    parameters.Add(BEosLobbyManager.GetLobbySearchParameter(BEosLobbyManager.lobbyJoinCodeKey, sanctionedParam, ComparisonOp.Notanyof));
                }
            }

            return parameters;
        }

        private static string BuildBoundedSanctionedCodesParam(List<string> sanctionedCodes)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int added = 0;
            // Take the most recent valid sanctioned codes up to safe EOS parameter length limits;
            // the full sanctionedCodes list is still enforced locally in QuickplayLobbyScorer.
            for (int i = sanctionedCodes.Count - 1; i >= 0 && added < MaxSanctionedCodesInQuery; i--)
            {
                string code = sanctionedCodes[i];
                if (!IsValidJoinCodeForQuery(code))
                {
                    continue;
                }

                int projectedLen = sb.Length + (sb.Length > 0 ? 1 : 0) + code.Length;
                if (projectedLen > MaxSanctionedQueryParamLength)
                {
                    break;
                }

                if (sb.Length > 0)
                {
                    sb.Append(';');
                }

                sb.Append(code);
                added++;
            }

            return sb.ToString();
        }

        private static async UniTask<List<BEosLobby>> ExecuteFindLobbiesAsync(
            List<LobbySearchSetParameterOptions> parameters,
            CancellationToken cancellationToken)
        {
            List<BEosLobby> results = new List<BEosLobby>();
            ProductUserId localUserId = EOSManager.Instance != null ? EOSManager.Instance.GetProductUserId() : null;
            if (localUserId == null || !localUserId.IsValid())
            {
                return results;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            _lastQueryTimestamp = now;
            RecentQueryTimestamps.Enqueue(now);

            UniTaskCompletionSource<BEosLobbySearchResult> tcs = new UniTaskCompletionSource<BEosLobbySearchResult>();

            BEosLobbyManager.FindLobbies(MaxResultsPerQuery, parameters, result =>
            {
                tcs.TrySetResult(result);
            });

            UniTask timeoutTask = UniTask.WaitForSeconds(QueryTimeoutSeconds, true, PlayerLoopTiming.Update, cancellationToken, false);
            var (hasResult, searchResult) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            cancellationToken.ThrowIfCancellationRequested();

            if (!hasResult)
            {
                Plugin.Log.LogWarning($"EOS lobby search timed out after {QueryTimeoutSeconds:F1}s.");
                return results;
            }

            if (searchResult.result == Result.Success)
            {
                searchResult.GetLobbies(ref results);
            }
            else if (searchResult.result != Result.NotFound)
            {
                Plugin.Log.LogWarning($"EOS lobby search returned result {searchResult.result}.");
            }

            return results;
        }

        private static void MergeLobbies(Dictionary<string, BEosLobby> target, List<BEosLobby> incoming)
        {
            for (int i = 0; i < incoming.Count; i++)
            {
                BEosLobby lobby = incoming[i];
                if (lobby != null && lobby.IsValid())
                {
                    target[lobby.Id] = lobby;
                }
            }
        }

        private static List<BEosLobby> MergeLobbiesReturnNew(Dictionary<string, BEosLobby> target, List<BEosLobby> incoming)
        {
            List<BEosLobby> newlyAdded = new List<BEosLobby>(incoming.Count);
            for (int i = 0; i < incoming.Count; i++)
            {
                BEosLobby lobby = incoming[i];
                if (lobby != null && lobby.IsValid() && !target.ContainsKey(lobby.Id))
                {
                    target[lobby.Id] = lobby;
                    newlyAdded.Add(lobby);
                }
            }

            return newlyAdded;
        }
    }
}
