using System.Collections.Generic;
using System.Linq;
using de4dot.blocks;
using de4dot.blocks.cflow;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace NETReactorSlayer.Core.Helper
{
    /// <summary>
    /// Constant folding passes ported from the "Fixed12" fork, made conservative:
    /// a value is only substituted when it holds on every path that reaches the use.
    /// </summary>
    internal static class ConstantPropagation
    {
        /// <summary>
        /// Replace "call M" with M's constant result when M is a static, parameterless method whose whole body
        /// is "ldc.i4 K; ret", "ldnull; ret" or "ldnull; ldnull; ceq; ret" (NE's opaque-predicate helpers).
        /// Fixed12 did this without checking parameters or return type.
        /// </summary>
        public static int InlineConstantCalls(MethodDef method)
        {
            var count = 0;
            foreach (var instr in method.Body.Instructions)
            {
                if (instr.OpCode != OpCodes.Call || instr.Operand is not MethodDef callee ||
                    !callee.IsStatic || callee.MethodSig.Params.Count != 0 || callee.MethodSig.GenParamCount != 0 ||
                    !callee.HasBody || !callee.Body.HasInstructions)
                    continue;

                var body = callee.Body.Instructions;
                var retType = callee.MethodSig.RetType;
                var returnsInt = retType.ElementType is ElementType.Boolean or ElementType.I4 or ElementType.U4 or
                    ElementType.I2 or ElementType.U2 or ElementType.I1 or ElementType.U1 or ElementType.Char;

                Instruction replacement = null;
                if (body.Count == 2 && body[1].OpCode == OpCodes.Ret && body[0].IsLdcI4() && returnsInt)
                    replacement = Instruction.CreateLdcI4(body[0].GetLdcI4Value());
                else if (body.Count == 2 && body[0].OpCode == OpCodes.Ldnull && body[1].OpCode == OpCodes.Ret)
                    replacement = returnsInt ? Instruction.CreateLdcI4(0) : OpCodes.Ldnull.ToInstruction();
                else if (body.Count == 4 && body[0].OpCode == OpCodes.Ldnull && body[1].OpCode == OpCodes.Ldnull &&
                         body[2].OpCode == OpCodes.Ceq && body[3].OpCode == OpCodes.Ret && returnsInt)
                    replacement = Instruction.CreateLdcI4(1);
                if (replacement == null)
                    continue;

                instr.OpCode = replacement.OpCode;
                instr.Operand = replacement.Operand;
                count++;
            }

            return count;
        }

        /// <summary>
        /// Int32/UInt32 locals written exactly once, from a non-zero constant, and never address-taken:
        /// replace every load with the constant. (Fixed12 "InlineInt", plus the ldloca guard.)
        /// ponytail: a load that runs before the single store would see 0, not K; obfuscated IL could do that.
        /// </summary>
        public static int InlineSingleAssignedInts(MethodDef method)
        {
            var body = method.Body;
            // A stloc that is a jump target can receive different stack values from different predecessors
            // (NE's dispatcher: "ldc 3; br L" ... "ldc 10; L: stloc s"), so the ldc right before it proves nothing.
            var targets = new HashSet<Instruction>(body.Instructions.SelectMany(x => x.Operand switch
            {
                Instruction t => new[] { t },
                Instruction[] ts => ts,
                _ => System.Array.Empty<Instruction>()
            }).Concat(body.ExceptionHandlers.SelectMany(eh => new[] { eh.TryStart, eh.HandlerStart, eh.FilterStart })));
            var stores = new Dictionary<Local, int>();
            var values = new Dictionary<Local, int>();
            var addressTaken = new HashSet<Local>();
            for (var i = 0; i < body.Instructions.Count; i++)
            {
                var instr = body.Instructions[i];
                var local = instr.GetLocal(body.Variables);
                if (local == null)
                    continue;
                if (instr.OpCode.Code is Code.Ldloca or Code.Ldloca_S)
                    addressTaken.Add(local);
                else if (instr.IsStloc())
                {
                    stores[local] = stores.TryGetValue(local, out var n) ? n + 1 : 1;
                    if (i > 0 && body.Instructions[i - 1].IsLdcI4() && !targets.Contains(instr))
                        values[local] = body.Instructions[i - 1].GetLdcI4Value();
                    else
                        values.Remove(local);
                }
            }

            var count = 0;
            foreach (var instr in body.Instructions)
            {
                if (!instr.IsLdloc() || instr.GetLocal(body.Variables) is not { } local ||
                    addressTaken.Contains(local) || !stores.TryGetValue(local, out var n) || n != 1 ||
                    !values.TryGetValue(local, out var value) || value == 0 ||
                    local.Type.ElementType is not (ElementType.I4 or ElementType.U4))
                    continue;
                instr.OpCode = OpCodes.Ldc_I4;
                instr.Operand = value;
                count++;
            }

            return count;
        }

        /// <summary>
        /// State-variable propagation (Fixed12 "InlineFlowInt"): for Int32/UInt32 locals assigned constants in
        /// several places, replace a load with the constant when every path to it stores the same constant.
        /// Fixed12 took the first path that resolved, which can turn a real switch dispatcher into a fixed jump.
        /// </summary>
        public static int InlineStateLocals(MethodDef method)
        {
            var body = method.Body;
            var instrs = body.Instructions;
            var candidates = instrs.Where(x => x.IsStloc()).Select(x => x.GetLocal(body.Variables))
                .Where(x => x != null && x.Type.ElementType is ElementType.I4 or ElementType.U4).Distinct()
                .Where(local => !instrs.Any(x =>
                    x.OpCode.Code is Code.Ldloca or Code.Ldloca_S && x.GetLocal(body.Variables) == local))
                .ToList();
            if (candidates.Count == 0)
                return 0;

            var index = new Dictionary<Instruction, int>();
            for (var i = 0; i < instrs.Count; i++)
                index[instrs[i]] = i;
            var preds = new Dictionary<int, List<int>>();
            var isTarget = new bool[instrs.Count];

            void AddEdge(Instruction to, int from)
            {
                if (to == null || !index.TryGetValue(to, out var t))
                    return;
                isTarget[t] = true;
                if (!preds.TryGetValue(t, out var list))
                    preds[t] = list = new List<int>();
                list.Add(from);
            }

            for (var i = 0; i < instrs.Count; i++)
            {
                switch (instrs[i].Operand)
                {
                    case Instruction target:
                        AddEdge(target, i);
                        break;
                    case Instruction[] targets:
                        foreach (var target in targets)
                            AddEdge(target, i);
                        break;
                }

                if (i + 1 < instrs.Count && !EndsUnconditionally(instrs[i]))
                {
                    if (!preds.TryGetValue(i + 1, out var list))
                        preds[i + 1] = list = new List<int>();
                    list.Add(i);
                }
            }

            // Exception edges are not modeled: handler/filter entries get no predecessors, so they never resolve.
            foreach (var eh in body.ExceptionHandlers)
                foreach (var start in new[] { eh.TryStart, eh.HandlerStart, eh.FilterStart })
                    if (start != null && index.TryGetValue(start, out var s))
                    {
                        isTarget[s] = true;
                        if (start != eh.TryStart)
                            preds.Remove(s);
                    }

            var count = 0;
            foreach (var local in candidates)
            {
                var memo = new Dictionary<int, int?>();
                for (var i = 0; i < instrs.Count; i++)
                {
                    if (!instrs[i].IsLdloc() || instrs[i].GetLocal(body.Variables) != local)
                        continue;
                    var value = IsBlockStart(i) ? ValueAtBlockStart(i, local, memo, new HashSet<int>())
                        : ValueAfter(i - 1, local, memo, new HashSet<int>());
                    if (value is not { } constant)
                        continue;
                    instrs[i].OpCode = OpCodes.Ldc_I4;
                    instrs[i].Operand = constant;
                    count++;
                }
            }

            return count;

            bool IsBlockStart(int i) => i == 0 || isTarget[i] || EndsUnconditionally(instrs[i - 1]);

            // Value of the local right after instrs[j] executes.
            int? ValueAfter(int j, Local local, Dictionary<int, int?> memo, HashSet<int> visiting)
            {
                for (;; j--)
                {
                    var instr = instrs[j];
                    if (instr.IsStloc() && instr.GetLocal(body.Variables) == local)
                        return !IsBlockStart(j) && instrs[j - 1].IsLdcI4() ? instrs[j - 1].GetLdcI4Value() : null;
                    if (IsBlockStart(j))
                        return ValueAtBlockStart(j, local, memo, visiting);
                }
            }

            // Value on entry to the block starting at j: all predecessors must agree.
            int? ValueAtBlockStart(int j, Local local, Dictionary<int, int?> memo, HashSet<int> visiting)
            {
                if (memo.TryGetValue(j, out var known))
                    return known;
                if (!visiting.Add(j) || !preds.TryGetValue(j, out var from) || from.Count == 0)
                    return null; // loop without a store, method entry (default 0), or EH entry: give up
                int? agreed = null;
                foreach (var p in from)
                {
                    var v = ValueAfter(p, local, memo, visiting);
                    if (v == null || (agreed != null && agreed != v))
                    {
                        agreed = null;
                        break;
                    }

                    agreed = v;
                }

                visiting.Remove(j);
                // ponytail: an "unknown" caused by a loop is memoized too; that only loses folds, never adds wrong ones.
                memo[j] = agreed;
                return agreed;
            }
        }

        private static bool EndsUnconditionally(Instruction instr) =>
            instr.OpCode.FlowControl is FlowControl.Branch or FlowControl.Return or FlowControl.Throw;

        /// <summary>
        /// Fixed12 "ControlFlowReactor": a block ending in "ldc.i4 K; stloc s" that falls through into
        /// "ldloc s; ldc.i4 K; beq T" can jump straight to T. Fixed12 also deleted the store and compared
        /// short-form locals by operand (null == null); both are fixed here.
        /// </summary>
        public static void FoldKnownStateJumps(MethodDef method)
        {
            try
            {
                var blocks = new Blocks(method);
                var cflow = new BlocksCflowDeobfuscator();
                cflow.Initialize(blocks);
                cflow.Add(new KnownStateJumpFolder());
                cflow.Deobfuscate();
                blocks.RepartitionBlocks();
                blocks.GetCode(out var instructions, out var exceptionHandlers);
                DotNetUtils.RestoreBody(method, instructions, exceptionHandlers);
            }
            catch { }
        }

        private class KnownStateJumpFolder : BlockDeobfuscator
        {
            protected override bool Deobfuscate(Block block)
            {
                var n = block.Instructions.Count;
                var next = block.FallThrough;
                if (n < 2 || !block.Instructions[n - 2].IsLdcI4() || !block.LastInstr.IsStloc() ||
                    next is not { Instructions.Count: 3 } || !next.FirstInstr.IsLdloc() ||
                    !next.Instructions[1].IsLdcI4() ||
                    (next.LastInstr.OpCode.Code != Code.Beq && next.LastInstr.OpCode.Code != Code.Beq_S) ||
                    next.Targets is not { Count: 1 })
                    return false;

                var locals = blocks.Method.Body.Variables;
                if (block.LastInstr.Instruction.GetLocal(locals) is not { } stored ||
                    next.FirstInstr.Instruction.GetLocal(locals) != stored ||
                    block.Instructions[n - 2].GetLdcI4Value() != next.Instructions[1].GetLdcI4Value())
                    return false;

                block.ReplaceLastInstrsWithBranch(0, next.Targets[0]);
                return true;
            }
        }
    }
}
