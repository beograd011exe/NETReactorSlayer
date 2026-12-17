/*
    Copyright (C) 2021 CodeStrikers.org
    This file is part of NETReactorSlayer.
    NETReactorSlayer is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.
    NETReactorSlayer is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.
    You should have received a copy of the GNU General Public License
    along with NETReactorSlayer.  If not, see <http://www.gnu.org/licenses/>.
*/

using System.Collections.Generic;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace NETReactorSlayer.Core.Helper
{
    /// <summary>
    /// NET Reactor 6.x flattening keeps the dispatcher state in a stack local and reaches it through its
    /// address, so every "state local" pass in the de4dot chain (and in <see cref="ConstantPropagation"/>)
    /// skips it: de4dot's SwitchCflowDeobfuscator only understands ldloc/stloc state.
    /// <para>
    /// This pass rewrites the two address-taking shapes that are provably equivalent to a plain local access:
    /// </para>
    /// <code>
    /// ldloca s ; ldc.i4 K ; stind.i4   ->   ldc.i4 K ; stloc s
    /// ldloca s ; ldind.u4|ldind.i4     ->   ldloc s
    /// </code>
    /// <para>
    /// A local is only rewritten when every one of its references has one of those shapes and its type is
    /// Int32/UInt32; any other address use means the address escapes (call argument, conv.u, initobj,
    /// stind.i8, ...) and the local is left untouched, so the rewrite can never change semantics.
    /// </para>
    /// </summary>
    internal static class AddressStateNormalizer
    {
        /// <summary>
        /// Normalise address-taken integer state locals in <paramref name="method"/>.
        /// Returns the number of rewritten instruction groups (assignments + dereferences).
        /// </summary>
        public static int Normalize(MethodDef method)
        {
            if (method?.Body?.Instructions == null)
                return 0;
            var body = method.Body;
            var instrs = body.Instructions;
            if (instrs.Count == 0 || !instrs.Any(x => x.OpCode.Code is Code.Ldloca or Code.Ldloca_S))
                return 0;

            // An instruction we fold into another one must not be reachable from anywhere else, otherwise the
            // path that jumps to the middle of the shape would lose the stack value the shape's first part pushes.
            var targets = new HashSet<Instruction>(instrs.SelectMany(x => x.Operand switch
            {
                Instruction target => new[] { target },
                Instruction[] switchTargets => switchTargets,
                _ => System.Array.Empty<Instruction>()
            }).Concat(body.ExceptionHandlers.SelectMany(eh => new[] { eh.TryStart, eh.TryEnd, eh.HandlerStart, eh.HandlerEnd, eh.FilterStart }).Where(x => x != null)));

            // First pass: classify every address-taken local. Anything that is not one of the two shapes rejects
            // the whole local, so a half-rewritten state variable can never be produced.
            var stateLocals = new HashSet<Local>();
            var rejected = new HashSet<Local>();
            for (var i = 0; i < instrs.Count; i++)
            {
                if (instrs[i].OpCode.Code is not (Code.Ldloca or Code.Ldloca_S))
                    continue;
                if (instrs[i].GetLocal(body.Variables) is not { } local)
                    continue;
                if (local.Type.ElementType is not (ElementType.I4 or ElementType.U4) ||
                    !IsAssignShape(i) && !IsDereferenceShape(i))
                    rejected.Add(local);
                else
                    stateLocals.Add(local);
            }

            stateLocals.ExceptWith(rejected);
            if (stateLocals.Count == 0)
                return 0;

            var count = 0;
            var folded = new List<Instruction>();
            for (var i = 0; i < instrs.Count; i++)
            {
                if (instrs[i].OpCode.Code is not (Code.Ldloca or Code.Ldloca_S))
                    continue;
                if (instrs[i].GetLocal(body.Variables) is not { } local || !stateLocals.Contains(local))
                    continue;

                // Mutate in place so the instruction objects stay identical: the dispatcher's "br" trampolines
                // (and possibly exception handlers) target the ldloca / ldind / stind themselves, and swapping in
                // a new Instruction object would leave those operands dangling.
                if (IsAssignShape(i))
                {
                    var value = instrs[i + 1].GetLdcI4Value();
                    instrs[i].OpCode = OpCodes.Ldc_I4;
                    instrs[i].Operand = value;
                    instrs[i + 1].OpCode = OpCodes.Stloc;
                    instrs[i + 1].Operand = local;
                    folded.Add(instrs[i + 2]);
                    count++;
                }
                else if (IsDereferenceShape(i))
                {
                    instrs[i].OpCode = OpCodes.Ldloc;
                    instrs[i].Operand = local;
                    folded.Add(instrs[i + 1]);
                    count++;
                }
            }

            // Folded instructions must be gone, not nop'd: de4dot's switch deobfuscator only matches a switch
            // whose immediately preceding instruction is the state load, and a leftover nop hides it.
            foreach (var instr in folded)
                instrs.Remove(instr);

            return count;

            // ldloca s ; ldc.i4 K ; stind.i4
            bool IsAssignShape(int i) =>
                i + 2 < instrs.Count && instrs[i + 1].IsLdcI4() &&
                instrs[i + 2].OpCode.Code == Code.Stind_I4 &&
                !targets.Contains(instrs[i + 1]) && !targets.Contains(instrs[i + 2]);

            // ldloca s ; ldind.i4 | ldind.u4  (bit-identical for an Int32/UInt32 local)
            bool IsDereferenceShape(int i) =>
                i + 1 < instrs.Count &&
                instrs[i + 1].OpCode.Code is Code.Ldind_I4 or Code.Ldind_U4 &&
                !targets.Contains(instrs[i + 1]);
        }
    }
}
