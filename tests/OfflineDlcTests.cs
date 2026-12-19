// Run in a separate process. Torch and Harmony patch simulated game methods.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Networking;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.SessionComponents;
using TorchPlugin;
using Torch.Managers.PatchManager;
using VRage.Library.Collections;
using VRage.Network;
using VRage.Utils;
using VRageMath;

namespace Shared.Logging
{
    internal class IPluginLogger
    {
        public readonly List<string> Lines = new List<string>();
        public void Info(string text) => Lines.Add(text);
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

namespace Sandbox.Game.Entities.Cube
{
    internal class MySlimBlock
    {
        public MyStringHash SkinSubtypeId;
        public MySlimBlock BlockDefinition => this;
        public MySlimBlock Id => this;
        public string SubtypeName => "TestBlock";
    }
}

namespace Sandbox.Game.Entities
{
    internal class MyCubeGrid
    {
        public struct MyBlockVisuals { public MyStringHash SkinId; }
        public struct MyBlockLocation { public Vector3I Min; }
        public long EntityId;
        public MySlimBlock Source;
        public MySlimBlock GetCubeBlock(Vector3I pos) => Source;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public MySlimBlock BuildBlockRequestInternal(MyBlockVisuals visuals, MyBlockLocation location,
            MyStringHash accepted, long builder, bool instant, long owner, ulong sender, bool projection)
            => BuildBlockSuccess(0, accepted, location);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private MySlimBlock BuildBlockSuccess(int color, MyStringHash skin, MyBlockLocation location)
            => new MySlimBlock { SkinSubtypeId = skin };
    }
}

namespace Sandbox.Game.Entities.Blocks
{
    internal class MyProjectorBase
    {
        public long EntityId => 13;
        public readonly MyCubeGrid CubeGrid = new MyCubeGrid();
        public readonly MyCubeGrid ProjectedGrid = new MyCubeGrid();
        private readonly Stack<Action> actions = new Stack<Action>();
        public bool Build(int position, long owner, Func<bool> check)
        {
            bool result = false;
            actions.Push(() => result = check());
            try { BuildInternal(new Vector3I(position), owner, 99, true, owner); }
            finally { actions.Pop(); }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void BuildInternal(Vector3I position, long owner, long builder, bool instant, long builtBy)
        {
            if (owner == 0) return;
            actions.Peek()();
        }
    }
}

internal static class OfflineDlcTests
{
    private static bool deny;
    private static int limitChecks;
    public static bool Limit()
    {
        limitChecks++;
        return !deny;
    }

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    public static void Main(string[] args)
    {
        string torch = Path.GetFullPath(args[0]);
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (var root in new[] { torch, Path.Combine(torch, "DedicatedServer64") })
            {
                var path = Path.Combine(root, file);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        Run();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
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
        Func<bool> build = () => projector.Build(0, 1, owns);
        Func<bool> hasSilver = () => inventory.HasClientItem(silver, 10);
        Func<bool> placeSilver = () => projector.Build(0, 1, () => hasSilver() && owns());
        foreach (var t in typeof(PatchManager).Assembly.GetTypes())
            if (t.Namespace?.StartsWith("Torch.Managers.PatchManager") == true)
                Torch.Utils.ReflectedManager.Process(t);
        var manager = new PatchManager(null);
        var target = typeof(MyProjectorBase).GetMethod("BuildInternal", BindingFlags.NonPublic | BindingFlags.Instance);
        manager.GetPattern(target).Prefixes.Add(typeof(OfflineDlcTests).GetMethod(nameof(Limit)));
        ProjectionOwnerScope.Patch(manager.AcquireContext());
        new Harmony("offline.dlc.tests").PatchAll(typeof(OfflineDlcTests).Assembly);
        manager.Commit();
        Check(ProjectionOwnerScope.Registered && manager.GetPattern(target).Transpilers.Count == 1,
            "shared Torch projector registration");
        OfflineDlcCache.Start(dir, logger);
        deny = true;
        bool called = false;
        projector.Build(0, 1, () => called = true);
        Check(limitChecks == 1 && !called && ProjectionOwnerScope.Owner == 0, "Torch limit refusal skips placement");
        deny = false;
        Check(!projector.Build(0, 0, () => true) && ProjectionOwnerScope.Owner == 0, "early return cleanup");
        Check(!build(), "unknown account");
        MyGameService.GameServer.Licensed = 1;
        clients.Join(10);
        Check(!build(), "online denial preserved");
        inventory.UpdateClientGameInventory(10, new[] { "Silver_Armor" }, true);
        inventory.UpdateClientGameInventory(10, new[] { "Other_Armor" }, false);
        Check(hasSilver(), "vanilla online skin");
        inventory = new MySessionComponentGameInventory();
        Check(!projector.Build(0, 1, hasSilver), "online missing skin stays denied");
        OfflineDlcCache.Flush();
        clients.Members.Clear();
        OfflineDlcCache.Stop();
        OfflineDlcCache.Start(dir, logger);
        Check(build(), "offline after restart");
        Check(placeSilver(), "offline Silver Armor passes inventory and DLC after restart");
        Check(!logger.Lines.Exists(s => s.Contains("outcome=")), "unrelated grid excluded");
        projector.CubeGrid.EntityId = ProjectionSkinDiagnostics.GridId;
        projector.CubeGrid.BuildBlockRequestInternal(default, default, silver, 99, true, 1, 10, true);
        Check(logger.Lines.Exists(s => s.Contains("outcome=missing-projector-scope")),
            "grid reports missing projector scope independently");
        projector.ProjectedGrid.Source = new MySlimBlock { SkinSubtypeId = silver };
        Func<MyStringHash, MyStringHash, bool> trace = (request, accepted) =>
            projector.Build(0, 1, () => owns() && projector.CubeGrid.BuildBlockRequestInternal(
                new MyCubeGrid.MyBlockVisuals { SkinId = request },
                new MyCubeGrid.MyBlockLocation { Min = new Vector3I(3) },
                accepted, 99, true, 1, 10, true).SkinSubtypeId == accepted);
        Check(trace(silver, silver) && logger.Lines.Exists(s => s.Contains("outcome=preserved") &&
            s.Contains("status=offline") && s.Contains("dlcChecks=1") && s.Contains("actual=Silver_Armor") &&
            s.Contains("scopeOwner=1") && s.Contains("dlcRestored=1")),
            "trace preserved skin and DLC check");
        Check(trace(default, default) && logger.Lines.Exists(s => s.Contains("outcome=projector-change")),
            "trace projector skin loss");
        Check(trace(silver, default) && logger.Lines.Exists(s => s.Contains("outcome=grid-change")),
            "trace grid skin loss");
        for (int i = 0; i < 10; i++) trace(silver, silver);
        Check(logger.Lines.FindAll(s => s.Contains("outcome=preserved")).Count <= 6, "rate limited across at most two minutes");
        Check(!hasSilver(), "skin fallback excluded from ordinary placement");
        Check(!projector.Build(0, 1, () => inventory.HasClientItem(other, 10)), "rejected skin excluded");
        Check(!projector.Build(0, 2, hasSilver), "wrong skin owner");
        Check(!projector.Build(0, 1, () => inventory.HasClientItem(silver, 20)), "wrong skin account");
        Check(!projector.Build(0, 1, () => hasSilver() && dlc.HasClientDLC(2, 10)), "skin cannot grant DLC");
        Check(!owns(), "ordinary placement");
        Check(!projector.Build(0, 1, () => dlc.HasClientDLC(2, 10)), "different DLC");
        Check(!projector.Build(0, 1, () => dlc.HasClientDLC(1, 20)), "different account");
        Check(!projector.Build(0, 2, owns), "unresolved owner");
        MyEventContext.Current.IsLocallyInvoked = false;
        Check(!build(), "remote request");
        Check(!projector.Build(0, 1, hasSilver), "remote request cannot restore skin");
        MyEventContext.Current.IsLocallyInvoked = true;
        Check(projector.Build(0, 1, () => owns() && !projector.Build(0, 2, owns) && owns()), "nested requests");
        Check(projector.Build(0, 1, () =>
        {
            var outer = ProjectionSkinDiagnostics.Current;
            try { projector.Build(0, 2, () => throw new InvalidOperationException()); }
            catch (InvalidOperationException)
            {
                return outer != null && outer == ProjectionSkinDiagnostics.Current && owns() && hasSilver();
            }
            return false;
        }), "nested exception restores outer owner and trace");
        bool propagated = false;
        try { projector.Build(0, 1, () => throw new InvalidOperationException()); }
        catch (InvalidOperationException) { propagated = true; }
        Check(propagated, "exception propagated");
        Check(!owns(), "exception cleanup");
        Check(ProjectionSkinDiagnostics.Current == null && logger.Lines.Exists(s => s.Contains("outcome=exception")),
            "trace exception cleanup");
        Check(!hasSilver(), "skin scope cleared on exception");
        clients.Join(10);
        inventory.UpdateClientGameInventory(10, new[] { "Other_Armor" }, true);
        clients.Members.Clear();
        inventory = new MySessionComponentGameInventory();
        Check(!placeSilver() && build(), "replacement drops Silver Armor while retaining DLC");
        Check(projector.Build(0, 1, () => inventory.HasClientItem(other, 10)), "replacement adds new skin");
        MyGameService.GameServer.Licensed = 0;
        clients.Join(10);
        inventory.UpdateClientGameInventory(10, new string[0], true);
        clients.Members.Clear();
        OfflineDlcCache.Stop();
        OfflineDlcCache.Start(dir, logger);
        Check(!build(), "revocation persisted on unload");
        Check(!projector.Build(0, 1, () => inventory.HasClientItem(other, 10)), "empty skin inventory persisted");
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
        Check(!projector.Build(0, 1, hasSilver), "corrupt skin file fails closed");
        OfflineDlcCache.Stop();
        File.Delete(path);
        File.Delete(skinPath);
        Directory.Delete(dir);
    }
}
