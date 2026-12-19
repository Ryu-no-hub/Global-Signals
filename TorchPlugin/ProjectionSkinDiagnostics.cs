using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.World;
using Shared.Logging;
using VRage.Network;
using VRage.Utils;
using VRageMath;

namespace TorchPlugin
{
    // One synchronous BuildInternal call covers both the projector and the grid.
    // Keep diagnostic state independent of the ownership patches.
    internal static class ProjectionSkinDiagnostics
    {
        internal const long GridId = 115878029101214498;
        [ThreadStatic] internal static Sample Current;
        private static IPluginLogger log;
        private static readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        private static long minute;

        internal sealed class Sample
        {
            internal long Projector, Owner, Builder, ScopeOwner;
            internal bool Local, GridRequest, BuildCalled, Placed;
            internal ulong Sender;
            internal Vector3I Source, Destination;
            internal string Subtype, Projected, Requested, Accepted, Actual;
            internal int DlcChecks, DlcRestored, DlcDenied;
        }

        internal static void Start(IPluginLogger logger)
        {
            log = logger;
            counts.Clear();
            log.Info($"ProjectionSkinTrace enabled grid={GridId} torchScopeRegistered={ProjectionOwnerScope.Registered}");
        }

        internal static void Stop() => log = null;

        internal static void Begin(MyProjectorBase projector, Vector3I position, long owner, long builder)
        {
            Current = null;
            try
            {
                if (log == null || projector.CubeGrid?.EntityId != GridId) return;
                var block = projector.ProjectedGrid?.GetCubeBlock(position);
                Current = new Sample
                {
                    Projector = projector.EntityId, Source = position, Owner = owner, Builder = builder,
                    Local = MyEventContext.Current.IsLocallyInvoked,
                    Subtype = block?.BlockDefinition?.Id.SubtypeName ?? "missing",
                    Projected = block == null ? "missing" : Skin(block.SkinSubtypeId)
                };
            }
            catch (Exception e) { ReportError(e); }
        }

        internal static string Skin(MyStringHash id) => id == MyStringHash.NullOrEmpty ? "empty" : id.String;

        internal static void End(Sample previous, bool completed)
        {
            var sample = Current;
            Current = previous;
            if (sample == null || log == null) return;
            try { Write(sample, completed); }
            catch (Exception e) { ReportError(e); }
        }

        internal static void MissingScope(Vector3I destination, MyStringHash requested, long owner, ulong sender)
        {
            if (log == null || !Allow("missing-projector-scope")) return;
            log.Info($"ProjectionSkinTrace grid={GridId} outcome=missing-projector-scope " +
                $"destination={destination} requested={Skin(requested)} owner={owner} sender={sender}");
        }

        private static bool Allow(string key)
        {
            lock (counts)
            {
                long now = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
                if (now != minute)
                {
                    minute = now;
                    counts.Clear();
                }
                counts.TryGetValue(key, out int n);
                if (n >= 3) return false;
                counts[key] = n + 1;
                return true;
            }
        }

        internal static void ReportError(Exception e)
        {
            try
            {
                if (Allow("error")) log?.Warning(e, "ProjectionSkinTrace observation failed");
            }
            catch (Exception) { /* A logging failure must never interrupt construction. */ }
        }

        private static void Write(Sample s, bool completed)
        {
            var steam = MySession.Static?.Players?.TryGetSteamId(s.Owner) ?? 0;
            var server = MyMultiplayer.Static;
            string status = steam == 0 || server == null ? "unknown" :
                server.Members.Contains(steam) ? "online" : "offline";
            string outcome = !completed ? "exception" :
                !s.GridRequest ? "no-grid-request" : !s.BuildCalled ? "no-build" :
                !s.Placed ? "no-block" : s.Projected == "missing" || s.Projected == "empty" ? "no-source-skin" :
                s.Requested != s.Projected ? "projector-change" : s.Accepted != s.Requested ? "grid-change" :
                s.Actual != s.Accepted ? "placement-change" : "preserved";
            if (!Allow(status + outcome)) return;
            log.Info($"ProjectionSkinTrace grid={GridId} projector={s.Projector} builder={s.Builder} " +
                $"owner={s.Owner} scopeOwner={s.ScopeOwner} steam={steam} status={status} local={s.Local} sender={s.Sender} " +
                $"block={s.Subtype} source={s.Source} destination={s.Destination} " +
                $"projected={s.Projected} requested={s.Requested ?? "-"} accepted={s.Accepted ?? "-"} " +
                $"actual={s.Actual ?? "-"} dlcChecks={s.DlcChecks} dlcRestored={s.DlcRestored} dlcDenied={s.DlcDenied} " +
                $"outcome={outcome}");
        }
    }

    [HarmonyPatch(typeof(MyCubeGrid), "BuildBlockRequestInternal")]
    internal static class ProjectionGridRequestTrace
    {
        [HarmonyPrefix]
        private static void Prefix(MyCubeGrid __instance, MyCubeGrid.MyBlockVisuals __0,
            MyCubeGrid.MyBlockLocation __1, long __5, ulong __6, bool __7)
        {
            if (!__7 || __instance.EntityId != ProjectionSkinDiagnostics.GridId) return;
            try
            {
                var s = ProjectionSkinDiagnostics.Current;
                if (s == null)
                {
                    ProjectionSkinDiagnostics.MissingScope(__1.Min, __0.SkinId, __5, __6);
                    return;
                }
                s.GridRequest = true;
                s.ScopeOwner = ProjectionOwnerScope.Owner;
                s.Sender = __6;
                s.Destination = __1.Min;
                s.Requested = ProjectionSkinDiagnostics.Skin(__0.SkinId);
            }
            catch (Exception e) { ProjectionSkinDiagnostics.ReportError(e); }
        }
    }

    [HarmonyPatch(typeof(MyCubeGrid), "BuildBlockSuccess")]
    internal static class ProjectionPlacementTrace
    {
        [HarmonyPostfix]
        private static void Postfix(MyCubeGrid __instance, MyStringHash __1,
            MyCubeGrid.MyBlockLocation __2, MySlimBlock __result)
        {
            var s = ProjectionSkinDiagnostics.Current;
            if (s == null || !s.GridRequest || __instance.EntityId != ProjectionSkinDiagnostics.GridId ||
                s.Destination != __2.Min) return;
            try
            {
                s.BuildCalled = true;
                s.Accepted = ProjectionSkinDiagnostics.Skin(__1);
                s.Placed = __result != null;
                if (s.Placed) s.Actual = ProjectionSkinDiagnostics.Skin(__result.SkinSubtypeId);
            }
            catch (Exception e) { ProjectionSkinDiagnostics.ReportError(e); }
        }
    }
}
