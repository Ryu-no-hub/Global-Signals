using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Networking;
using Sandbox.Game;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.SessionComponents;
using Sandbox.Game.World;
using Shared.Logging;
using VRage.Library.Collections;
using VRage.Network;
using VRage.Utils;

namespace TorchPlugin
{
    // Only the server can supply snapshots. Never learn from a patched DLC result.
    internal static class OfflineDlcCache
    {
        private static MyMultiplayerBase server;
        private static IPluginLogger log;
        private static string path;
        private static Dictionary<ulong, HashSet<uint>> licenses;
        private static bool dirty;
        private static string skinPath;
        private static Dictionary<ulong, HashSet<string>> skins;
        private static bool skinsDirty;

        internal static void Start(string storage, IPluginLogger logger)
        {
            Stop();
            log = logger;
            path = Path.Combine(storage, "OfflineProjectionDlc.json");
            licenses = new Dictionary<ulong, HashSet<uint>>();
            try
            {
                if (File.Exists(path))
                {
                    var saved = JsonConvert.DeserializeObject<Dictionary<ulong, HashSet<uint>>>(File.ReadAllText(path));
                    if (saved == null || saved.Any(p => p.Key == 0 || p.Value == null || p.Value.Contains(0)))
                        throw new InvalidDataException("Invalid offline DLC snapshot");
                    licenses = saved;
                }
            }
            catch (Exception e)
            {
                log.Warning(e, "Offline DLC cache unreadable, starting empty");
            }

            skinPath = Path.Combine(storage, "OfflineProjectionSkins.json");
            skins = new Dictionary<ulong, HashSet<string>>();
            try
            {
                if (File.Exists(skinPath))
                {
                    var saved = JsonConvert.DeserializeObject<Dictionary<ulong, HashSet<string>>>(File.ReadAllText(skinPath));
                    if (saved == null || saved.Any(p => p.Key == 0 || p.Value == null || p.Value.Any(string.IsNullOrWhiteSpace)))
                        throw new InvalidDataException("Invalid offline skin snapshot");
                    skins = saved;
                }
            }
            catch (Exception e)
            {
                log.Warning(e, "Offline skin cache unreadable, starting empty");
            }

            server = MyMultiplayer.Static;
            if (server == null) return;
            server.ClientJoined += OnJoined;
            ProjectionSkinDiagnostics.Start(logger);
            log.Info($"Loaded offline projection DLC for {licenses.Count} accounts");
            log.Info($"Loaded offline projection skins for {skins.Count} accounts");
        }

        private static void OnJoined(ulong steamId, string name)
        {
            if (steamId == 0 || server == null) return;
            try
            {
                // Vanilla's in-memory set only adds licenses. Recheck on each join
                // so a refund can also remove a persisted entitlement.
                var owned = new HashSet<uint>();
                var service = MyGameService.GameServer;
                foreach (uint appId in MyDLCs.DLCs.Keys)
                    if (appId != 0 && service.UserHasLicenseForApp(steamId, appId))
                        owned.Add(appId);
                Replace(steamId, owned);
            }
            catch (Exception e)
            {
                Replace(steamId, new HashSet<uint>());
                log.Warning(e, "Could not verify projection DLC on join");
            }
        }

        private static void Replace(ulong steamId, HashSet<uint> owned)
        {
            if (owned.Count == 0)
                dirty |= licenses.Remove(steamId);
            else if (!licenses.TryGetValue(steamId, out var previous) || !previous.SetEquals(owned))
            {
                licenses[steamId] = owned;
                dirty = true;
            }
        }

        internal static void CaptureSkins(ulong steamId, MyHashSetDictionary<ulong, MyStringHash> inventory)
        {
            if (server == null || steamId == 0 || inventory == null) return;
            try
            {
                if (!server.Members.Contains(steamId) || !inventory.TryGet(steamId, out var verified)) return;
                // Copy the server's accepted asset IDs. A later update mutates the set in place.
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in verified)
                    if (!string.IsNullOrWhiteSpace(item.String)) ids.Add(item.String);

                if (ids.Count == 0)
                    skinsDirty |= skins.Remove(steamId);
                else if (!skins.TryGetValue(steamId, out var previous) || !previous.SetEquals(ids))
                {
                    skins[steamId] = ids;
                    skinsDirty = true;
                }
            }
            catch (Exception e)
            {
                log.Warning(e, "Could not capture verified projection skins");
            }
        }

        internal static void Flush()
        {
            Save(path, licenses, ref dirty);
            Save(skinPath, skins, ref skinsDirty);
        }

        private static void Save(string file, object snapshot, ref bool changed)
        {
            if (!changed) return;
            try
            {
                string temp = file + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(snapshot));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
                changed = false;
            }
            catch (Exception e)
            {
                log.Warning(e, $"Failed to save {file}");
            }
        }

        internal static void Stop()
        {
            ProjectionSkinDiagnostics.Stop();
            if (server != null) server.ClientJoined -= OnJoined;
            server = null;
            Flush();
            dirty = false;
            licenses = null;
            skinsDirty = false;
            skins = null;
        }

        internal static bool OwnsOffline(long owner, ulong steamId, uint appId)
        {
            return server != null && appId != 0 && licenses.TryGetValue(steamId, out var owned) &&
                   owned.Contains(appId) && IsOfflineOwner(owner, steamId);
        }

        internal static bool OwnsSkinOffline(long owner, ulong steamId, MyStringHash skin)
        {
            return server != null && skins.TryGetValue(steamId, out var owned) &&
                   owned.Contains(skin.String) && IsOfflineOwner(owner, steamId);
        }

        private static bool IsOfflineOwner(long owner, ulong steamId)
        {
            return owner != 0 && steamId != 0 &&
                   MySession.Static?.Players?.TryGetSteamId(owner) == steamId &&
                   !server.Members.Contains(steamId);
        }
    }

    // Both CheckMissingDlcs and BuildBlockRequestInternal run synchronously
    // inside BuildInternal. Restore the previous owner even on nested calls or exceptions.
    [HarmonyPatch(typeof(MyProjectorBase), "BuildInternal")]
    internal static class ProjectionOwnerScope
    {
        [ThreadStatic] internal static long Owner;

        [HarmonyPrefix]
        private static void Prefix(long __1, out long __state)
        {
            __state = Owner;
            Owner = MyEventContext.Current.IsLocallyInvoked ? __1 : 0;
        }

        [HarmonyFinalizer]
        private static void Finalizer(long __state) => Owner = __state;
    }

    [HarmonyPatch(typeof(MySessionComponentGameInventory), "UpdateClientGameInventory")]
    internal static class ProjectionInventorySnapshotPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ulong __0, MyHashSetDictionary<ulong, MyStringHash> ___m_clientAvailableItems)
            => OfflineDlcCache.CaptureSkins(__0, ___m_clientAvailableItems);
    }

    // ValidateItem still checks the asset definition's DLC after HasClientItem.
    [HarmonyPatch(typeof(MySessionComponentGameInventory), "HasClientItem")]
    internal static class OfflineProjectionSkinPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MyStringHash __0, ulong __1, ref bool __result)
        {
            if (!__result && ProjectionOwnerScope.Owner != 0)
                __result = OfflineDlcCache.OwnsSkinOffline(ProjectionOwnerScope.Owner, __1, __0);
        }
    }

    [HarmonyPatch(typeof(MySessionComponentDLC), "HasClientDLC")]
    internal static class OfflineProjectionDlcPatch
    {
        [HarmonyPostfix]
        private static void Postfix(uint __0, ulong __1, ref bool __result)
        {
            bool original = __result;
            if (!__result && ProjectionOwnerScope.Owner != 0)
                __result = OfflineDlcCache.OwnsOffline(ProjectionOwnerScope.Owner, __1, __0);
            var sample = ProjectionSkinDiagnostics.Current;
            if (sample != null)
            {
                sample.DlcChecks++;
                if (!original && __result) sample.DlcRestored++;
                if (!__result) sample.DlcDenied++;
            }
        }
    }
}
