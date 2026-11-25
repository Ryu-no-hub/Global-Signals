using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.Entities;
using VRage.ModAPI;

namespace TorchPlugin
{
    /// <summary>
    /// Guards forageable entity creation against null/invalid entity lists and ensures
    /// callers never receive a null result when the original method fails.
    /// </summary>
    [HarmonyPatch]
    public class CreateForageableEntitiesDataPatch
    {
        public static MethodBase TargetMethod() => AccessTools.DeclaredMethod(
            AccessTools.TypeByName("Sandbox.Game.WorldEnvironment.Modules.MyForageableEnvironmentProxy")
                .GetNestedType("CreateForageableEntitiesData", BindingFlags.Public | BindingFlags.NonPublic),
            "FinishEntitiesCreation");

        [HarmonyPrefix]
        private static bool Prefix(List<IMyEntity> ___m_entities, ref Dictionary<int, MyForageableEntity> __result)
        {
            if (___m_entities == null)
            {
                __result = new Dictionary<int, MyForageableEntity>();
                return false;
            }

            int skipped = ___m_entities.RemoveAll(e => !(e is MyForageableEntity));
            if (skipped > 0)
                Plugin.Instance?.Log.Warning($"Forageable guard: skipped {skipped} unspawnable forageable entr{(skipped == 1 ? "y" : "ies")}");

            return true;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, ref Dictionary<int, MyForageableEntity> __result)
        {
            if (__exception == null)
                return null;

            Plugin.Instance?.Log.Error("Forageable guard: swallowed exception in FinishEntitiesCreation: " + __exception);

            if (__result == null)
                __result = new Dictionary<int, MyForageableEntity>();

            return null;
        }
    }
}
