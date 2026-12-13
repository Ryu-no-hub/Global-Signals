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
using VRage.Network;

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
        var projector = new MyProjectorBase();
        Func<bool> owns = () => dlc.HasClientDLC(1, 10);
        Func<bool> build = () => projector.BuildInternal(0, 1, owns);
        new Harmony("offline.dlc.tests").PatchAll(typeof(OfflineDlcTests).Assembly);
        OfflineDlcCache.Start(dir, logger);
        Check(!build(), "unknown account");
        MyGameService.GameServer.Licensed = 1;
        clients.Join(10);
        Check(!build(), "online denial preserved");
        OfflineDlcCache.Flush();
        clients.Members.Clear();
        OfflineDlcCache.Stop();
        OfflineDlcCache.Start(dir, logger);
        Check(build(), "offline after restart");
        Check(!owns(), "ordinary placement");
        Check(!projector.BuildInternal(0, 1, () => dlc.HasClientDLC(2, 10)), "different DLC");
        Check(!projector.BuildInternal(0, 1, () => dlc.HasClientDLC(1, 20)), "different account");
        Check(!projector.BuildInternal(0, 2, owns), "unresolved owner");
        MyEventContext.Current.IsLocallyInvoked = false;
        Check(!build(), "remote request");
        MyEventContext.Current.IsLocallyInvoked = true;
        Check(projector.BuildInternal(0, 1, () => owns() && !projector.BuildInternal(0, 2, owns) && owns()), "nested requests");
        try { projector.BuildInternal(0, 1, () => throw new InvalidOperationException()); }
        catch (InvalidOperationException) { }
        Check(!owns(), "exception cleanup");
        MyGameService.GameServer.Licensed = 0;
        clients.Join(10);
        clients.Members.Clear();
        OfflineDlcCache.Stop();
        OfflineDlcCache.Start(dir, logger);
        Check(!build(), "revocation persisted on unload");
        dlc.Vanilla = true;
        Check(build(), "vanilla success preserved");
        OfflineDlcCache.Stop();
        dlc.Vanilla = false;
        var path = Path.Combine(dir, "OfflineProjectionDlc.json");
        File.WriteAllText(path, "{");
        OfflineDlcCache.Start(dir, logger);
        Check(!build(), "corrupt file fails closed");
        OfflineDlcCache.Stop();
        File.Delete(path);
        Directory.Delete(dir);
    }
}
