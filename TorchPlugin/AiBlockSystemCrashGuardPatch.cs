using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.GameSystems;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace TorchPlugin
{
    /// <summary>
    /// Prevents MyAiBlockSystem.DeactivateComponent from dereferencing null or stale
    /// AI components while leaving normal component deactivation unchanged.
    /// </summary>
    [HarmonyPatch(typeof(MyAiBlockSystem), nameof(MyAiBlockSystem.DeactivateComponent))]
    public static class AiBlockSystemCrashGuardPatch
    {
        private static readonly TimeSpan DiagnosticInterval = TimeSpan.FromSeconds(10);
        private static long _lastDiagnosticTicks;

        public static MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MyAiBlockSystem), nameof(MyAiBlockSystem.DeactivateComponent));

        // Returning false disables only this guard if a game update changes its layout.
        public static bool Prepare()
        {
            try
            {
                FieldInfo componentsField = AccessTools.Field(typeof(MyAiBlockSystem), "m_activeAiComponents");
                FieldInfo gridField = AccessTools.Field(typeof(MyAiBlockSystem), "CubeGrid");
                if (GetTargetMethod() == null
                    || componentsField == null
                    || componentsField.FieldType != typeof(Dictionary<MyAiBlockType, IMyAiBlockComponent>)
                    || gridField == null
                    || gridField.FieldType != typeof(MyCubeGrid))
                {
                    Plugin.Instance?.Log.Warning("AI block crash guard: expected method or fields not found; patch disabled");
                    return false;
                }

                Plugin.Instance?.Log.Info("AI block crash guard ready");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Instance?.Log.Error(ex, "AI block crash guard: Prepare failed; patch disabled");
                return false;
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(
            IMyAiBlockComponent component,
            Dictionary<MyAiBlockType, IMyAiBlockComponent> ___m_activeAiComponents,
            MyCubeGrid ___CubeGrid)
        {
            if (component == null)
            {
                LogInvalidState("component is null", ___CubeGrid, null, null, null, false);
                return false;
            }

            if (___m_activeAiComponents == null)
            {
                LogInvalidState("active-component dictionary is null", ___CubeGrid, null, component, null, false);
                return false;
            }

            MyAiBlockType type = component.AiBlockType;
            IMyAiBlockComponent active;
            if (!___m_activeAiComponents.TryGetValue(type, out active))
                return true;

            if (active == null)
            {
                bool removed = ___m_activeAiComponents.Remove(type);
                LogInvalidState("registered component is null", ___CubeGrid, type, component, null, removed);
                return false;
            }

            var componentEntity = component.Entity;
            var activeEntity = active.Entity;
            if (componentEntity != null && activeEntity != null)
                return true;

            // Never remove a valid, different registration merely because the incoming
            // component is stale. A null or identical registration is safe to clean up.
            bool removedStaleEntry = false;
            if (activeEntity == null || ReferenceEquals(active, component))
                removedStaleEntry = ___m_activeAiComponents.Remove(type);

            string reason = componentEntity == null && activeEntity == null
                ? "both component entities are null"
                : componentEntity == null
                    ? "component entity is null"
                    : "registered component entity is null";
            LogInvalidState(reason, ___CubeGrid, type, component, active, removedStaleEntry);
            return false;
        }

        private static void LogInvalidState(
            string reason,
            MyCubeGrid grid,
            MyAiBlockType? type,
            IMyAiBlockComponent component,
            IMyAiBlockComponent active,
            bool removedStaleEntry)
        {
            Plugin plugin = Plugin.Instance;
            if (plugin == null)
                return;

            long now = DateTime.UtcNow.Ticks;
            long previous = Interlocked.Read(ref _lastDiagnosticTicks);
            if (now - previous < DiagnosticInterval.Ticks
                || Interlocked.CompareExchange(ref _lastDiagnosticTicks, now, previous) != previous)
                return;

            plugin.Log.Warning(
                $"AI block crash guard: {reason}; grid='{grid?.DisplayName ?? "<unknown>"}' " +
                $"({grid?.EntityId.ToString() ?? "<unknown>"}), type={type?.ToString() ?? "<unknown>"}, " +
                $"component=[{Describe(component)}], registered=[{Describe(active)}], " +
                $"removedStaleEntry={removedStaleEntry}; skipped original DeactivateComponent");
        }

        private static string Describe(IMyAiBlockComponent component)
        {
            if (component == null)
                return "<null>";

            var entity = component.Entity;
            return $"{component.GetType().FullName}, entity={(entity == null ? "<null>" : entity.EntityId.ToString())}";
        }
    }
}
