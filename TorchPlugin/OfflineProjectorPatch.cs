using System;
using System.Collections.Generic;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Blocks;
using SpaceEngineers.Game.Entities.Blocks;
using VRage.Game.Entity;
using VRageMath;

namespace TorchPlugin
{
    // Keep the vanilla grace period. Only intercept its last tick, before
    // UpdateAfterSimulation can deactivate the clipboard and lose its bounds.
    [HarmonyPatch(typeof(MyProjectorBase), nameof(MyProjectorBase.UpdateAfterSimulation))]
    internal static class OfflineProjectorPatch
    {
        private static bool warned;

        [HarmonyPrefix]
        private static void Prefix(MyProjectorBase __instance, bool ___m_tierCanProject,
            ref int ___m_projectionTimer, int ___m_remainingBlocks)
        {
            if (___m_tierCanProject || ___m_projectionTimer != 1 || ___m_remainingBlocks <= 0)
                return;
            try
            {
                if (!__instance.Enabled || !__instance.IsWorking || __instance.CubeGrid.IsPreview)
                    return;
                var projected = __instance.ProjectedGrid;
                if (projected == null || projected.MarkedForClose)
                    return;
                var center = projected.PositionComp.WorldAABB.Center;
                if (HasNearbyWelder(center))
                    ___m_projectionTimer += 300; // Recheck in five simulation seconds.
            }
            catch (Exception e)
            {
                // Leave the original timeout intact if the world is unloading.
                if (warned) return;
                warned = true;
                NLog.LogManager.GetCurrentClassLogger().Warn(e, "Offline projector proximity check failed");
            }
        }

        private static bool HasNearbyWelder(Vector3D center)
        {
            var bounds = new BoundingSphereD(center, 130);
            var entities = new List<MyEntity>();
            MyGamePruningStructure.GetAllTopMostEntitiesInSphere(ref bounds, entities);
            foreach (var entity in entities)
            {
                var grid = entity as MyCubeGrid;
                if (grid == null || grid.IsPreview || grid.MarkedForClose || grid.Physics == null)
                    continue;
                foreach (var welder in grid.GetFatBlocks<MyShipWelder>())
                {
                    if (welder.MarkedForClose) continue;
                    if (InRange(welder.BlockDefinition.Id.SubtypeName, welder.PositionComp.GetPosition(), center))
                        return true;
                }
            }
            return false;
        }

        internal static bool InRange(string subtype, Vector3D position, Vector3D center)
        {
            // Arcturus Nano limits per axis: offset 50 + half-width 25 m.
            // Small grid limits are ceil(50/3) + ceil(50/3)/2 = 25.5 m.
            double extent;
            switch (subtype)
            {
                case "SELtdLargeNanobotBuildAndRepairSystem": extent = 75; break;
                case "SELtdSmallNanobotBuildAndRepairSystem": extent = 25.5; break;
                default: return false;
            }
            return Vector3D.DistanceSquared(position, center) <= 3 * extent * extent;
        }
    }
}
