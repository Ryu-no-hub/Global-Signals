using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Sandbox.Game.Entities.Blocks;
using Torch.Managers.PatchManager;
using Torch.Managers.PatchManager.MSIL;
using VRage.Network;
using VRageMath;

namespace TorchPlugin
{
    // BlockLimiter also patches BuildInternal. Let Torch compose the body and
    // prefixes in one commit so a rejected request never enters our scope.
    [PatchShim]
    internal static class ProjectionOwnerScope
    {
        [ThreadStatic] internal static long Owner;
        internal static bool Registered { get; private set; }

        private struct Previous
        {
            internal long Owner;
            internal ProjectionSkinDiagnostics.Sample Trace;
        }

        public static void Patch(PatchContext context)
        {
            var target = typeof(MyProjectorBase).GetMethod("BuildInternal",
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(Vector3I), typeof(long), typeof(long), typeof(bool), typeof(long) }, null);
            if (target == null || target.ReturnType != typeof(void)) return;

            context.GetPattern(target).Transpilers.Add(Method(nameof(Wrap)));
            Registered = true;
        }

        private static MethodInfo Method(string name) =>
            typeof(ProjectionOwnerScope).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);

        private static Previous Enter(MyProjectorBase projector, Vector3I position, long owner, long builder)
        {
            var previous = new Previous { Owner = Owner, Trace = ProjectionSkinDiagnostics.Current };
            Owner = MyEventContext.Current.IsLocallyInvoked ? owner : 0;
            ProjectionSkinDiagnostics.Begin(projector, position, owner, builder);
            return previous;
        }

        private static void Exit(Previous previous, bool completed)
        {
            Owner = previous.Owner;
            ProjectionSkinDiagnostics.End(previous.Trace, completed);
        }

        // Torch suffixes alone cannot clean up after a thrown exception. Wrap
        // just the original void body, retaining all existing branch targets
        // and nested exception regions. Torch emits the outer prefix/suffix code.
        private static IEnumerable<MsilInstruction> Wrap(IEnumerable<MsilInstruction> instructions,
            Func<Type, MsilLocal> __localCreator)
        {
            var previous = __localCreator(typeof(Previous));
            var completed = __localCreator(typeof(bool));
            var success = new MsilLabel();
            var done = new MsilLabel();

            yield return new MsilInstruction(OpCodes.Ldarg_0);
            yield return new MsilInstruction(OpCodes.Ldarg_1);
            yield return new MsilInstruction(OpCodes.Ldarg_2);
            yield return new MsilInstruction(OpCodes.Ldarg_3);
            yield return new MsilInstruction(OpCodes.Call).InlineValue(Method(nameof(Enter)));
            yield return previous.AsValueStore();
            yield return new MsilInstruction(OpCodes.Ldc_I4_0);
            yield return completed.AsValueStore();
            yield return Region(new MsilInstruction(OpCodes.Nop), MsilTryCatchOperationType.BeginExceptionBlock);
            foreach (var instruction in instructions)
                yield return instruction.OpCode == OpCodes.Ret
                    ? instruction.CopyWith(OpCodes.Br).InlineTarget(success)
                    : instruction;

            yield return new MsilInstruction(OpCodes.Ldc_I4_1).LabelWith(success);
            yield return completed.AsValueStore();
            yield return new MsilInstruction(OpCodes.Leave).InlineTarget(done);
            yield return Region(previous.AsValueLoad(), MsilTryCatchOperationType.BeginFinallyBlock);
            yield return completed.AsValueLoad();
            yield return new MsilInstruction(OpCodes.Call).InlineValue(Method(nameof(Exit)));
            yield return new MsilInstruction(OpCodes.Endfinally);
            yield return Region(new MsilInstruction(OpCodes.Nop).LabelWith(done), MsilTryCatchOperationType.EndExceptionBlock);
            yield return new MsilInstruction(OpCodes.Ret);
        }

        private static MsilInstruction Region(MsilInstruction instruction, MsilTryCatchOperationType type)
        {
            instruction.TryCatchOperations.Add(new MsilTryCatchOperation(type, null));
            return instruction;
        }
    }
}
