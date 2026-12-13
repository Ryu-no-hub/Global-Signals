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
using VRage.Network;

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

            server = MyMultiplayer.Static;
            if (server == null) return;
            server.ClientJoined += OnJoined;
            log.Info($"Loaded offline projection DLC for {licenses.Count} accounts");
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

        internal static void Flush()
        {
            if (!dirty) return;
            try
            {
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(licenses));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                dirty = false;
            }
            catch (Exception e)
            {
                log.Warning(e, "Failed to save offline projection DLC");
            }
        }

        internal static void Stop()
        {
            if (server != null) server.ClientJoined -= OnJoined;
            server = null;
            Flush();
            dirty = false;
            licenses = null;
        }

        internal static bool OwnsOffline(long owner, ulong steamId, uint appId)
        {
            return server != null && owner != 0 && steamId != 0 && appId != 0 &&
                   licenses.TryGetValue(steamId, out var owned) && owned.Contains(appId) &&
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

    [HarmonyPatch(typeof(MySessionComponentDLC), "HasClientDLC")]
    internal static class OfflineProjectionDlcPatch
    {
        [HarmonyPostfix]
        private static void Postfix(uint __0, ulong __1, ref bool __result)
        {
            if (!__result && ProjectionOwnerScope.Owner != 0)
                __result = OfflineDlcCache.OwnsOffline(ProjectionOwnerScope.Owner, __1, __0);
        }
    }
}
