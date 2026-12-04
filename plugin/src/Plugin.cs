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
        public const string PluginVersion = "0.1.1";

        internal static ManualLogSource Log { get; private set; }

        internal static ConfigEntry<bool> Enabled { get; private set; }
        internal static ConfigEntry<int> MaxFallbackAttempts { get; private set; }
        internal static ConfigEntry<bool> PreferActiveMatches { get; private set; }
        internal static ConfigEntry<PreferredGameMode> PreferredMode { get; private set; }
        internal static ConfigEntry<bool> DeprioritizeCustomLobbies { get; private set; }
        internal static ConfigEntry<bool> ClassicOnly { get; private set; }
        internal static ConfigEntry<bool> AllowProGolf { get; private set; }
        internal static ConfigEntry<bool> ExcludeDevConsole { get; private set; }
        internal static ConfigEntry<int> MaxPingMs { get; private set; }
        internal static ConfigEntry<int> MinPlayers { get; private set; }
        internal static ConfigEntry<bool> SkipFinalHole { get; private set; }
        internal static ConfigEntry<bool> LocalRegionOnly { get; private set; }
        internal static ConfigEntry<int> MaxCourseLength { get; private set; }
        internal static ConfigEntry<int> RecentlyLeftCooldownSeconds { get; private set; }
        internal static ConfigEntry<bool> AutoRequeueAfterMatch { get; private set; }
        internal static ConfigEntry<bool> AutoRequeueOnTimeout { get; private set; }
        internal static ConfigEntry<int> AutoRequeueDelaySeconds { get; private set; }
        internal static ConfigEntry<bool> DebugLogging { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;

            Enabled = Config.Bind(
                "General",
                "Enabled",
                true,
                "Enable Quickplay (main menu Quickplay button, pause menu Find new match button, and post-match auto-requeue). Toggling off updates live; enabling after a disabled startup takes effect on the next scene load."
            );

            MaxFallbackAttempts = Config.Bind(
                "Matchmaking",
                "MaxFallbackAttempts",
                3,
                new ConfigDescription(
                    "Maximum number of top-ranked public lobbies Quickplay will attempt to join sequentially if an EOS join fails, a lobby becomes locked/private or fails rule filters, a host is sanctioned, or Mirror disconnects before scene load.",
                    new AcceptableValueRange<int>(1, 5)
                )
            );

            PreferActiveMatches = Config.Bind(
                "Matchmaking",
                "PreferActiveMatches",
                true,
                "Prioritize lobbies currently playing a course over lobbies waiting on the Driving Range."
            );

            PreferredMode = Config.Bind(
                "Matchmaking",
                "PreferredMode",
                PreferredGameMode.FreeForAll,
                "Preferred game mode weighting: FreeForAll (Classic FFA > Classic Teams > Custom/Pro Golf FFA > Custom/Pro Golf Teams), Teams (prioritizes Teams over FFA), or Any (no mode bias)."
            );

            DeprioritizeCustomLobbies = Config.Bind(
                "Matchmaking",
                "DeprioritizeCustomLobbies",
                true,
                "Apply a soft scoring penalty to lobbies with Custom or Pro Golf rules, custom items, or dev console commands enabled (still joinable if no classic lobbies are available)."
            );

            ClassicOnly = Config.Bind(
                "Matchmaking",
                "ClassicOnly",
                false,
                "Hard-exclude lobbies with Custom or Pro Golf rules, custom items, or dev console commands enabled. When true, only Classic lobbies are considered."
            );

            AllowProGolf = Config.Bind(
                "Matchmaking",
                "AllowProGolf",
                true,
                "Allow joining Pro Golf preset lobbies (ignored when ClassicOnly is true)."
            );

            ExcludeDevConsole = Config.Bind(
                "Matchmaking",
                "ExcludeDevConsole",
                false,
                "Hard-exclude lobbies with Console Commands (dev console / cheats) enabled without blocking other custom lobbies."
            );

            MaxPingMs = Config.Bind(
                "Matchmaking",
                "MaxPingMs",
                0,
                new ConfigDescription(
                    "Hard maximum estimated ping in milliseconds (0 disables the hard cap and uses soft latency scoring only). When > 0, lobbies whose ping cannot be estimated are also excluded.",
                    new AcceptableValueRange<int>(0, 500)
                )
            );

            MinPlayers = Config.Bind(
                "Matchmaking",
                "MinPlayers",
                1,
                new ConfigDescription(
                    "Minimum number of current players required in a lobby to be eligible (1 allows solo lobbies with a soft penalty; higher values skip under-populated lobbies).",
                    new AcceptableValueRange<int>(1, 16)
                )
            );

            SkipFinalHole = Config.Bind(
                "Matchmaking",
                "SkipFinalHole",
                false,
                "Hard-exclude active lobbies currently on their final hole so Quickplay does not drop you into a match about to end."
            );

            LocalRegionOnly = Config.Bind(
                "Matchmaking",
                "LocalRegionOnly",
                false,
                "Only search lobbies in your local EOS region and skip the global fallback pass."
            );

            MaxCourseLength = Config.Bind(
                "Matchmaking",
                "MaxCourseLength",
                0,
                new ConfigDescription(
                    "Hard maximum configured course hole count to join, across both active matches and Driving Range lobbies (0 disables the cap; e.g., 18 excludes custom marathon courses).",
                    new AcceptableValueRange<int>(0, 100)
                )
            );

            RecentlyLeftCooldownSeconds = Config.Bind(
                "Matchmaking",
                "RecentlyLeftCooldownSeconds",
                120,
                new ConfigDescription(
                    "Seconds to heavily deprioritize a lobby you just left so Quickplay prefers putting you into a different lobby (still falls back to it if no other lobby is available; 0 disables).",
                    new AcceptableValueRange<int>(0, 600)
                )
            );

            AutoRequeueAfterMatch = Config.Bind(
                "Matchmaking",
                "AutoRequeueAfterMatch",
                true,
                "Automatically leave Quickplay lobbies and search for a new match when a course ends (returning to the Driving Range), when the host aborts a course mid-way, or when the host closes the lobby. Applies only to lobbies joined via Quickplay."
            );

            AutoRequeueOnTimeout = Config.Bind(
                "Matchmaking",
                "AutoRequeueOnTimeout",
                false,
                "Also trigger auto-requeue when disconnected from a Quickplay lobby due to a host connection timeout (requires AutoRequeueAfterMatch = true; kicks remain manual)."
            );

            AutoRequeueDelaySeconds = Config.Bind(
                "Matchmaking",
                "AutoRequeueDelaySeconds",
                5,
                new ConfigDescription(
                    "Seconds to wait with a cancelable countdown prompt before auto-requeuing (0 = exit and requeue immediately without loading the Driving Range).",
                    new AcceptableValueRange<int>(0, 15)
                )
            );

            DebugLogging = Config.Bind(
                "Debug",
                "DebugLogging",
                false,
                "Log lobby discovery counts, ping estimates, candidate scores, and fallback attempts to the BepInEx log."
            );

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
