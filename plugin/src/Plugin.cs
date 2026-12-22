using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace Quickplay
{
    public enum PreferredGameMode
    {
        FreeForAll,
        Teams,
        Any
    }

    public enum PreferredMatchState
    {
        ActiveMatches,
        DrivingRange,
        Any
    }

    public enum PreferredLobbySize
    {
        Any,
        Small,
        Medium,
        Large
    }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.lmkhenlo.quickplay";
        public const string PluginName = "Quickplay";
        public const string PluginVersion = "1.0.0";

        private const string SectionGeneral = "1. General";
        private const string SectionPreferences = "2. Preferences";
        private const string SectionFilters = "3. Filters";
        private const string SectionAutoRequeue = "4. Auto-Requeue";
        private const string SectionAdvanced = "5. Advanced";

        private static readonly PropertyInfo OrphanedEntriesProperty =
            typeof(ConfigFile).GetProperty("OrphanedEntries", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        internal static ManualLogSource Log { get; private set; }

        internal static ConfigEntry<bool> Enabled { get; private set; }
        internal static ConfigEntry<PreferredGameMode> PreferredMode { get; private set; }
        internal static ConfigEntry<PreferredMatchState> PreferredMatchState { get; private set; }
        internal static ConfigEntry<PreferredLobbySize> PreferredLobbySize { get; private set; }
        internal static ConfigEntry<bool> DeprioritizeCustomLobbies { get; private set; }
        internal static ConfigEntry<int> RecentlyLeftCooldownSeconds { get; private set; }
        internal static ConfigEntry<bool> StrictLobbyHop { get; private set; }
        internal static ConfigEntry<bool> ClassicOnly { get; private set; }
        internal static ConfigEntry<bool> RequirePreferredMode { get; private set; }
        internal static ConfigEntry<bool> ExcludeProGolf { get; private set; }
        internal static ConfigEntry<bool> ExcludeCustomItems { get; private set; }
        internal static ConfigEntry<bool> ExcludeDevConsole { get; private set; }
        internal static ConfigEntry<bool> ExcludeCustomCourses { get; private set; }
        internal static ConfigEntry<bool> ExcludeBlockedHosts { get; private set; }
        internal static ConfigEntry<int> MaxPingMs { get; private set; }
        internal static ConfigEntry<int> MinPlayers { get; private set; }
        internal static ConfigEntry<int> MaxPlayers { get; private set; }
        internal static ConfigEntry<int> MaxCourseLength { get; private set; }
        internal static ConfigEntry<bool> SkipFinalHole { get; private set; }
        internal static ConfigEntry<int> MaxMatchProgressPercent { get; private set; }
        internal static ConfigEntry<bool> LocalRegionOnly { get; private set; }
        internal static ConfigEntry<bool> AutoRequeueAfterMatch { get; private set; }
        internal static ConfigEntry<bool> AutoRequeueOnTimeout { get; private set; }
        internal static ConfigEntry<int> AutoRequeueBelowPlayers { get; private set; }
        internal static ConfigEntry<int> AutoRequeueDelaySeconds { get; private set; }
        internal static ConfigEntry<int> MaxFallbackAttempts { get; private set; }
        internal static ConfigEntry<bool> HostReputation { get; private set; }
        internal static ConfigEntry<bool> DebugLogging { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;

            BindAndMigrateConfig();

            _harmony = new Harmony(PluginGuid);
            TryPatchAll(typeof(MainMenuPatches));
            TryPatchAll(typeof(NetworkManagerPatches));
            TryPatchAll(typeof(CourseManagerPatches));
            TryPatchAll(typeof(DrivingRangeManagerPatches));
            TryPatchAll(typeof(PauseMenuPatches));

            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
            Enabled.SettingChanged += OnEnabledSettingChanged;
            HostReputation.SettingChanged += OnHostReputationSettingChanged;

            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
        }

        private void BindAndMigrateConfig()
        {
            BindAndMigrateConfigFor(Config);
        }

        internal static void BindAndMigrateConfigFor(ConfigFile config)
        {
            bool previousSaveOnSet = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            bool needsSave = false;

            try
            {
                Dictionary<ConfigDefinition, string> orphans = GetOrphanedEntries(config);
                HashSet<ConfigDefinition> existingOnDisk = orphans != null && orphans.Count > 0
                    ? new HashSet<ConfigDefinition>(orphans.Keys)
                    : null;

                // 1. General
                Enabled = config.Bind(
                    SectionGeneral,
                    "Enabled",
                    true,
                    "Master toggle for Quickplay (main menu button, pause menu button, and auto-requeue). Disabling updates live; re-enabling after a disabled startup applies on the next scene load."
                );

                // 2. Preferences
                PreferredMode = config.Bind(
                    SectionPreferences,
                    "PreferredMode",
                    PreferredGameMode.FreeForAll,
                    "Game mode to prioritize when ranking lobbies (FreeForAll, Teams, or Any for no mode preference)."
                );

                PreferredMatchState = config.Bind(
                    SectionPreferences,
                    "PreferredMatchState",
                    global::Quickplay.PreferredMatchState.ActiveMatches,
                    "Match state to prioritize when ranking lobbies (ActiveMatches favors live courses, DrivingRange favors pre-course lobbies, Any treats both equally)."
                );

                PreferredLobbySize = config.Bind(
                    SectionPreferences,
                    "PreferredLobbySize",
                    global::Quickplay.PreferredLobbySize.Any,
                    "Preferred player count tier when ranking lobbies (Any uses the default populated-lobby curve, Small favors 2-6p, Medium favors 6-12p, Large favors 10+p)."
                );

                DeprioritizeCustomLobbies = config.Bind(
                    SectionPreferences,
                    "DeprioritizeCustomLobbies",
                    true,
                    "Prefer Classic lobbies over Custom, Pro Golf, custom-item, and Console Commands lobbies while still allowing them as fallbacks (ignored when ClassicOnly is true)."
                );

                RecentlyLeftCooldownSeconds = config.Bind(
                    SectionPreferences,
                    "RecentlyLeftCooldownSeconds",
                    120,
                    new ConfigDescription(
                        "Seconds to avoid rejoining a lobby you just left so Quickplay puts you into a different room when available (0 = disabled).",
                        new AcceptableValueRange<int>(0, 600)
                    )
                );

                StrictLobbyHop = config.Bind(
                    SectionPreferences,
                    "StrictLobbyHop",
                    false,
                    "Hard-skip lobbies in your RecentlyLeftCooldownSeconds window instead of allowing them as a fallback when no other lobby is available."
                );

                // 3. Filters
                ClassicOnly = config.Bind(
                    SectionFilters,
                    "ClassicOnly",
                    false,
                    "Only join Classic lobbies, skipping all Custom, Pro Golf, custom-item, and Console Commands lobbies (overrides DeprioritizeCustomLobbies, ExcludeProGolf, ExcludeCustomItems, and ExcludeDevConsole; ExcludeCustomCourses remains independent)."
                );

                RequirePreferredMode = config.Bind(
                    SectionFilters,
                    "RequirePreferredMode",
                    false,
                    "Only join lobbies matching [2. Preferences] PreferredMode instead of falling back to other modes (ignored when PreferredMode is Any)."
                );

                ExcludeProGolf = config.Bind(
                    SectionFilters,
                    "ExcludeProGolf",
                    false,
                    "Skip lobbies using the Pro Golf rules preset (ignored when ClassicOnly is true)."
                );

                ExcludeCustomItems = config.Bind(
                    SectionFilters,
                    "ExcludeCustomItems",
                    false,
                    "Skip lobbies using the Custom items preset without blocking custom-rules lobbies (ignored when ClassicOnly is true)."
                );

                ExcludeDevConsole = config.Bind(
                    SectionFilters,
                    "ExcludeDevConsole",
                    false,
                    "Skip lobbies with Console Commands (cheats) enabled without blocking other custom lobbies (ignored when ClassicOnly is true)."
                );

                ExcludeCustomCourses = config.Bind(
                    SectionFilters,
                    "ExcludeCustomCourses",
                    false,
                    "Skip active matches playing a Custom course (independent of ClassicOnly)."
                );

                ExcludeBlockedHosts = config.Bind(
                    SectionFilters,
                    "ExcludeBlockedHosts",
                    false,
                    "Skip lobbies hosted by players on your Super Battle Golf or Steam block list."
                );

                MaxPingMs = config.Bind(
                    SectionFilters,
                    "MaxPingMs",
                    0,
                    new ConfigDescription(
                        "Maximum estimated ping in milliseconds (0 = no limit). When above 0, lobbies whose ping cannot be estimated are also skipped.",
                        new AcceptableValueRange<int>(0, 500)
                    )
                );

                MinPlayers = config.Bind(
                    SectionFilters,
                    "MinPlayers",
                    1,
                    new ConfigDescription(
                        "Minimum number of players currently in a lobby required to join (1 allows solo lobbies).",
                        new AcceptableValueRange<int>(1, 16)
                    )
                );

                MaxPlayers = config.Bind(
                    SectionFilters,
                    "MaxPlayers",
                    0,
                    new ConfigDescription(
                        "Maximum number of players currently in a lobby allowed to join (0 = no limit).",
                        new AcceptableValueRange<int>(0, 64)
                    )
                );

                MaxCourseLength = config.Bind(
                    SectionFilters,
                    "MaxCourseLength",
                    0,
                    new ConfigDescription(
                        "Maximum course hole count allowed across both active matches and Driving Range lobbies (0 = no limit; e.g., 18 skips marathon courses).",
                        new AcceptableValueRange<int>(0, 100)
                    )
                );

                SkipFinalHole = config.Bind(
                    SectionFilters,
                    "SkipFinalHole",
                    false,
                    "Skip active matches that are already on their final hole."
                );

                MaxMatchProgressPercent = config.Bind(
                    SectionFilters,
                    "MaxMatchProgressPercent",
                    0,
                    new ConfigDescription(
                        "Skip active matches whose completed hole percentage meets or exceeds this threshold (0 = disabled; Hole 1 is always 0% completed and never skipped).",
                        new AcceptableValueRange<int>(0, 99)
                    )
                );

                LocalRegionOnly = config.Bind(
                    SectionFilters,
                    "LocalRegionOnly",
                    false,
                    "Only search lobbies in your region instead of expanding worldwide when no nearby lobby is found."
                );

                // 4. Auto-Requeue
                AutoRequeueAfterMatch = config.Bind(
                    SectionAutoRequeue,
                    "AfterMatch",
                    true,
                    "Automatically leave Quickplay lobbies and find a new match when a course ends, the host aborts mid-course, or the host closes the lobby (Quickplay lobbies only)."
                );

                AutoRequeueOnTimeout = config.Bind(
                    SectionAutoRequeue,
                    "OnTimeout",
                    false,
                    "Also auto-requeue when disconnected from a Quickplay lobby due to a host timeout (requires AfterMatch = true; kicks remain manual)."
                );

                AutoRequeueBelowPlayers = config.Bind(
                    SectionAutoRequeue,
                    "BelowPlayers",
                    0,
                    new ConfigDescription(
                        "Auto-requeue if a Quickplay lobby drops from above this player count down to or below it (0 = disabled; active range 2-16 because live client lobbies always include the host; independent of AfterMatch).",
                        new AcceptableValueRange<int>(0, 16)
                    )
                );

                AutoRequeueDelaySeconds = config.Bind(
                    SectionAutoRequeue,
                    "DelaySeconds",
                    5,
                    new ConfigDescription(
                        "Seconds to wait with a cancelable countdown before auto-requeuing when an auto-requeue trigger fires (0 = requeue immediately).",
                        new AcceptableValueRange<int>(0, 15)
                    )
                );

                // 5. Advanced
                MaxFallbackAttempts = config.Bind(
                    SectionAdvanced,
                    "MaxFallbackAttempts",
                    3,
                    new ConfigDescription(
                        "Maximum number of top-ranked lobbies Quickplay will try in a row if connecting to one fails or gets rejected.",
                        new AcceptableValueRange<int>(1, 5)
                    )
                );

                HostReputation = config.Bind(
                    SectionAdvanced,
                    "HostReputation",
                    true,
                    "Remember kicked hosts (20 min hard skip) and penalize hosts with timeouts or sustained poor/jittery connections for the current game session."
                );

                DebugLogging = config.Bind(
                    SectionAdvanced,
                    "DebugLogging",
                    false,
                    "Log lobby discovery counts, ping estimates, candidate scores, and fallback attempts to the BepInEx log."
                );

                int migrated = MigrateLegacyConfigEntries(orphans, existingOnDisk);
                if (migrated > 0 && Log != null)
                {
                    Log.LogInfo($"Migrated {migrated} legacy config setting(s) to the current layout.");
                }

                needsSave = migrated > 0 || !AllBoundEntriesExistedOnDisk(config, existingOnDisk);
            }
            finally
            {
                config.SaveOnConfigSet = previousSaveOnSet;
                if (previousSaveOnSet && needsSave)
                {
                    config.Save();
                }
            }
        }

        private static bool AllBoundEntriesExistedOnDisk(ConfigFile config, HashSet<ConfigDefinition> existingOnDisk)
        {
            if (existingOnDisk == null || existingOnDisk.Count == 0)
            {
                return false;
            }

            foreach (ConfigDefinition def in config.Keys)
            {
                if (!existingOnDisk.Contains(def))
                {
                    return false;
                }
            }

            return true;
        }

        private static Dictionary<ConfigDefinition, string> GetOrphanedEntries(ConfigFile config)
        {
            if (config == null || OrphanedEntriesProperty == null)
            {
                return null;
            }

            try
            {
                return OrphanedEntriesProperty.GetValue(config, null) as Dictionary<ConfigDefinition, string>;
            }
            catch (Exception ex)
            {
                Log?.LogWarning($"Could not inspect orphaned config entries for migration: {ex.Message}");
                return null;
            }
        }

        private static int MigrateLegacyConfigEntries(
            Dictionary<ConfigDefinition, string> orphans,
            HashSet<ConfigDefinition> existingOnDisk)
        {
            if (orphans == null || orphans.Count == 0)
            {
                return 0;
            }

            int migrated = 0;

            if (MigrateEntry(orphans, existingOnDisk, "General", "Enabled", Enabled)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "PreferredMode", PreferredMode)) migrated++;
            migrated += MigratePreferActiveMatches(orphans, existingOnDisk);
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "DeprioritizeCustomLobbies", DeprioritizeCustomLobbies)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "RecentlyLeftCooldownSeconds", RecentlyLeftCooldownSeconds)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "ClassicOnly", ClassicOnly)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "AllowProGolf", ExcludeProGolf, invertBool: true)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "ExcludeDevConsole", ExcludeDevConsole)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "MaxPingMs", MaxPingMs)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "MinPlayers", MinPlayers)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "MaxCourseLength", MaxCourseLength)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "SkipFinalHole", SkipFinalHole)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "LocalRegionOnly", LocalRegionOnly)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "AutoRequeueAfterMatch", AutoRequeueAfterMatch)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "AutoRequeueOnTimeout", AutoRequeueOnTimeout)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "AutoRequeueDelaySeconds", AutoRequeueDelaySeconds)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "MaxFallbackAttempts", MaxFallbackAttempts)) migrated++;
            if (MigrateEntry(orphans, existingOnDisk, "Debug", "DebugLogging", DebugLogging)) migrated++;

            return migrated;
        }

        private static int MigratePreferActiveMatches(
            Dictionary<ConfigDefinition, string> orphans,
            HashSet<ConfigDefinition> existingOnDisk)
        {
            ConfigDefinition v02Def = new ConfigDefinition(SectionPreferences, "PreferActiveMatches");
            ConfigDefinition v01Def = new ConfigDefinition("Matchmaking", "PreferActiveMatches");

            bool hasV02 = orphans.TryGetValue(v02Def, out string v02Raw);
            bool hasV01 = orphans.TryGetValue(v01Def, out string v01Raw);
            if (!hasV02 && !hasV01)
            {
                return 0;
            }

            bool targetAlreadyOnDisk = existingOnDisk != null
                && existingOnDisk.Contains(PreferredMatchState.Definition);

            if (!targetAlreadyOnDisk)
            {
                string rawValue = hasV02 ? v02Raw : v01Raw;
                if (!string.IsNullOrEmpty(rawValue))
                {
                    if (bool.TryParse(rawValue.Trim(), out bool preferActive))
                    {
                        PreferredMatchState.Value = preferActive
                            ? global::Quickplay.PreferredMatchState.ActiveMatches
                            : global::Quickplay.PreferredMatchState.Any;
                    }
                    else
                    {
                        Log?.LogWarning($"Could not parse legacy PreferActiveMatches='{rawValue}'; keeping default.");
                    }
                }
            }

            int count = 0;
            if (hasV02)
            {
                orphans.Remove(v02Def);
                count++;
            }

            if (hasV01)
            {
                orphans.Remove(v01Def);
                count++;
            }

            return count;
        }

        private static bool MigrateEntry(
            Dictionary<ConfigDefinition, string> orphans,
            HashSet<ConfigDefinition> existingOnDisk,
            string oldSection,
            string oldKey,
            ConfigEntryBase targetEntry,
            bool invertBool = false)
        {
            ConfigDefinition oldDef = new ConfigDefinition(oldSection, oldKey);
            if (!orphans.TryGetValue(oldDef, out string rawValue))
            {
                return false;
            }

            bool targetAlreadyOnDisk = existingOnDisk != null
                && existingOnDisk.Contains(targetEntry.Definition);

            if (!targetAlreadyOnDisk && !string.IsNullOrEmpty(rawValue))
            {
                try
                {
                    if (invertBool && targetEntry is ConfigEntry<bool> boolTarget)
                    {
                        if (bool.TryParse(rawValue.Trim(), out bool parsedBool))
                        {
                            boolTarget.Value = !parsedBool;
                        }
                        else
                        {
                            Log?.LogWarning($"Could not parse legacy boolean config entry [{oldSection}] {oldKey}='{rawValue}'; keeping default.");
                        }
                    }
                    else
                    {
                        targetEntry.SetSerializedValue(rawValue);
                    }
                }
                catch (Exception ex)
                {
                    Log?.LogWarning($"Failed to migrate legacy config entry [{oldSection}] {oldKey}='{rawValue}': {ex.Message}");
                }
            }

            orphans.Remove(oldDef);
            return true;
        }

        private void TryPatchAll(System.Type patchType)
        {
            try
            {
                _harmony.PatchAll(patchType);
            }
            catch (System.Exception ex)
            {
                Log.LogError($"Failed to apply Harmony patches in {patchType.Name}: {ex}");
            }
        }

        private void OnDestroy()
        {
            if (Enabled != null)
            {
                Enabled.SettingChanged -= OnEnabledSettingChanged;
            }

            if (HostReputation != null)
            {
                HostReputation.SettingChanged -= OnHostReputationSettingChanged;
            }

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
            QuickplayHostReputation.Cleanup();
            QuickplayAutoRequeue.Cleanup();
            QuickplayController.Cleanup();
            MainMenuQuickplayUI.Cleanup();
            PauseMenuQuickplayUI.Cleanup();
            _harmony?.UnpatchSelf();
        }

        private static void OnHostReputationSettingChanged(object sender, System.EventArgs e)
        {
            bool enabled = (Enabled == null || Enabled.Value)
                && (HostReputation != null && HostReputation.Value);
            QuickplayHostReputation.OnConfigChanged(enabled);
        }

        private static void OnEnabledSettingChanged(object sender, System.EventArgs e)
        {
            bool enabled = Enabled != null && Enabled.Value;
            if (!enabled)
            {
                QuickplayAutoRequeue.OnPluginDisabled();
                QuickplayController.CancelActiveSession("Quickplay disabled in config");
            }

            QuickplayHostReputation.OnConfigChanged(enabled && (HostReputation == null || HostReputation.Value));
            MainMenuQuickplayUI.SetVisible(enabled);
            PauseMenuQuickplayUI.RefreshVisibilityIfActive();
        }

        private static void OnSelectedLocaleChanged(Locale locale)
        {
            QuickplayLocalization.InvalidateCache();
            MainMenuQuickplayUI.RefreshLabel();
            PauseMenuQuickplayUI.RefreshLabel();
        }

        internal static void LogDebug(string message)
        {
            if (DebugLogging != null && DebugLogging.Value && Log != null)
            {
                Log.LogInfo("[Debug] " + message);
            }
        }
    }
}
