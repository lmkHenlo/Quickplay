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

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.lmkhenlo.quickplay";
        public const string PluginName = "Quickplay";
        public const string PluginVersion = "0.2.0";

        private const string SectionGeneral = "1. General";
        private const string SectionPreferences = "2. Preferences";
        private const string SectionFilters = "3. Filters";
        private const string SectionAutoRequeue = "4. Auto-Requeue";
        private const string SectionAdvanced = "5. Advanced";

        private static readonly PropertyInfo OrphanedEntriesProperty =
            AccessTools.Property(typeof(ConfigFile), "OrphanedEntries");

        internal static ManualLogSource Log { get; private set; }

        internal static ConfigEntry<bool> Enabled { get; private set; }
        internal static ConfigEntry<PreferredGameMode> PreferredMode { get; private set; }
        internal static ConfigEntry<bool> PreferActiveMatches { get; private set; }
        internal static ConfigEntry<bool> DeprioritizeCustomLobbies { get; private set; }
        internal static ConfigEntry<int> RecentlyLeftCooldownSeconds { get; private set; }
        internal static ConfigEntry<bool> ClassicOnly { get; private set; }
        internal static ConfigEntry<bool> ExcludeProGolf { get; private set; }
        internal static ConfigEntry<bool> ExcludeDevConsole { get; private set; }
        internal static ConfigEntry<int> MaxPingMs { get; private set; }
        internal static ConfigEntry<int> MinPlayers { get; private set; }
        internal static ConfigEntry<int> MaxCourseLength { get; private set; }
        internal static ConfigEntry<bool> SkipFinalHole { get; private set; }
        internal static ConfigEntry<bool> LocalRegionOnly { get; private set; }
        internal static ConfigEntry<bool> AutoRequeueAfterMatch { get; private set; }
        internal static ConfigEntry<bool> AutoRequeueOnTimeout { get; private set; }
        internal static ConfigEntry<int> AutoRequeueDelaySeconds { get; private set; }
        internal static ConfigEntry<int> MaxFallbackAttempts { get; private set; }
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

            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
        }

        private void BindAndMigrateConfig()
        {
            bool previousSaveOnSet = Config.SaveOnConfigSet;
            Config.SaveOnConfigSet = false;
            bool needsSave = false;

            try
            {
                Dictionary<ConfigDefinition, string> orphans = GetOrphanedEntries(Config);
                HashSet<ConfigDefinition> existingOnDisk = orphans != null && orphans.Count > 0
                    ? new HashSet<ConfigDefinition>(orphans.Keys)
                    : null;

                // 1. General
                Enabled = Config.Bind(
                    SectionGeneral,
                    "Enabled",
                    true,
                    "Master toggle for Quickplay (main menu button, pause menu button, and auto-requeue). Disabling updates live; re-enabling after a disabled startup applies on the next scene load."
                );

                // 2. Preferences
                PreferredMode = Config.Bind(
                    SectionPreferences,
                    "PreferredMode",
                    PreferredGameMode.FreeForAll,
                    "Game mode to prioritize when ranking lobbies (FreeForAll, Teams, or Any for no mode preference)."
                );

                PreferActiveMatches = Config.Bind(
                    SectionPreferences,
                    "PreferActiveMatches",
                    true,
                    "Prioritize lobbies actively playing a course over lobbies waiting on the Driving Range."
                );

                DeprioritizeCustomLobbies = Config.Bind(
                    SectionPreferences,
                    "DeprioritizeCustomLobbies",
                    true,
                    "Prefer Classic lobbies over Custom, Pro Golf, custom-item, and Console Commands lobbies while still allowing them as fallbacks (ignored when ClassicOnly is true)."
                );

                RecentlyLeftCooldownSeconds = Config.Bind(
                    SectionPreferences,
                    "RecentlyLeftCooldownSeconds",
                    120,
                    new ConfigDescription(
                        "Seconds to avoid rejoining a lobby you just left so Quickplay puts you into a different room when available (0 = disabled).",
                        new AcceptableValueRange<int>(0, 600)
                    )
                );

                // 3. Filters
                ClassicOnly = Config.Bind(
                    SectionFilters,
                    "ClassicOnly",
                    false,
                    "Only join Classic lobbies, skipping all Custom, Pro Golf, custom-item, and Console Commands lobbies (overrides DeprioritizeCustomLobbies, ExcludeProGolf, and ExcludeDevConsole)."
                );

                ExcludeProGolf = Config.Bind(
                    SectionFilters,
                    "ExcludeProGolf",
                    false,
                    "Skip lobbies using the Pro Golf rules preset (ignored when ClassicOnly is true)."
                );

                ExcludeDevConsole = Config.Bind(
                    SectionFilters,
                    "ExcludeDevConsole",
                    false,
                    "Skip lobbies with Console Commands (cheats) enabled without blocking other custom lobbies (ignored when ClassicOnly is true)."
                );

                MaxPingMs = Config.Bind(
                    SectionFilters,
                    "MaxPingMs",
                    0,
                    new ConfigDescription(
                        "Maximum estimated ping in milliseconds (0 = no limit). When above 0, lobbies whose ping cannot be estimated are also skipped.",
                        new AcceptableValueRange<int>(0, 500)
                    )
                );

                MinPlayers = Config.Bind(
                    SectionFilters,
                    "MinPlayers",
                    1,
                    new ConfigDescription(
                        "Minimum number of players currently in a lobby required to join (1 allows solo lobbies).",
                        new AcceptableValueRange<int>(1, 16)
                    )
                );

                MaxCourseLength = Config.Bind(
                    SectionFilters,
                    "MaxCourseLength",
                    0,
                    new ConfigDescription(
                        "Maximum course hole count allowed across both active matches and Driving Range lobbies (0 = no limit; e.g., 18 skips marathon courses).",
                        new AcceptableValueRange<int>(0, 100)
                    )
                );

                SkipFinalHole = Config.Bind(
                    SectionFilters,
                    "SkipFinalHole",
                    false,
                    "Skip active matches that are already on their final hole."
                );

                LocalRegionOnly = Config.Bind(
                    SectionFilters,
                    "LocalRegionOnly",
                    false,
                    "Only search lobbies in your region instead of expanding worldwide when no nearby lobby is found."
                );

                // 4. Auto-Requeue
                AutoRequeueAfterMatch = Config.Bind(
                    SectionAutoRequeue,
                    "AfterMatch",
                    true,
                    "Automatically leave Quickplay lobbies and find a new match when a course ends, the host aborts mid-course, or the host closes the lobby (Quickplay lobbies only)."
                );

                AutoRequeueOnTimeout = Config.Bind(
                    SectionAutoRequeue,
                    "OnTimeout",
                    false,
                    "Also auto-requeue when disconnected from a Quickplay lobby due to a host timeout (requires AfterMatch = true; kicks remain manual)."
                );

                AutoRequeueDelaySeconds = Config.Bind(
                    SectionAutoRequeue,
                    "DelaySeconds",
                    5,
                    new ConfigDescription(
                        "Seconds to wait with a cancelable countdown before auto-requeuing when AfterMatch is enabled (0 = requeue immediately without loading the Driving Range).",
                        new AcceptableValueRange<int>(0, 15)
                    )
                );

                // 5. Advanced
                MaxFallbackAttempts = Config.Bind(
                    SectionAdvanced,
                    "MaxFallbackAttempts",
                    3,
                    new ConfigDescription(
                        "Maximum number of top-ranked lobbies Quickplay will try in a row if connecting to one fails or gets rejected.",
                        new AcceptableValueRange<int>(1, 5)
                    )
                );

                DebugLogging = Config.Bind(
                    SectionAdvanced,
                    "DebugLogging",
                    false,
                    "Log lobby discovery counts, ping estimates, candidate scores, and fallback attempts to the BepInEx log."
                );

                int migrated = MigrateLegacyConfigEntries(orphans, existingOnDisk);
                if (migrated > 0)
                {
                    Log.LogInfo($"Migrated {migrated} legacy config setting(s) to the numbered section layout.");
                }

                needsSave = migrated > 0 || !AllBoundEntriesExistedOnDisk(existingOnDisk);
            }
            finally
            {
                Config.SaveOnConfigSet = previousSaveOnSet;
                if (previousSaveOnSet && needsSave)
                {
                    Config.Save();
                }
            }
        }

        private bool AllBoundEntriesExistedOnDisk(HashSet<ConfigDefinition> existingOnDisk)
        {
            if (existingOnDisk == null || existingOnDisk.Count == 0)
            {
                return false;
            }

            foreach (ConfigDefinition def in Config.Keys)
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
                Log.LogWarning($"Could not inspect orphaned config entries for migration: {ex.Message}");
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
            if (MigrateEntry(orphans, existingOnDisk, "Matchmaking", "PreferActiveMatches", PreferActiveMatches)) migrated++;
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
                            Log.LogWarning($"Could not parse legacy boolean config entry [{oldSection}] {oldKey}='{rawValue}'; keeping default.");
                        }
                    }
                    else
                    {
                        targetEntry.SetSerializedValue(rawValue);
                    }
                }
                catch (Exception ex)
                {
                    Log.LogWarning($"Failed to migrate legacy config entry [{oldSection}] {oldKey}='{rawValue}': {ex.Message}");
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

            LocalizationSettings.SelectedLocaleChanged -= OnSelectedLocaleChanged;
            QuickplayAutoRequeue.Cleanup();
            QuickplayController.Cleanup();
            MainMenuQuickplayUI.Cleanup();
            PauseMenuQuickplayUI.Cleanup();
            _harmony?.UnpatchSelf();
        }

        private static void OnEnabledSettingChanged(object sender, System.EventArgs e)
        {
            bool enabled = Enabled != null && Enabled.Value;
            if (!enabled)
            {
                QuickplayAutoRequeue.CancelActiveCountdown("Quickplay disabled in config");
                QuickplayController.CancelActiveSession("Quickplay disabled in config");
            }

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
