using System;
using HarmonyLib;

namespace Quickplay
{
    [HarmonyPatch(typeof(MainMenu))]
    internal static class MainMenuPatches
    {
        private static bool _steamRelayWarmedUp;

        [HarmonyPatch("Awake")]
        [HarmonyPostfix]
        private static void AwakePostfix(MainMenu __instance)
        {
            try
            {
                // PauseMenu scene is unloaded once MainMenu loads; release managed scene wrappers immediately.
                PauseMenuQuickplayUI.ClearSceneReferences();

                if (__instance == null || !Plugin.Enabled.Value)
                {
                    return;
                }

                MainMenuQuickplayUI.Inject(__instance);
                WarmUpSteamRelayPingData();
                QuickplayAutoRequeue.OnMainMenuLoaded(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in MainMenu.Awake postfix: " + ex);
            }
        }

        [HarmonyPatch("OnDestroy")]
        [HarmonyPrefix]
        private static void OnDestroyPrefix(MainMenu __instance)
        {
            try
            {
                QuickplayAutoRequeue.CancelActiveCountdown("MainMenu destroyed");
                QuickplayController.CancelActiveSession("MainMenu destroyed");
                MainMenuQuickplayUI.ClearSceneReferences();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in MainMenu.OnDestroy prefix: " + ex);
            }
        }

        private static void WarmUpSteamRelayPingData()
        {
            if (_steamRelayWarmedUp)
            {
                return;
            }

            try
            {
                if (Steamworks.SteamClient.IsValid)
                {
                    _steamRelayWarmedUp = true;
                    if (!Steamworks.SteamNetworkingUtils.LocalPingLocation.HasValue)
                    {
                        Steamworks.SteamNetworkingUtils.InitRelayNetworkAccess();
                        Plugin.LogDebug("Initiated Steam SDR relay ping warmup on main menu load.");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.LogDebug("Steam SDR relay warmup skipped: " + ex.Message);
            }
        }
    }

    [HarmonyPatch(typeof(BNetworkManager))]
    internal static class NetworkManagerPatches
    {
        [HarmonyPatch("OnStopClient")]
        [HarmonyPrefix]
        private static void OnStopClientPrefix()
        {
            try
            {
                // Only penalize lobbies the player actually entered (not pre-scene Quickplay cancels or fallback disconnects).
                if (!QuickplayController.IsRunning
                    && !SingletonBehaviour<MainMenu>.HasInstance
                    && BEosLobbyManager.CurrentLobby != null
                    && BEosLobbyManager.CurrentLobby.IsValid())
                {
                    QuickplayController.RecordRecentlyLeftLobby(BEosLobbyManager.CurrentLobby.Id);
                }

                QuickplayHostReputation.OnClientStopped();
                QuickplayEosSession.ClearActiveMatchedLobby();
                QuickplayAutoRequeue.OnClientStopped();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in BNetworkManager.OnStopClient prefix: " + ex);
            }
        }

        [HarmonyPatch("DisplayDisconnectReasonMessage", new[] { typeof(DisconnectReason) })]
        [HarmonyPrefix]
        private static bool DisplayDisconnectReasonMessagePrefix(DisconnectReason reason)
        {
            try
            {
                if (!QuickplayController.IsRunning || reason == DisconnectReason.KickedFromLobby)
                {
                    QuickplayHostReputation.OnDisconnectReason(reason);
                }

                return QuickplayAutoRequeue.OnDisconnectReason(reason);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in BNetworkManager.DisplayDisconnectReasonMessage prefix: " + ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(CourseManager))]
    internal static class CourseManagerPatches
    {
        [HarmonyPatch("OnStartClient")]
        [HarmonyPostfix]
        private static void OnStartClientPostfix()
        {
            try
            {
                QuickplayHostReputation.OnEnteredOnlineClientSession();
                QuickplayAutoRequeue.OnCourseStartClient();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in CourseManager.OnStartClient postfix: " + ex);
            }
        }

        [HarmonyPatch("UserCode_RpcInformEndingCourse")]
        [HarmonyPrefix]
        private static bool UserCodeRpcInformEndingCoursePrefix()
        {
            try
            {
                return QuickplayAutoRequeue.OnCourseEndingRpc();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in CourseManager.UserCode_RpcInformEndingCourse prefix: " + ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(DrivingRangeManager))]
    internal static class DrivingRangeManagerPatches
    {
        [HarmonyPatch("Awake")]
        [HarmonyPostfix]
        private static void AwakePostfix()
        {
            try
            {
                QuickplayHostReputation.OnEnteredOnlineClientSession();
                QuickplayAutoRequeue.OnDrivingRangeEntered();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in DrivingRangeManager.Awake postfix: " + ex);
            }
        }
    }

    [HarmonyPatch(typeof(PauseMenu))]
    internal static class PauseMenuPatches
    {
        [HarmonyPatch("Awake")]
        [HarmonyPrefix]
        private static void AwakePrefix(PauseMenu __instance)
        {
            try
            {
                PauseMenuQuickplayUI.InjectBeforeAwake(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in PauseMenu.Awake prefix: " + ex);
            }
        }

        [HarmonyPatch("UpdateInviteButtonEnabled")]
        [HarmonyPostfix]
        private static void UpdateInviteButtonEnabledPostfix(PauseMenu __instance)
        {
            try
            {
                PauseMenuQuickplayUI.UpdateVisibility(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in PauseMenu.UpdateInviteButtonEnabled postfix: " + ex);
            }
        }

        [HarmonyPatch("OnRectTransformDimensionsChange")]
        [HarmonyPostfix]
        private static void OnRectTransformDimensionsChangePostfix()
        {
            try
            {
                PauseMenuQuickplayUI.OnDimensionsChanged();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in PauseMenu.OnRectTransformDimensionsChange postfix: " + ex);
            }
        }
    }
}
