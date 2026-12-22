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
        public float HostPenalty { get; }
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
            float hostPenalty,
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
            HostPenalty = hostPenalty;
            Score = score;
        }
    }

    internal static class QuickplayLobbyScorer
    {
        internal const string DrivingRangeKey = "DrivingRange";
        internal const string CustomCourseKey = "HOLE_INFO_CourseName_Custom";
        private const string PresetProGolfName = nameof(MatchSetupRules.Preset.ProGolf);
        private const string PresetCustomName = nameof(MatchSetupRules.Preset.Custom);
        private const string ItemsCustomName = nameof(MatchSetupRules.ItemsPreset.Custom);
        private const float UnknownPingPenalty = 190f;
        private const float MaxScoreJitter = 5f;
        private const int MaxSteamPingLocationLength = 512;

        private static readonly System.Random JitterRandom = new System.Random();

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

            PreferredMatchState preferredMatchState = Plugin.PreferredMatchState.Value;
            PreferredGameMode preferredMode = Plugin.PreferredMode.Value;
            PreferredLobbySize preferredLobbySize = Plugin.PreferredLobbySize.Value;
            bool deprioritizeCustom = Plugin.DeprioritizeCustomLobbies.Value;
            bool strictLobbyHop = Plugin.StrictLobbyHop.Value;
            bool classicOnly = Plugin.ClassicOnly.Value;
            bool requirePreferredMode = Plugin.RequirePreferredMode != null && Plugin.RequirePreferredMode.Value;
            bool excludeProGolf = Plugin.ExcludeProGolf.Value;
            bool excludeCustomItems = Plugin.ExcludeCustomItems.Value;
            bool excludeDevConsole = Plugin.ExcludeDevConsole.Value;
            bool excludeCustomCourses = Plugin.ExcludeCustomCourses.Value;
            bool excludeBlockedHosts = QuickplayBlockedHosts.IsEnabled;
            QuickplayBlockedHosts.BlockedHostSnapshot blockedHosts = excludeBlockedHosts
                ? QuickplayBlockedHosts.CaptureSnapshot()
                : default;
            int maxPingMs = Mathf.Clamp(Plugin.MaxPingMs.Value, 0, 500);
            int minPlayers = Mathf.Clamp(Plugin.MinPlayers.Value, 1, 16);
            int maxPlayersFilter = Mathf.Clamp(Plugin.MaxPlayers.Value, 0, 64);
            bool skipFinalHole = Plugin.SkipFinalHole.Value;
            int maxMatchProgressPercent = Mathf.Clamp(Plugin.MaxMatchProgressPercent.Value, 0, 99);
            int maxCourseLength = Mathf.Clamp(Plugin.MaxCourseLength.Value, 0, 100);
            bool debugLogging = Plugin.DebugLogging != null && Plugin.DebugLogging.Value;

            if (maxPlayersFilter > 0 && maxPlayersFilter < minPlayers)
            {
                Plugin.LogDebug($"Config warning: MinPlayers ({minPlayers}) exceeds MaxPlayers ({maxPlayersFilter}); no lobbies can match both filters.");
            }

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

                if (excludeBlockedHosts && QuickplayBlockedHosts.IsOwnerBlockedFromCache(lobby.OwnerId, blockedHosts))
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                if (!PassesPlayerCountFilter(currentPlayers, minPlayers, maxPlayersFilter))
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                bool isRecentlyLeft = recentlyLeftLobbyIds != null && recentlyLeftLobbyIds.Contains(lobby.Id);
                if (strictLobbyHop && isRecentlyLeft)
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

                if (ExceedsMaxMatchProgress(isActiveMatch, courseProgress, courseLength, maxMatchProgressPercent))
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                if (maxCourseLength > 0 && courseLength > maxCourseLength)
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                if (excludeCustomCourses && isActiveMatch && string.Equals(courseName, CustomCourseKey, StringComparison.Ordinal))
                {
                    filteredOutByConfigCount++;
                    continue;
                }

                GameMode gameMode = ParseGameMode(lobby);
                if (requirePreferredMode && !MatchesPreferredMode(gameMode, preferredMode))
                {
                    filteredOutByConfigCount++;
                    continue;
                }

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

                if (excludeCustomItems && isCustomItems)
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

                float hostPenalty = QuickplayHostReputation.GetHostPenalty(lobby.OwnerId);
                float scoreJitter = NextScoreJitter();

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
                    preferredMatchState,
                    preferredMode,
                    preferredLobbySize,
                    deprioritizeCustom,
                    hostPenalty,
                    scoreJitter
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
                    hostPenalty,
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
                string hostPenNote = c.HostPenalty > 0f ? $" hostPen=-{c.HostPenalty:F0}" : string.Empty;
                Plugin.LogDebug($"  #{i + 1} score={c.Score:F1} ping={c.EstimatedPingMs}ms({c.PingSource}) players={c.CurrentPlayers}/{c.MaxPlayers} active={c.IsActiveMatch} ({c.CourseProgress}/{c.CourseLength}) mode={c.RulesLabel}/{modeLabel} recentLeft={c.IsRecentlyLeft}{hostPenNote} name=\"{c.Name}\" id={c.Lobby.Id}");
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

            if (Plugin.ExcludeCustomItems != null && Plugin.ExcludeCustomItems.Value && ruleFlags.IsCustomItems)
            {
                rejectReason = "lobby items changed to Custom while ExcludeCustomItems is enabled";
                return false;
            }

            if (Plugin.ExcludeDevConsole != null && Plugin.ExcludeDevConsole.Value && ruleFlags.IsDevConsole)
            {
                rejectReason = "lobby now has Console Commands enabled";
                return false;
            }

            if (Plugin.ExcludeCustomCourses != null && Plugin.ExcludeCustomCourses.Value)
            {
                string courseName = GetStringAttribute(lobby, BEosLobbyManager.lobbyCourseKey, DrivingRangeKey);
                if (string.Equals(courseName, CustomCourseKey, StringComparison.Ordinal))
                {
                    rejectReason = "lobby course changed to Custom while ExcludeCustomCourses is enabled";
                    return false;
                }
            }

            if (Plugin.RequirePreferredMode != null
                && Plugin.RequirePreferredMode.Value
                && Plugin.PreferredMode != null
                && !MatchesPreferredMode(ParseGameMode(lobby), Plugin.PreferredMode.Value))
            {
                rejectReason = $"lobby game mode changed and no longer matches PreferredMode ({Plugin.PreferredMode.Value})";
                return false;
            }

            rejectReason = null;
            return true;
        }

        internal static bool MatchesPreferredMode(GameMode gameMode, PreferredGameMode preferredMode)
        {
            if (preferredMode == PreferredGameMode.Teams)
            {
                return gameMode == GameMode.Teams;
            }

            if (preferredMode == PreferredGameMode.FreeForAll)
            {
                return gameMode != GameMode.Teams;
            }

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

            if (QuickplayHostReputation.IsHostKicked(lobby.OwnerId))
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

        internal static bool PassesPlayerCountFilter(int currentPlayers, int minPlayers, int maxPlayersFilter)
        {
            if (currentPlayers < minPlayers)
            {
                return false;
            }

            if (maxPlayersFilter > 0 && currentPlayers > maxPlayersFilter)
            {
                return false;
            }

            return true;
        }

        internal static bool ExceedsMaxMatchProgress(bool isActiveMatch, int courseProgress, int courseLength, int maxMatchProgressPercent)
        {
            if (maxMatchProgressPercent <= 0 || !isActiveMatch || courseLength <= 0 || courseProgress <= 0)
            {
                return false;
            }

            float completedPercent = ((courseProgress - 1) * 100f) / courseLength;
            return completedPercent >= maxMatchProgressPercent;
        }

        internal static bool MatchesPreferredLobbySize(int currentPlayers, PreferredLobbySize preferredSize)
        {
            switch (preferredSize)
            {
                case PreferredLobbySize.Small:
                    return currentPlayers >= 2 && currentPlayers <= 6;
                case PreferredLobbySize.Medium:
                    return currentPlayers >= 6 && currentPlayers <= 12;
                case PreferredLobbySize.Large:
                    return currentPlayers >= 10;
                default:
                    return true;
            }
        }

        internal static float NextScoreJitter()
        {
            return (float)(JitterRandom.NextDouble() * (MaxScoreJitter * 2.0) - MaxScoreJitter);
        }

        internal static float ComputeScore(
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
            PreferredMatchState preferredMatchState,
            PreferredGameMode preferredMode,
            PreferredLobbySize preferredLobbySize,
            bool deprioritizeCustom,
            float hostPenalty,
            float scoreJitter)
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

            // 2. Match state preference (ActiveMatches / DrivingRange / Any).
            bool isFinalHole = isActiveMatch && courseProgress > 0 && courseLength > 0 && courseProgress >= courseLength;
            if (preferredMatchState == PreferredMatchState.ActiveMatches)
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
                        else if (isFinalHole)
                        {
                            score -= 45f;
                        }
                    }
                }
            }
            else if (preferredMatchState == PreferredMatchState.DrivingRange)
            {
                if (!isActiveMatch)
                {
                    score += 110f;
                }
                else if (isFinalHole)
                {
                    score -= 45f;
                }
            }
            else
            {
                if (isFinalHole)
                {
                    score -= 30f;
                }
            }

            // 3. Population & preferred lobby size curve + open-slot headroom.
            int openSlots = maxPlayers - currentPlayers;
            score += ComputePopulationScore(currentPlayers, preferredLobbySize);

            if (openSlots >= 2)
            {
                score += 6f;
            }
            else if (openSlots == 1 && maxPlayers > 2)
            {
                score -= 8f;
            }

            // 4. Game mode & rule preset ordering.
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

            // 5. Heavy soft penalty for lobbies the player just left (when StrictLobbyHop is false).
            if (isRecentlyLeft)
            {
                score -= 500f;
            }

            // 6. Session-scoped host reputation penalty (timeouts / sustained poor connection quality).
            if (hostPenalty > 0f)
            {
                score -= hostPenalty;
            }

            // 7. Bounded near-tie score jitter (+/-5 pts) to reduce simultaneous last-slot join races.
            score += scoreJitter;

            return score;
        }

        private static float ComputePopulationScore(int currentPlayers, PreferredLobbySize preferredSize)
        {
            if (currentPlayers < 2)
            {
                return -60f;
            }

            switch (preferredSize)
            {
                case PreferredLobbySize.Small:
                    if (currentPlayers == 2) return 70f;
                    if (currentPlayers == 3) return 78f;
                    if (currentPlayers <= 6) return 85f;
                    if (currentPlayers <= 10) return 85f - (currentPlayers - 6) * 10f;
                    return 25f;

                case PreferredLobbySize.Medium:
                    if (currentPlayers <= 5) return 45f + (currentPlayers - 2) * 10f;
                    if (currentPlayers <= 12) return 90f;
                    if (currentPlayers <= 16) return 90f - (currentPlayers - 12) * 8f;
                    return 45f;

                case PreferredLobbySize.Large:
                    if (currentPlayers <= 8) return 35f + (currentPlayers - 2) * 5f;
                    if (currentPlayers <= 16) return 70f + (currentPlayers - 8) * 5f;
                    return 125f;

                default:
                    // Any: preserves 0.2.0 populated-lobby curve.
                    int baseTierPlayers = Math.Min(currentPlayers, 8) - 2;
                    int highTierPlayers = Math.Max(0, Math.Min(currentPlayers, 16) - 8);
                    float popScore = 45f + baseTierPlayers * 6f + highTierPlayers * 3f;
                    if (currentPlayers > 16)
                    {
                        popScore += 15f;
                    }

                    return popScore;
            }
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
