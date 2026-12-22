using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;
using Steamworks;

namespace Quickplay
{
    internal static class QuickplayBlockedHosts
    {
        private const float ExternalAccountLookupTimeoutSeconds = 2.0f;

        internal readonly struct BlockedHostSnapshot
        {
            internal readonly HashSet<string> BlockedEosIds;
            internal readonly HashSet<ulong> BlockedSteamIds;

            internal bool HasAny =>
                (BlockedEosIds != null && BlockedEosIds.Count > 0)
                || (BlockedSteamIds != null && BlockedSteamIds.Count > 0);

            internal BlockedHostSnapshot(HashSet<string> blockedEosIds, HashSet<ulong> blockedSteamIds)
            {
                BlockedEosIds = blockedEosIds;
                BlockedSteamIds = blockedSteamIds;
            }
        }

        internal static bool IsEnabled => Plugin.ExcludeBlockedHosts != null && Plugin.ExcludeBlockedHosts.Value;

        internal static bool IsSteamRelationshipBlocked(Relationship relationship)
        {
            return relationship == Relationship.Blocked
                || relationship == Relationship.Ignored
                || relationship == Relationship.IgnoredFriend;
        }

        internal static bool IsBlockedByEosId(string ownerId, HashSet<string> blockedEosIds)
        {
            return !string.IsNullOrEmpty(ownerId)
                && blockedEosIds != null
                && blockedEosIds.Count > 0
                && blockedEosIds.Contains(ownerId);
        }

        internal static bool IsBlockedBySteamId(ulong steamId, HashSet<ulong> blockedSteamIds)
        {
            return steamId != 0
                && blockedSteamIds != null
                && blockedSteamIds.Count > 0
                && blockedSteamIds.Contains(steamId);
        }

        internal static BlockedHostSnapshot CaptureSnapshot()
        {
            if (!IsEnabled)
            {
                return default;
            }

            return new BlockedHostSnapshot(GetBlockedEosIds(), GetBlockedSteamIds());
        }

        internal static bool IsOwnerBlockedFromCache(ProductUserId ownerId, BlockedHostSnapshot snapshot)
        {
            if (ownerId == null || !ownerId.IsValid())
            {
                return false;
            }

            if (snapshot.BlockedEosIds != null && snapshot.BlockedEosIds.Count > 0)
            {
                string ownerStr = ownerId.ToString();
                if (IsBlockedByEosId(ownerStr, snapshot.BlockedEosIds))
                {
                    return true;
                }
            }

            if (BEosLobbyManager.externalAccountInfoPerProductUserId != null
                && BEosLobbyManager.externalAccountInfoPerProductUserId.TryGetValue(ownerId, out ExternalAccountInfo cachedInfo))
            {
                if (IsSteamExternalAccountBlocked(cachedInfo, snapshot.BlockedSteamIds))
                {
                    return true;
                }
            }

            return false;
        }

        internal static async UniTask<bool> IsJoinedHostBlockedAsync(ProductUserId joinedOwner, CancellationToken cancellationToken)
        {
            if (!IsEnabled || joinedOwner == null || !joinedOwner.IsValid())
            {
                return false;
            }

            HashSet<string> blockedEosIds = GetBlockedEosIds();
            if (IsBlockedByEosId(joinedOwner.ToString(), blockedEosIds))
            {
                return true;
            }

            bool steamValid;
            try
            {
                steamValid = SteamClient.IsValid;
            }
            catch (Exception)
            {
                steamValid = false;
            }

            if (!steamValid)
            {
                return false;
            }

            HashSet<ulong> blockedSteamIds = GetBlockedSteamIds();

            try
            {
                if (BEosLobbyManager.TryGetExternalAccountInfoFor(joinedOwner, out ExternalAccountInfo info))
                {
                    return IsSteamExternalAccountBlocked(info, blockedSteamIds);
                }

                UniTaskCompletionSource<bool> tcs = new UniTaskCompletionSource<bool>();
                Action<ProductUserId> handler = retrievedId =>
                {
                    if (retrievedId == joinedOwner)
                    {
                        tcs.TrySetResult(true);
                    }
                };

                BEosLobbyManager.ExternalAccountInfoRetrieved += handler;
                try
                {
                    // Re-check cache after subscribing in case the lookup completed before subscription.
                    if (BEosLobbyManager.externalAccountInfoPerProductUserId != null
                        && BEosLobbyManager.externalAccountInfoPerProductUserId.TryGetValue(joinedOwner, out info))
                    {
                        return IsSteamExternalAccountBlocked(info, blockedSteamIds);
                    }

                    UniTask timeoutTask = UniTask.WaitForSeconds(
                        ExternalAccountLookupTimeoutSeconds,
                        true,
                        PlayerLoopTiming.Update,
                        cancellationToken,
                        false
                    );
                    var (hasResult, _) = await UniTask.WhenAny(tcs.Task, timeoutTask);
                    if (!hasResult)
                    {
                        Plugin.LogDebug("Host external account lookup timed out during block-list check; proceeding cautiously.");
                        return false;
                    }
                }
                finally
                {
                    BEosLobbyManager.ExternalAccountInfoRetrieved -= handler;
                }

                if (BEosLobbyManager.externalAccountInfoPerProductUserId != null
                    && BEosLobbyManager.externalAccountInfoPerProductUserId.TryGetValue(joinedOwner, out info))
                {
                    return IsSteamExternalAccountBlocked(info, blockedSteamIds);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Plugin.LogDebug("Host block-list check skipped due to error: " + ex.Message);
            }

            return false;
        }

        private static HashSet<string> GetBlockedEosIds()
        {
            try
            {
                List<PlayerRelationshipManager.EosBlockedPlayer> list = PlayerRelationshipManager.eosBlockList;
                if (list == null || list.Count == 0)
                {
                    return null;
                }

                HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < list.Count; i++)
                {
                    ProductUserId puid = list[i].productUserId;
                    if (puid != null && puid.IsValid())
                    {
                        string idStr = puid.ToString();
                        if (!string.IsNullOrEmpty(idStr))
                        {
                            ids.Add(idStr);
                        }
                    }
                }

                return ids.Count > 0 ? ids : null;
            }
            catch (Exception ex)
            {
                Plugin.LogDebug("Could not read Super Battle Golf EOS block list: " + ex.Message);
                return null;
            }
        }

        private static HashSet<ulong> GetBlockedSteamIds()
        {
            try
            {
                if (!SteamClient.IsValid)
                {
                    return null;
                }

                HashSet<ulong> ids = null;
                foreach (Friend blocked in SteamFriends.GetBlocked())
                {
                    ulong steamId = blocked.Id.Value;
                    if (steamId != 0)
                    {
                        if (ids == null)
                        {
                            ids = new HashSet<ulong>();
                        }

                        ids.Add(steamId);
                    }
                }

                return ids;
            }
            catch (Exception ex)
            {
                Plugin.LogDebug("Could not read Steam block list: " + ex.Message);
                return null;
            }
        }

        private static bool IsSteamExternalAccountBlocked(ExternalAccountInfo info, HashSet<ulong> blockedSteamIds)
        {
            if (info.AccountIdType != ExternalAccountType.Steam || string.IsNullOrEmpty(info.AccountId))
            {
                return false;
            }

            if (!ulong.TryParse(info.AccountId, out ulong steamId) || steamId == 0)
            {
                return false;
            }

            if (IsBlockedBySteamId(steamId, blockedSteamIds))
            {
                return true;
            }

            try
            {
                if (SteamClient.IsValid)
                {
                    Friend friend = new Friend(steamId);
                    return IsSteamRelationshipBlocked(friend.Relationship);
                }
            }
            catch (Exception)
            {
            }

            return false;
        }
    }
}
