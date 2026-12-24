using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using VRageMath;

internal static class OfflineProjectorTests
{
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var file = new AssemblyName(e.Name).Name + ".dll";
            foreach (var root in new[] { args[0], Path.Combine(args[0], "DedicatedServer64"),
                                         Path.Combine(args[0], "Plugins", "GlobalMechanics") })
            {
                var path = Path.Combine(root, file);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        Run(args[0], args[1]);
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string torch, string dll)
    {
        var game = Assembly.LoadFrom(Path.Combine(torch, @"DedicatedServer64\Sandbox.Game.dll"));
        var projector = game.GetType("Sandbox.Game.Entities.Blocks.MyProjectorBase", true);
        var plugin = Assembly.LoadFrom(Path.GetFullPath(dll));
        var patch = plugin.GetType("TorchPlugin.OfflineProjectorPatch", true);
        var harmony = new Harmony("offline.projector.test");
        var patched = harmony.CreateClassProcessor(patch).Patch();
        var target = projector.GetMethod("UpdateAfterSimulation");
        if (patched.Count != 1 || !Harmony.GetPatchInfo(target).Owners.Contains(harmony.Id))
            throw new Exception("Failed to patch projector");
        var range = (Func<string, Vector3D, Vector3D, bool>)Delegate.CreateDelegate(
            typeof(Func<string, Vector3D, Vector3D, bool>), AccessTools.Method(patch, "InRange"));
        var center = new Vector3D(111900, 198280, 5773310);
        foreach (var size in new[] { "Large", "Small" })
        {
            var id = "SELtd" + size + "NanobotBuildAndRepairSystem";
            double x = size == "Large" ? 75 : 25.5;
            if (!range(id, center, center) || !range(id, center + new Vector3D(x,x,x), center)
                || range(id, center + new Vector3D(x,x,x+0.01), center))
                throw new Exception("Distance failed for " + size);
        }
        if (range("LargeShipWelder", center, center)) throw new Exception("Vanilla welder matched");
        Console.WriteLine("PASS installed projector hook, both B&R size boundaries and vanilla exclusion");
    }
}
