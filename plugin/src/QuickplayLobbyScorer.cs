using System;
using System.Collections.Generic;
using Epic.OnlineServices;
using Steamworks;
using Steamworks.Data;
using UnityEngine;

namespace Quickplay
{
    internal sealed class QuickplayCandidate
    {
        public BEosLobby Lobby { get; }
        public string Name { get; }
        public int CurrentPlayers { get; }
        public int MaxPlayers { get; }
        public int OpenSlots => MaxPlayers - CurrentPlayers;
        public int EstimatedPingMs { get; }
        public string PingSource { get; }
        public bool IsActiveMatch { get; }
        public int CourseProgress { get; }
        public int CourseLength { get; }
        public GameMode GameMode { get; }
        public string RulesLabel { get; }
        public bool IsProGolf { get; }
        public bool IsCustomOrDevConsole { get; }
        public bool IsRecentlyLeft { get; }
        public float Score { get; }

        public QuickplayCandidate(
            BEosLobby lobby,
            string name,
            int currentPlayers,
            int maxPlayers,
            int estimatedPingMs,
            string pingSource,
            bool isActiveMatch,
            int courseProgress,
            int courseLength,
            GameMode gameMode,
            string rulesLabel,
            bool isProGolf,
            bool isCustomOrDevConsole,
            bool isRecentlyLeft,
            float score)
        {
            Lobby = lobby;
            Name = name;
            CurrentPlayers = currentPlayers;
            MaxPlayers = maxPlayers;
            EstimatedPingMs = estimatedPingMs;
            PingSource = pingSource;
            IsActiveMatch = isActiveMatch;
            CourseProgress = courseProgress;
            CourseLength = courseLength;
            GameMode = gameMode;
            RulesLabel = rulesLabel;
            IsProGolf = isProGolf;
            IsCustomOrDevConsole = isCustomOrDevConsole;
            IsRecentlyLeft = isRecentlyLeft;
            Score = score;
        }
    }

    internal static class QuickplayLobbyScorer
    {
        internal const string DrivingRangeKey = "DrivingRange";
        private const string PresetProGolfName = nameof(MatchSetupRules.Preset.ProGolf);
        private const string PresetCustomName = nameof(MatchSetupRules.Preset.Custom);
        private const string ItemsCustomName = nameof(MatchSetupRules.ItemsPreset.Custom);
        private const float UnknownPingPenalty = 190f;
        private const int MaxSteamPingLocationLength = 512;

        private readonly struct LobbyRuleFlags
        {
            internal readonly bool IsProGolf;
            internal readonly bool IsCustomRules;
            internal readonly bool IsCustomItems;
            internal readonly bool IsDevConsole;
            internal bool IsCustomOrDevConsole => IsProGolf || IsCustomRules || IsCustomItems || IsDevConsole;

            internal LobbyRuleFlags(bool isProGolf, bool isCustomRules, bool isCustomItems, bool isDevConsole)
            {
                IsProGolf = isProGolf;
                IsCustomRules = isCustomRules;
                IsCustomItems = isCustomItems;
                IsDevConsole = isDevConsole;
            }
        }

        private static LobbyRuleFlags ReadRuleFlags(BEosLobby lobby)
        {
            string rulesPreset = GetStringAttribute(lobby, BEosLobbyManager.lobbyRulesKey, null);
            string itemsPreset = GetStringAttribute(lobby, BEosLobbyManager.lobbyItemsKey, null);
            bool isProGolf = string.Equals(rulesPreset, PresetProGolfName, StringComparison.Ordinal);
            bool isCustomRules = string.Equals(rulesPreset, PresetCustomName, StringComparison.Ordinal);
            bool isCustomItems = string.Equals(itemsPreset, ItemsCustomName, StringComparison.Ordinal);
            bool isDevConsole = GetBoolAttributeFailClosed(lobby, BEosLobbyManager.lobbyDevConsoleEnabled, false);
            return new LobbyRuleFlags(isProGolf, isCustomRules, isCustomItems, isDevConsole);
        }

        internal static List<QuickplayCandidate> RankCandidates(
            IEnumerable<BEosLobby> lobbies,
            ProductUserId localUserId,
            List<string> sanctionedCodes,
            HashSet<string> recentlyFailedLobbyIds,
            HashSet<string> recentlyLeftLobbyIds,
            out int filteredOutByConfigCount,
            out int excludedByFailureCacheCount,
            bool logResults = true)
        {
            filteredOutByConfigCount = 0;
            excludedByFailureCacheCount = 0;

            HashSet<string> sanctionedSet = sanctionedCodes != null && sanctionedCodes.Count > 0
                ? new HashSet<string>(sanctionedCodes, StringComparer.Ordinal)
                : null;

            string localTimeZone;
            bool hasLocalTimeZone = GameManager.TryGetLocalIANATimeZone(out localTimeZone);
            string localContinent = hasLocalTimeZone ? GetContinent(localTimeZone) : string.Empty;

            bool preferActiveMatches = Plugin.PreferredMatchState.Value == PreferredMatchState.ActiveMatches;
            PreferredGameMode preferredMode = Plugin.PreferredMode.Value;
            bool deprioritizeCustom = Plugin.DeprioritizeCustomLobbies.Value;
            bool classicOnly = Plugin.ClassicOnly.Value;
            bool excludeProGolf = Plugin.ExcludeProGolf.Value;
            bool excludeDevConsole = Plugin.ExcludeDevConsole.Value;
            int maxPingMs = Mathf.Clamp(Plugin.MaxPingMs.Value, 0, 500);
            int minPlayers = Mathf.Clamp(Plugin.MinPlayers.Value, 1, 16);
            bool skipFinalHole = Plugin.SkipFinalHole.Value;
            int maxCourseLength = Mathf.Clamp(Plugin.MaxCourseLength.Value, 0, 100);
            bool debugLogging = Plugin.DebugLogging != null && Plugin.DebugLogging.Value;

            List<QuickplayCandidate> candidates = new List<QuickplayCandidate>();

            foreach (BEosLobby lobby in lobbies)
            {
                if (!IsBaseEligible(lobby, localUserId, sanctionedSet, recentlyFailedLobbyIds, out int currentPlayers, out int maxPlayers, out bool excludedByFailureCache))
                {
                    if (excludedByFailureCache)
                    {
                        excludedByFailureCacheCount++;
                    }

                    continue;
                }

                if (currentPlayers < minPlayers)
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                string lobbyName = GetStringAttribute(lobby, BEosLobbyManager.lobbyNameKey, "-");
                string courseName = GetStringAttribute(lobby, BEosLobbyManager.lobbyCourseKey, DrivingRangeKey);
                int courseProgress = GetIntAttribute(lobby, BEosLobbyManager.lobbyCourseProgressKey, -1);
                int courseLength = GetIntAttribute(lobby, BEosLobbyManager.lobbyCourseLengthKey, -1);
                bool isActiveMatch = !string.Equals(courseName, DrivingRangeKey, StringComparison.Ordinal);

                if (skipFinalHole && isActiveMatch && courseLength > 0 && courseProgress >= courseLength)
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                if (maxCourseLength > 0 && courseLength > maxCourseLength)
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                GameMode gameMode = ParseGameMode(lobby);
                bool isTeams = gameMode == GameMode.Teams;

                LobbyRuleFlags ruleFlags = ReadRuleFlags(lobby);
                bool isProGolf = ruleFlags.IsProGolf;
                bool isCustomRules = ruleFlags.IsCustomRules;
                bool isCustomItems = ruleFlags.IsCustomItems;
                bool isDevConsole = ruleFlags.IsDevConsole;
                bool isCustomOrDevConsole = ruleFlags.IsCustomOrDevConsole;

                if (classicOnly && isCustomOrDevConsole)
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                if (excludeProGolf && isProGolf)
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                if (excludeDevConsole && isDevConsole)
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                int pingMs = EstimatePingMs(lobby, hasLocalTimeZone, localTimeZone, localContinent, out string pingSource);
                if (maxPingMs > 0 && (pingMs < 0 || pingMs > maxPingMs))
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                bool isRecentlyLeft = recentlyLeftLobbyIds != null && recentlyLeftLobbyIds.Contains(lobby.Id);

                string rulesLabel = string.Empty;
                if (debugLogging)
                {
                    rulesLabel = isProGolf
                        ? "ProGolf"
                        : (isCustomRules && isCustomItems)
                            ? "Custom(R+I)"
                            : isCustomRules
                                ? "Custom(R)"
                                : isCustomItems
                                    ? "Custom(I)"
                                    : "Classic";
                    if (isDevConsole)
                    {
                        rulesLabel += "+Dev";
                    }
                }

                float score = ComputeScore(
                    pingMs,
                    currentPlayers,
                    maxPlayers,
                    isActiveMatch,
                    courseProgress,
                    courseLength,
                    isTeams,
                    isProGolf,
                    isCustomRules,
                    isCustomItems,
                    isDevConsole,
                    isRecentlyLeft,
                    preferActiveMatches,
                    preferredMode,
                    deprioritizeCustom
                );

                candidates.Add(new QuickplayCandidate(
                    lobby,
                    lobbyName,
                    currentPlayers,
                    maxPlayers,
                    pingMs,
                    pingSource,
                    isActiveMatch,
                    courseProgress,
                    courseLength,
                    gameMode,
                    rulesLabel,
                    isProGolf,
                    isCustomOrDevConsole,
                    isRecentlyLeft,
                    score
                ));
            }

            candidates.Sort(CompareCandidates);
            if (logResults)
            {
                LogRankedCandidates(candidates, filteredOutByConfigCount);
            }

            return candidates;
        }

        internal static void SortAndLogCandidates(List<QuickplayCandidate> candidates, int filteredOutByConfigCount)
        {
            if (candidates == null)
            {
                return;
            }

            candidates.Sort(CompareCandidates);
            LogRankedCandidates(candidates, filteredOutByConfigCount);
        }

        private static void LogRankedCandidates(List<QuickplayCandidate> candidates, int filteredOutByConfigCount)
        {
            if (Plugin.DebugLogging == null || !Plugin.DebugLogging.Value)
            {
                return;
            }

            string filterNote = filteredOutByConfigCount > 0 ? $" ({filteredOutByConfigCount} filtered out by config)" : string.Empty;
            Plugin.LogDebug($"Ranked {candidates.Count} eligible public lobbies{filterNote}:");
            int logLimit = Math.Min(candidates.Count, 8);
            for (int i = 0; i < logLimit; i++)
            {
                QuickplayCandidate c = candidates[i];
                string modeLabel = c.GameMode == GameMode.Teams ? "Teams" : "FFA";
                Plugin.LogDebug($"  #{i + 1} score={c.Score:F1} ping={c.EstimatedPingMs}ms({c.PingSource}) players={c.CurrentPlayers}/{c.MaxPlayers} active={c.IsActiveMatch} ({c.CourseProgress}/{c.CourseLength}) mode={c.RulesLabel}/{modeLabel} recentLeft={c.IsRecentlyLeft} name=\"{c.Name}\" id={c.Lobby.Id}");
            }
        }

        internal static bool IsFreshJoinedLobbyStillValid(BEosLobby lobby, out string rejectReason)
        {
            if (lobby == null || !lobby.IsValid())
            {
                rejectReason = "joined lobby is invalid";
                return false;
            }

            if (GetBoolAttributeFailClosed(lobby, BEosLobbyManager.lobbyPasswordRequiredKey, false))
            {
                rejectReason = "lobby now requires a password";
                return false;
            }

            int visibility = GetIntAttribute(lobby, BEosLobbyManager.lobbyVisibilityKey, (int)LobbyMode.Public);
            if (visibility != (int)LobbyMode.Public)
            {
                rejectReason = $"lobby visibility changed to {(LobbyMode)visibility}";
                return false;
            }

            // Re-validate hard rule/cheat filters against fresh EOS attributes to prevent stale-index bypasses.
            LobbyRuleFlags ruleFlags = ReadRuleFlags(lobby);

            if (Plugin.ClassicOnly != null && Plugin.ClassicOnly.Value && ruleFlags.IsCustomOrDevConsole)
            {
                rejectReason = "lobby rules/console changed and no longer match ClassicOnly";
                return false;
            }

            if (Plugin.ExcludeProGolf != null && Plugin.ExcludeProGolf.Value && ruleFlags.IsProGolf)
            {
                rejectReason = "lobby rules changed to ProGolf while ExcludeProGolf is enabled";
                return false;
            }

            if (Plugin.ExcludeDevConsole != null && Plugin.ExcludeDevConsole.Value && ruleFlags.IsDevConsole)
            {
                rejectReason = "lobby now has Console Commands enabled";
                return false;
            }

            rejectReason = null;
            return true;
        }

        private static bool IsBaseEligible(
            BEosLobby lobby,
            ProductUserId localUserId,
            HashSet<string> sanctionedSet,
            HashSet<string> recentlyFailedLobbyIds,
            out int currentPlayers,
            out int maxPlayers,
            out bool excludedByFailureCache)
        {
            currentPlayers = -1;
            maxPlayers = 0;
            excludedByFailureCache = false;

            if (lobby == null || !lobby.IsValid())
            {
                return false;
            }

            if (localUserId != null && lobby.OwnerId == localUserId)
            {
                return false;
            }

            if (GetBoolAttributeFailClosed(lobby, BEosLobbyManager.lobbyPasswordRequiredKey, false))
            {
                return false;
            }

            int visibility = GetIntAttribute(lobby, BEosLobbyManager.lobbyVisibilityKey, -1);
            if (visibility != (int)LobbyMode.Public)
            {
                return false;
            }

            if (sanctionedSet != null)
            {
                string joinCode = GetStringAttribute(lobby, BEosLobbyManager.lobbyJoinCodeKey, null);
                if (!string.IsNullOrEmpty(joinCode) && sanctionedSet.Contains(joinCode))
                {
                    return false;
                }
            }

            maxPlayers = lobby.MaxMembers > (uint)int.MaxValue ? int.MaxValue : (int)lobby.MaxMembers;
            currentPlayers = GetIntAttribute(lobby, BEosLobbyManager.lobbyPlayerCountKey, -1);
            if (maxPlayers <= 1 || currentPlayers <= 0 || currentPlayers >= maxPlayers)
            {
                return false;
            }

            // Check failure cache last among base checks so ExcludedByFailureCacheCount only reflects
            // otherwise-joinable lobbies that were skipped solely due to the 30s failure cache.
            if (recentlyFailedLobbyIds != null && recentlyFailedLobbyIds.Contains(lobby.Id))
            {
                excludedByFailureCache = true;
                return false;
            }

            return true;
        }

        private static GameMode ParseGameMode(BEosLobby lobby)
        {
            string rawMode = GetStringAttribute(lobby, BEosLobbyManager.lobbyGameModeKey, null);
            if (string.IsNullOrEmpty(rawMode))
            {
                return GameMode.FreeForAll;
            }

            // Avoid Substring/Enum.TryParse allocations for the two vanilla game modes ("FreeForAll...", "Teams...").
            if (rawMode.StartsWith("Teams", StringComparison.Ordinal)
                && (rawMode.Length == 5 || rawMode[5] == '_'))
            {
                return GameMode.Teams;
            }

            if (rawMode.StartsWith("FreeForAll", StringComparison.Ordinal)
                && (rawMode.Length == 10 || rawMode[10] == '_'))
            {
                return GameMode.FreeForAll;
            }

            int underscore = rawMode.IndexOf('_');
            string modeToken = underscore > 0 ? rawMode.Substring(0, underscore) : rawMode;
            if (Enum.TryParse<GameMode>(modeToken, out GameMode parsed))
            {
                return parsed;
            }

            return GameMode.FreeForAll;
        }

        private static float ComputeScore(
            int pingMs,
            int currentPlayers,
            int maxPlayers,
            bool isActiveMatch,
            int courseProgress,
            int courseLength,
            bool isTeams,
            bool isProGolf,
            bool isCustomRules,
            bool isCustomItems,
            bool isDevConsole,
            bool isRecentlyLeft,
            bool preferActiveMatches,
            PreferredGameMode preferredMode,
            bool deprioritizeCustom)
        {
            float score = 1000f;

            // 1. Soft latency scoring (no hard cutoff; steeper penalty as ping climbs).
            if (pingMs < 0)
            {
                // Equivalent to ~165ms when neither Steam SDR nor timezone was available.
                score -= UnknownPingPenalty;
            }
            else if (pingMs <= 60)
            {
                score -= pingMs * 0.5f;
            }
            else if (pingMs <= 150)
            {
                score -= 30f + (pingMs - 60) * 1.4f;
            }
            else
            {
                score -= 156f + (pingMs - 150) * 2.2f;
            }

            // 2. Match state: prioritize actively playing lobbies over Driving Range lobbies.
            if (preferActiveMatches)
            {
                if (isActiveMatch)
                {
                    score += 110f;

                    // Slight bonus for earlier holes so the player gets more play before returning to Driving Range.
                    if (courseProgress > 0 && courseLength > 0)
                    {
                        float progressRatio = (float)courseProgress / (float)courseLength;
                        if (progressRatio <= 0.6f)
                        {
                            score += 20f;
                        }
                        else if (courseProgress >= courseLength)
                        {
                            score -= 45f;
                        }
                    }
                }
            }

            // 3. Population & join headroom: prefer populated games over solo lobbies while gently avoiding last-slot races.
            //    1p = -60, 2-8p = +45..+81 (+6/player), 9-16p = +84..+105 (+3/player),
            //    17+p = +120 (flat +15 mega-lobby boost above the 16-player cap).
            int openSlots = maxPlayers - currentPlayers;
            if (currentPlayers >= 2)
            {
                int baseTierPlayers = Math.Min(currentPlayers, 8) - 2;
                int highTierPlayers = Math.Max(0, Math.Min(currentPlayers, 16) - 8);
                score += 45f + baseTierPlayers * 6f + highTierPlayers * 3f;

                if (currentPlayers > 16)
                {
                    score += 15f;
                }
            }
            else
            {
                score -= 60f;
            }

            if (openSlots >= 2)
            {
                score += 6f;
            }
            else if (openSlots == 1 && maxPlayers > 2)
            {
                score -= 8f;
            }

            // 4. Game mode & rule preset ordering:
            //    When PreferredMode == FreeForAll: Classic FFA (0) > Classic Teams (-25) > Custom/Pro Golf FFA (-50/-65) > Custom/Pro Golf Teams (-75/-90)
            //    When PreferredMode == Teams:      Classic Teams (0) > Classic FFA (-25) > Custom/Pro Golf Teams (-50/-65) > Custom/Pro Golf FFA (-75/-90)
            //    When PreferredMode == Any:        no mode bias (0)
            //    Dev console stacks an additional -60 on top.
            if (preferredMode == PreferredGameMode.FreeForAll && isTeams)
            {
                score -= 25f;
            }
            else if (preferredMode == PreferredGameMode.Teams && !isTeams)
            {
                score -= 25f;
            }

            if (deprioritizeCustom)
            {
                if (isProGolf)
                {
                    score -= 50f;
                }
                else if (isCustomRules && isCustomItems)
                {
                    score -= 65f;
                }
                else if (isCustomRules || isCustomItems)
                {
                    score -= 50f;
                }

                if (isDevConsole)
                {
                    score -= 60f;
                }
            }

            // 5. Heavy soft penalty for lobbies the player just left so Quickplay puts them into a fresh lobby
            //    whenever another one is available, while still keeping it as a fallback if nothing else is online.
            if (isRecentlyLeft)
            {
                score -= 500f;
            }

            return score;
        }

        private static int CompareCandidates(QuickplayCandidate a, QuickplayCandidate b)
        {
            int scoreCmp = b.Score.CompareTo(a.Score);
            if (scoreCmp != 0)
            {
                return scoreCmp;
            }

            int pingA = a.EstimatedPingMs >= 0 ? a.EstimatedPingMs : int.MaxValue;
            int pingB = b.EstimatedPingMs >= 0 ? b.EstimatedPingMs : int.MaxValue;
            int pingCmp = pingA.CompareTo(pingB);
            if (pingCmp != 0)
            {
                return pingCmp;
            }

            int playerCmp = b.CurrentPlayers.CompareTo(a.CurrentPlayers);
            if (playerCmp != 0)
            {
                return playerCmp;
            }

            return string.CompareOrdinal(a.Lobby.Id, b.Lobby.Id);
        }

        private static int EstimatePingMs(
            BEosLobby lobby,
            bool hasLocalTimeZone,
            string localTimeZone,
            string localContinent,
            out string pingSource)
        {
            string steamPingStr = GetStringAttribute(lobby, BEosLobbyManager.lobbySteamHostLocationKey, null);
            if (!string.IsNullOrEmpty(steamPingStr)
                && steamPingStr.Length <= MaxSteamPingLocationLength
                && SteamClient.IsValid)
            {
                try
                {
                    NetPingLocation? location = NetPingLocation.TryParseFromString(steamPingStr);
                    if (location.HasValue)
                    {
                        int estimated = SteamNetworkingUtils.EstimatePingTo(location.Value);
                        if (estimated >= 0)
                        {
                            pingSource = "SDR";
                            return estimated;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Plugin.LogDebug($"Steam SDR ping estimate failed for lobby {lobby.Id}: {ex.Message}");
                }
            }

            if (hasLocalTimeZone)
            {
                string hostTimeZone = GetStringAttribute(lobby, BEosLobbyManager.lobbyTimeZoneKey, null);
                if (!string.IsNullOrEmpty(hostTimeZone))
                {
                    pingSource = "TZ";
                    if (string.Equals(localTimeZone, hostTimeZone, StringComparison.Ordinal))
                    {
                        return 50;
                    }

                    if (string.Equals(localContinent, GetContinent(hostTimeZone), StringComparison.Ordinal))
                    {
                        return 150;
                    }

                    return 300;
                }
            }

            pingSource = "none";
            return -1;
        }

        private static string GetContinent(string timeZone)
        {
            if (string.IsNullOrEmpty(timeZone))
            {
                return string.Empty;
            }

            if (timeZone.Contains("UTC"))
            {
                return "Europe";
            }

            if (timeZone.StartsWith("Etc/", StringComparison.Ordinal))
            {
                return timeZone;
            }

            int slash = timeZone.IndexOf('/');
            return slash > 0 ? timeZone.Substring(0, slash) : timeZone;
        }

        internal static string GetStringAttribute(BEosLobby lobby, string key, string fallback)
        {
            BEosAttribute attr;
            if (lobby != null && lobby.Attributes.TryGetValue(key, out attr))
            {
                if (attr != null && attr.Type == AttributeType.String && attr.StringValue != null)
                {
                    return attr.StringValue;
                }
            }

            return fallback;
        }

        internal static int GetIntAttribute(BEosLobby lobby, string key, int fallback)
        {
            BEosAttribute attr;
            if (lobby != null && lobby.Attributes.TryGetValue(key, out attr))
            {
                if (attr != null && attr.Type == AttributeType.Int64)
                {
                    long value = attr.LongValue;
                    if (value > int.MaxValue)
                    {
                        return int.MaxValue;
                    }

                    if (value < int.MinValue)
                    {
                        return int.MinValue;
                    }

                    return (int)value;
                }
            }

            return fallback;
        }

        /// <summary>
        /// Fail-closed boolean attribute reader for security/filter gates (e.g. PASSWORD_REQUIRED, GAME_DEVCONSOLE):
        /// if the key exists with an unexpected EOS attribute type, returns true instead of silently falling back to false.
        /// </summary>
        internal static bool GetBoolAttributeFailClosed(BEosLobby lobby, string key, bool missingFallback)
        {
            BEosAttribute attr;
            if (lobby != null && lobby.Attributes.TryGetValue(key, out attr))
            {
                if (attr == null || attr.Type != AttributeType.Boolean)
                {
                    return true;
                }

                return attr.BoolValue;
            }

            return missingFallback;
        }
    }
}
