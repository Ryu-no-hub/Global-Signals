// Compile together with OfflineDlcCache.cs, Harmony and Newtonsoft.Json.
// Only the game interfaces are simulated. Harmony patches the stand-ins below.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Networking;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.SessionComponents;
using TorchPlugin;
using VRage.Library.Collections;
using VRage.Network;
using VRage.Utils;

namespace Shared.Logging
{
    internal class IPluginLogger
    {
        public void Info(string text) { }
        public void Warning(Exception e, string text) => Console.WriteLine(text);
    }
}

namespace Sandbox.Engine.Multiplayer
{
    internal class MyMultiplayerBase
    {
        public readonly HashSet<ulong> Members = new HashSet<ulong>();
        public event Action<ulong, string> ClientJoined;
        public void Join(ulong id) { Members.Add(id); ClientJoined?.Invoke(id, "test"); }
    }

    internal static class MyMultiplayer
    {
        public static readonly MyMultiplayerBase Static = new MyMultiplayerBase();
    }
}

namespace Sandbox.Engine.Networking
{
    internal class MyGameService
    {
        public static readonly MyGameService GameServer = new MyGameService();
        public uint Licensed;
        public bool UserHasLicenseForApp(ulong id, uint app) => id == 10 && app == Licensed;
    }
}

namespace Sandbox.Game
{
    internal static class MyDLCs
    {
        public static readonly Dictionary<uint, string> DLCs =
            new Dictionary<uint, string> { [1] = "one", [2] = "two" };
    }
}

namespace Sandbox.Game.World
{
    internal class MySession
    {
        public static readonly MySession Static = new MySession();
        public MySession Players => this;
        public ulong TryGetSteamId(long owner) => owner == 1 ? 10UL : 0UL;
    }
}

namespace VRage.Network
{
    internal class MyEventContext
    {
        public static readonly MyEventContext Current = new MyEventContext();
        public bool IsLocallyInvoked = true;
    }
}

namespace Sandbox.Game.SessionComponents
{
    internal class MySessionComponentGameInventory
    {
        private readonly MyHashSetDictionary<ulong, MyStringHash> m_clientAvailableItems =
            new MyHashSetDictionary<ulong, MyStringHash>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void UpdateClientGameInventory(ulong user, string[] ids, bool accepted)
        {
            if (!accepted) return;
            var set = m_clientAvailableItems.GetOrAdd(user);
            set.Clear();
            foreach (var id in ids) set.Add(MyStringHash.GetOrCompute(id));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool HasClientItem(MyStringHash item, ulong user)
            => m_clientAvailableItems.TryGet(user, out var set) && set.Contains(item);
    }

    internal class MySessionComponentDLC
    {
        public bool Vanilla;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool HasClientDLC(uint appId, ulong user) => Vanilla;
    }
}

namespace Sandbox.Game.Entities.Blocks
{
    internal class MyProjectorBase
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool BuildInternal(int position, long owner, Func<bool> check) => check();
    }
}

internal static class OfflineDlcTests
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    public static void Main()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
        var logger = new Shared.Logging.IPluginLogger();
        var clients = MyMultiplayer.Static;
        var dlc = new MySessionComponentDLC();
        var inventory = new MySessionComponentGameInventory();
        var silver = MyStringHash.GetOrCompute("Silver_Armor");
        var other = MyStringHash.GetOrCompute("Other_Armor");
        var projector = new MyProjectorBase();
        Func<bool> owns = () => dlc.HasClientDLC(1, 10);
        Func<bool> build = () => projector.BuildInternal(0, 1, owns);
        Func<bool> hasSilver = () => inventory.HasClientItem(silver, 10);
        Func<bool> placeSilver = () => projector.BuildInternal(0, 1, () => hasSilver() && owns());
        new Harmony("offline.dlc.tests").PatchAll(typeof(OfflineDlcTests).Assembly);
        OfflineDlcCache.Start(dir, logger);
        Check(!build(), "unknown account");
        MyGameService.GameServer.Licensed = 1;
        clients.Join(10);
        Check(!build(), "online denial preserved");
        inventory.UpdateClientGameInventory(10, new[] { "Silver_Armor" }, true);
        inventory.UpdateClientGameInventory(10, new[] { "Other_Armor" }, false);
        Check(hasSilver(), "vanilla online skin");
        inventory = new MySessionComponentGameInventory();
        Check(!projector.BuildInternal(0, 1, hasSilver), "online missing skin stays denied");
        OfflineDlcCache.Flush();
        clients.Members.Clear();
        OfflineDlcCache.Stop();
        OfflineDlcCache.Start(dir, logger);
        Check(build(), "offline after restart");
        Check(placeSilver(), "offline Silver Armor passes inventory and DLC after restart");
        Check(!hasSilver(), "skin fallback excluded from ordinary placement");
        Check(!projector.BuildInternal(0, 1, () => inventory.HasClientItem(other, 10)), "rejected skin excluded");
        Check(!projector.BuildInternal(0, 2, hasSilver), "wrong skin owner");
        Check(!projector.BuildInternal(0, 1, () => inventory.HasClientItem(silver, 20)), "wrong skin account");
        Check(!projector.BuildInternal(0, 1, () => hasSilver() && dlc.HasClientDLC(2, 10)), "skin cannot grant DLC");
        Check(!owns(), "ordinary placement");
        Check(!projector.BuildInternal(0, 1, () => dlc.HasClientDLC(2, 10)), "different DLC");
        Check(!projector.BuildInternal(0, 1, () => dlc.HasClientDLC(1, 20)), "different account");
        Check(!projector.BuildInternal(0, 2, owns), "unresolved owner");
        MyEventContext.Current.IsLocallyInvoked = false;
        Check(!build(), "remote request");
        Check(!projector.BuildInternal(0, 1, hasSilver), "remote request cannot restore skin");
        MyEventContext.Current.IsLocallyInvoked = true;
        Check(projector.BuildInternal(0, 1, () => owns() && !projector.BuildInternal(0, 2, owns) && owns()), "nested requests");
        try { projector.BuildInternal(0, 1, () => throw new InvalidOperationException()); }
        catch (InvalidOperationException) { }
        Check(!owns(), "exception cleanup");
        Check(!hasSilver(), "skin scope cleared on exception");
        clients.Join(10);
        inventory.UpdateClientGameInventory(10, new[] { "Other_Armor" }, true);
        clients.Members.Clear();
        inventory = new MySessionComponentGameInventory();
        Check(!placeSilver() && build(), "replacement drops Silver Armor while retaining DLC");
        Check(projector.BuildInternal(0, 1, () => inventory.HasClientItem(other, 10)), "replacement adds new skin");
        MyGameService.GameServer.Licensed = 0;
        clients.Join(10);
        inventory.UpdateClientGameInventory(10, new string[0], true);
        clients.Members.Clear();
        OfflineDlcCache.Stop();
        OfflineDlcCache.Start(dir, logger);
        Check(!build(), "revocation persisted on unload");
        Check(!projector.BuildInternal(0, 1, () => inventory.HasClientItem(other, 10)), "empty skin inventory persisted");
        dlc.Vanilla = true;
        Check(build(), "vanilla success preserved");
        OfflineDlcCache.Stop();
        dlc.Vanilla = false;
        var path = Path.Combine(dir, "OfflineProjectionDlc.json");
        var skinPath = Path.Combine(dir, "OfflineProjectionSkins.json");
        File.WriteAllText(skinPath, "{");
        File.WriteAllText(path, "{");
        OfflineDlcCache.Start(dir, logger);
        Check(!build(), "corrupt file fails closed");
        Check(!projector.BuildInternal(0, 1, hasSilver), "corrupt skin file fails closed");
        OfflineDlcCache.Stop();
        File.Delete(path);
        File.Delete(skinPath);
        Directory.Delete(dir);
    }
}
