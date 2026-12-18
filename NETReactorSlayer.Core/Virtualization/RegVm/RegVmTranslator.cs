using System;
using System.Collections.Generic;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace NETReactorSlayer.Core.Virtualization.RegVm
{
    /// <summary>
    ///     Translates a decoded NET Reactor 7.7.2 register-VM program back into a dnlib <see cref="CilBody" />.
    ///     Registers become a <c>long[]</c> local, object slots an <c>object[]</c> local, VM branches become
    ///     real IL branches. Call sites (op 219) are resolved to the wrapper method the VM delegates to (the
    ///     Class17 target): the wrapper takes <c>(object, Struct7[])</c> where each <c>Struct7</c> is the VM's
    ///     (long, object) argument box, so the call is emitted generically without pattern-matching the wrapper.
    /// </summary>
    internal static class RegVmTranslator
    {
        public static CilBody Translate(MethodDef stub, RegVmProgram program, RegVmDecoded dec, ModuleDef module)
        {
            if (program.ArgKinds == null)
                throw new InvalidOperationException("VM program has no argument descriptors.");
            var argCount = program.ArgKinds.Length;
            if (stub.MethodSig == null || stub.MethodSig.Params.Count != argCount)
                throw new InvalidOperationException(
                    $"stub has {stub.MethodSig?.Params.Count} parameter(s), VM program expects {argCount}.");

            var r = new Local(new SZArraySig(module.CorLibTypes.Int64));
            var obj = new Local(new SZArraySig(module.CorLibTypes.Object));
            var body = new CilBody { InitLocals = true, MaxStack = 32 };
            body.Variables.Add(r);
            body.Variables.Add(obj);
            var c = body.Instructions;

            EmitInt(c, program.RegCount);
            c.Add(Instruction.Create(OpCodes.Newarr, module.CorLibTypes.Int64.TypeDefOrRef));
            c.Add(Instruction.Create(OpCodes.Stloc, r));
            EmitInt(c, program.ObjCount);
            c.Add(Instruction.Create(OpCodes.Newarr, module.CorLibTypes.Object.TypeDefOrRef));
            c.Add(Instruction.Create(OpCodes.Stloc, obj));

            // prologue: parameters -> VM registers / object slots
            int longIdx = 0, objIdx = 0;
            for (var i = 0; i < argCount; i++)
            {
                var kind = program.ArgKinds[i];
                if (kind == 1)
                {
                    var reg = program.LongArgRegs[longIdx++];
                    BeginStoreReg(c, r, reg);
                    c.Add(Instruction.Create(OpCodes.Ldarg, stub.Parameters[i]));
                    if (stub.MethodSig.Params[i].ElementType != ElementType.I8 &&
                        stub.MethodSig.Params[i].ElementType != ElementType.U8)
                        c.Add(Instruction.Create(OpCodes.Conv_I8));
                    c.Add(Instruction.Create(OpCodes.Stelem_I8));
                }
                else if (kind == 2)
                {
                    var slot = program.ObjArgSlots[objIdx++];
                    c.Add(Instruction.Create(OpCodes.Ldloc, obj));
                    EmitInt(c, slot);
                    c.Add(Instruction.Create(OpCodes.Ldarg, stub.Parameters[i]));
                    if (stub.MethodSig.Params[i].IsValueType)
                        c.Add(Instruction.Create(OpCodes.Box, stub.MethodSig.Params[i].ToTypeDefOrRef()));
                    c.Add(Instruction.Create(OpCodes.Stelem_Ref));
                }
                else
                {
                    throw new InvalidOperationException($"unsupported VM argument kind {kind}.");
                }
            }

            var targets = new HashSet<int> { 0 };
            for (var k = 0; k < program.Insns.Length; k++)
            {
                if (program.Insns[k].Handler == 8 && dec.BranchKind[k] >= 0 && dec.BranchKind[k] != 5 &&
                    dec.BranchTarget[k] >= 0)
                    targets.Add(dec.BranchTarget[k]);
                else if (program.Insns[k].Handler == 9)
                {
                    var w = dec.AluWord[k];
                    if (!dec.AluImmForm[k] && (w & 3) == 0 && ((w >> 15) & 1) != 0)
                    {
                        var t = unchecked(program.Insns[k].D ^ (int)RegVmDecoder.MaskAt(program, k));
                        if (t >= 0 && t < program.Insns.Length)
                            targets.Add(t);
                    }
                }
            }

            var labels = new Dictionary<int, Instruction>();
            foreach (var t in targets)
                labels[t] = Instruction.Create(OpCodes.Nop);
            var ctx = new EmitContext
            {
                Module = module, Program = program, Decoded = dec, Body = body, R = r, Obj = obj,
                Labels = labels
            };

            for (var k = 0; k < program.Insns.Length; k++)
            {
                if (targets.Contains(k))
                    c.Add(labels[k]);

                var ins = program.Insns[k];
                switch (ins.Handler)
                {
                    case 16: // r[A] = imm
                        BeginStoreReg(c, r, ins.A);
                        c.Add(Instruction.Create(OpCodes.Ldc_I8, ins.Imm));
                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        break;
                    case 18: // r[A] = r[B]
                        BeginStoreReg(c, r, ins.A);
                        LoadReg(c, r, ins.B);
                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        break;
                    case 28: // obj[A] = obj[B]
                        c.Add(Instruction.Create(OpCodes.Ldloc, obj));
                        EmitInt(c, ins.A);
                        c.Add(Instruction.Create(OpCodes.Ldloc, obj));
                        EmitInt(c, ins.B);
                        c.Add(Instruction.Create(OpCodes.Ldelem_Ref));
                        c.Add(Instruction.Create(OpCodes.Stelem_Ref));
                        break;
                    case 21: // obj[A] = null
                        c.Add(Instruction.Create(OpCodes.Ldloc, obj));
                        EmitInt(c, ins.A);
                        c.Add(Instruction.Create(OpCodes.Ldnull));
                        c.Add(Instruction.Create(OpCodes.Stelem_Ref));
                        break;
                    case 11: // obj[A] = constants[imm]
                        c.Add(Instruction.Create(OpCodes.Ldloc, obj));
                        EmitInt(c, ins.A);
                        EmitConstant(c, program, (int)ins.Imm);
                        c.Add(Instruction.Create(OpCodes.Stelem_Ref));
                        break;
                    case 42: // div32
                        BeginStoreReg(c, r, ins.A);
                        LoadReg32(c, r, ins.B);
                        LoadReg32(c, r, ins.C);
                        c.Add(Instruction.Create(OpCodes.Div));
                        c.Add(Instruction.Create(OpCodes.Conv_I8));
                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        break;
                    case 52: // rem32
                        BeginStoreReg(c, r, ins.A);
                        LoadReg32(c, r, ins.B);
                        LoadReg32(c, r, ins.C);
                        c.Add(Instruction.Create(OpCodes.Rem));
                        c.Add(Instruction.Create(OpCodes.Conv_I8));
                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        break;
                    case 240: // return r[B]
                        EmitReturnValue(ctx, stub, () => LoadReg(c, r, ins.B));
                        break;
                    case 223: // return 0
                        EmitReturnValue(ctx, stub, () => c.Add(Instruction.Create(OpCodes.Ldc_I8, 0L)));
                        break;
                    case 8:
                        EmitBranch(ctx, k, ins);
                        break;
                    case 9:
                        EmitAlu(ctx, k, ins);
                        break;
                    case 229:
                        EmitCallSite(ctx, (int)ins.Imm);
                        break;
                    default:
                        throw new InvalidOperationException($"unsupported VM opcode {ins.Op} (handler {ins.Handler}).");
                }
            }

            EmitDefaultReturn(c, stub);
            return body;
        }

        private sealed class EmitContext
        {
            public ModuleDef Module;
            public RegVmProgram Program;
            public RegVmDecoded Decoded;
            public CilBody Body;
            public Local R;
            public Local Obj;
            public Dictionary<int, Instruction> Labels;
        }

        private static void EmitConstant(IList<Instruction> c, RegVmProgram program, int index)
        {
            var value = index >= 0 && index < program.Constants.Length ? program.Constants[index] : null;
            switch (value)
            {
                case null: c.Add(Instruction.Create(OpCodes.Ldnull)); break;
                case string s: c.Add(Instruction.Create(OpCodes.Ldstr, s)); break;
                default: throw new InvalidOperationException($"unsupported constant type {value.GetType().Name}.");
            }
        }

        private static void EmitInt(IList<Instruction> c, int value) =>
            c.Add(Instruction.Create(OpCodes.Ldc_I4, value));

        private static void LoadReg(IList<Instruction> c, Local r, int idx)
        {
            c.Add(Instruction.Create(OpCodes.Ldloc, r));
            EmitInt(c, idx);
            c.Add(Instruction.Create(OpCodes.Ldelem_I8));
        }

        private static void LoadReg32(IList<Instruction> c, Local r, int idx)
        {
            LoadReg(c, r, idx);
            c.Add(Instruction.Create(OpCodes.Conv_I4));
        }

        private static void BeginStoreReg(IList<Instruction> c, Local r, int idx)
        {
            c.Add(Instruction.Create(OpCodes.Ldloc, r));
            EmitInt(c, idx);
        }

        private static void EmitReturnValue(EmitContext ctx, MethodDef stub, Action pushValue)
        {
            var c = ctx.Body.Instructions;
            var ret = stub.MethodSig.RetType;
            if (ret.ElementType == ElementType.Void)
            {
                c.Add(Instruction.Create(OpCodes.Ret));
                return;
            }

            pushValue();
            ConvertFromLong(c, ret);
            c.Add(Instruction.Create(OpCodes.Ret));
        }

        private static void EmitDefaultReturn(IList<Instruction> c, MethodDef stub)
        {
            var ret = stub.MethodSig.RetType;
            if (ret.ElementType != ElementType.Void)
            {
                if (ret.ElementType == ElementType.I8 || ret.ElementType == ElementType.U8)
                    c.Add(Instruction.Create(OpCodes.Ldc_I8, 0L));
                else
                    c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
            }

            c.Add(Instruction.Create(OpCodes.Ret));
        }

        private static void ConvertFromLong(IList<Instruction> c, TypeSig ret)
        {
            switch (ret.ElementType)
            {
                case ElementType.I8:
                case ElementType.U8:
                    return;
                case ElementType.Boolean:
                    c.Add(Instruction.Create(OpCodes.Conv_I4));
                    c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    c.Add(Instruction.Create(OpCodes.Cgt_Un));
                    return;
                case ElementType.I4:
                case ElementType.U4:
                case ElementType.I2:
                case ElementType.U2:
                case ElementType.I1:
                case ElementType.U1:
                    c.Add(Instruction.Create(OpCodes.Conv_I4));
                    if (ret.ElementType == ElementType.I2) c.Add(Instruction.Create(OpCodes.Conv_I2));
                    else if (ret.ElementType == ElementType.U2) c.Add(Instruction.Create(OpCodes.Conv_U2));
                    else if (ret.ElementType == ElementType.I1) c.Add(Instruction.Create(OpCodes.Conv_I1));
                    else if (ret.ElementType == ElementType.U1) c.Add(Instruction.Create(OpCodes.Conv_U1));
                    return;
                default:
                    throw new InvalidOperationException($"unsupported return type {ret.ElementType}.");
            }
        }

        private static void EmitBranch(EmitContext ctx, int k, RegVmInsn ins)
        {
            var c = ctx.Body.Instructions;
            var kind = ctx.Decoded.BranchKind[k];
            var target = ctx.Decoded.BranchTarget[k];
            Instruction br;
            switch (kind)
            {
                case 0:
                    br = Instruction.Create(OpCodes.Br, ctx.Labels[target]);
                    break;
                case 1:
                    LoadReg(c, ctx.R, ins.B);
                    br = Instruction.Create(OpCodes.Brtrue, ctx.Labels[target]);
                    break;
                case 2:
                    LoadReg(c, ctx.R, ins.B);
                    br = Instruction.Create(OpCodes.Brfalse, ctx.Labels[target]);
                    break;
                case 3:
                case 4:
                    c.Add(Instruction.Create(OpCodes.Ldloc, ctx.Obj));
                    EmitInt(c, ins.B);
                    c.Add(Instruction.Create(OpCodes.Ldelem_Ref));
                    br = Instruction.Create(kind == 3 ? OpCodes.Brtrue : OpCodes.Brfalse, ctx.Labels[target]);
                    break;
                default:
                    throw new InvalidOperationException($"unsupported branch kind {kind}.");
            }

            c.Add(br);
        }

        // ---- ALU (op 255) -------------------------------------------------------------------------------

        private static void EmitAlu(EmitContext ctx, int k, RegVmInsn ins)
        {
            var c = ctx.Body.Instructions;
            if (ctx.Decoded.AluImmForm[k])
            {
                var n = ctx.Decoded.AluWord[k];
                var sel = (int)((n >> 12) & 3);
                var x = sel == 0 ? ins.B : sel == 1 ? ins.C : ins.D;
                var op = (int)((n >> 4) & 0xF);
                var imm32 = unchecked((int)ins.Imm);
                var rev = ((n >> 3) & 1) != 0;
                BeginStoreReg(c, ctx.R, ins.A);
                if (rev)
                {
                    c.Add(Instruction.Create(OpCodes.Ldc_I4, imm32));
                    LoadReg32(c, ctx.R, x);
                }
                else
                {
                    LoadReg32(c, ctx.R, x);
                    c.Add(Instruction.Create(OpCodes.Ldc_I4, imm32));
                }

                c.Add(Instruction.Create(BinaryOpcode(op)));
                c.Add(Instruction.Create(OpCodes.Conv_I8));
                c.Add(Instruction.Create(OpCodes.Stelem_I8));
                return;
            }

            var w = ctx.Decoded.AluWord[k];
            var sub = (int)(w & 3);
            var is64 = ((w >> 2) & 1) != 0;
            var inv = ((w >> 3) & 1) != 0;
            var op1 = (int)((w >> 4) & 0xF);
            var op2 = (int)((w >> 8) & 0xF);
            var selA = (int)((w >> 12) & 3);
            var b14 = ((w >> 14) & 1) != 0;
            var b15 = ((w >> 15) & 1) != 0;
            var op3 = (int)((w >> 16) & 0xF);
            var b20 = ((w >> 20) & 1) != 0;
            var b21 = ((w >> 21) & 1) != 0;

            switch (sub)
            {
                case 0:
                {
                    int x, y;
                    switch (selA)
                    {
                        case 0: x = ins.A; y = ins.B; break;
                        case 1: x = ins.B; y = ins.A; break;
                        case 2: x = ins.B; y = ins.C; break;
                        default: x = ins.C; y = ins.A; break;
                    }

                    EmitCompare(c, ctx.R, op1, is64, x, y);
                    if (inv)
                    {
                        c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                        c.Add(Instruction.Create(OpCodes.Ceq));
                    }

                    var target = b15 ? unchecked(ins.D ^ (int)RegVmDecoder.MaskAt(ctx.Program, k)) : ins.D;
                    c.Add(Instruction.Create(OpCodes.Brtrue, ctx.Labels[target]));
                    return;
                }
                case 1:
                {
                    if (op2 == 15)
                    {
                        var (x, y) = Sel39(selA, ins.B, ins.C, ins.D);
                        if (inv) (x, y) = (y, x);
                        BeginStoreReg(c, ctx.R, ins.A);
                        EmitBinary(c, ctx.R, op1, is64, x, y);
                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        return;
                    }

                    if (b20)
                    {
                        if (inv || b21)
                            throw new InvalidOperationException("reversed ALU chain is not translated.");
                        var (ax, ay, az) = Sel38(selA, ins.B, ins.C, ins.D);
                        var aw = PickHi(w, ax, ay, az);
                        BeginStoreReg(c, ctx.R, ins.A);
                        if (is64)
                        {
                            LoadReg(c, ctx.R, ax);
                            LoadReg(c, ctx.R, ay);
                            c.Add(Instruction.Create(BinaryOpcode(op1)));
                            LoadReg(c, ctx.R, az);
                            c.Add(Instruction.Create(BinaryOpcode(op2)));
                            LoadReg(c, ctx.R, aw);
                            c.Add(Instruction.Create(BinaryOpcode(op3)));
                        }
                        else
                        {
                            LoadReg32(c, ctx.R, ax);
                            LoadReg32(c, ctx.R, ay);
                            c.Add(Instruction.Create(BinaryOpcode(op1)));
                            LoadReg32(c, ctx.R, az);
                            c.Add(Instruction.Create(BinaryOpcode(op2)));
                            LoadReg32(c, ctx.R, aw);
                            c.Add(Instruction.Create(BinaryOpcode(op3)));
                            c.Add(Instruction.Create(OpCodes.Conv_I8));
                        }

                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        return;
                    }

                    {
                        var (ax, ay, az) = Sel38(selA, ins.B, ins.C, ins.D);
                        BeginStoreReg(c, ctx.R, ins.A);
                        if (is64)
                        {
                            if (inv)
                            {
                                LoadReg(c, ctx.R, az);
                                LoadReg(c, ctx.R, ax);
                                LoadReg(c, ctx.R, ay);
                                c.Add(Instruction.Create(BinaryOpcode(op1)));
                                c.Add(Instruction.Create(BinaryOpcode(op2)));
                            }
                            else
                            {
                                LoadReg(c, ctx.R, ax);
                                LoadReg(c, ctx.R, ay);
                                c.Add(Instruction.Create(BinaryOpcode(op1)));
                                LoadReg(c, ctx.R, az);
                                c.Add(Instruction.Create(BinaryOpcode(op2)));
                            }
                        }
                        else
                        {
                            if (inv)
                            {
                                LoadReg32(c, ctx.R, az);
                                LoadReg32(c, ctx.R, ax);
                                LoadReg32(c, ctx.R, ay);
                                c.Add(Instruction.Create(BinaryOpcode(op1)));
                                c.Add(Instruction.Create(BinaryOpcode(op2)));
                            }
                            else
                            {
                                LoadReg32(c, ctx.R, ax);
                                LoadReg32(c, ctx.R, ay);
                                c.Add(Instruction.Create(BinaryOpcode(op1)));
                                LoadReg32(c, ctx.R, az);
                                c.Add(Instruction.Create(BinaryOpcode(op2)));
                            }

                            c.Add(Instruction.Create(OpCodes.Conv_I8));
                        }

                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        return;
                    }
                }
                case 3:
                {
                    if (b20)
                        throw new InvalidOperationException("VM memory ALU form (sub 3, bit20) is not translated.");
                    if (!b14 && op2 == 15)
                    {
                        var x = selA == 1 ? ins.C : selA == 2 ? ins.D : ins.B;
                        BeginStoreReg(c, ctx.R, ins.A);
                        EmitUnary(c, ctx.R, op1, is64, x);
                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        return;
                    }

                    if (b14 && op1 == 15)
                    {
                        var (x, y) = Sel39(selA, ins.B, ins.C, ins.D);
                        BeginStoreReg(c, ctx.R, ins.A);
                        EmitCompare(c, ctx.R, op2, is64, x, y);
                        c.Add(Instruction.Create(OpCodes.Conv_I8));
                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        return;
                    }

                    {
                        var (x, y) = Sel42(selA, ins.B, ins.C, ins.D);
                        BeginStoreReg(c, ctx.R, ins.A);
                        if (is64)
                        {
                            if (inv)
                            {
                                LoadReg(c, ctx.R, y);
                                EmitUnary(c, ctx.R, op1, true, x);
                            }
                            else
                            {
                                EmitUnary(c, ctx.R, op1, true, x);
                                LoadReg(c, ctx.R, y);
                            }

                            c.Add(Instruction.Create(BinaryOpcode(op2)));
                        }
                        else
                        {
                            if (inv)
                            {
                                LoadReg32(c, ctx.R, y);
                                LoadReg32(c, ctx.R, x);
                                c.Add(Instruction.Create(UnaryOpcode(op1)));
                            }
                            else
                            {
                                LoadReg32(c, ctx.R, x);
                                c.Add(Instruction.Create(UnaryOpcode(op1)));
                                LoadReg32(c, ctx.R, y);
                            }

                            c.Add(Instruction.Create(BinaryOpcode(op2)));
                            c.Add(Instruction.Create(OpCodes.Conv_I8));
                        }

                        c.Add(Instruction.Create(OpCodes.Stelem_I8));
                        return;
                    }
                }
                default:
                    throw new InvalidOperationException($"unsupported ALU sub-op {sub}.");
            }
        }

        private static int PickHi(ulong w, int x, int y, int z)
        {
            var hi = (int)((w >> 22) & 3);
            switch (hi)
            {
                case 0: return x;
                case 1: return y;
                case 2: return z;
                default: return (int)((w & 0x7FFFFFFF000000UL) >> 24);
            }
        }

        private static void EmitBinary(IList<Instruction> c, Local r, int op, bool is64, int x, int y)
        {
            if (is64)
            {
                LoadReg(c, r, x);
                LoadReg(c, r, y);
                c.Add(Instruction.Create(BinaryOpcode(op)));
            }
            else
            {
                LoadReg32(c, r, x);
                LoadReg32(c, r, y);
                c.Add(Instruction.Create(BinaryOpcode(op)));
                c.Add(Instruction.Create(OpCodes.Conv_I8));
            }
        }

        private static void EmitUnary(IList<Instruction> c, Local r, int op, bool is64, int x)
        {
            LoadReg(c, r, x);
            if (is64)
            {
                c.Add(Instruction.Create(UnaryOpcode(op)));
            }
            else
            {
                c.Add(Instruction.Create(OpCodes.Conv_I4));
                c.Add(Instruction.Create(UnaryOpcode(op)));
                c.Add(Instruction.Create(OpCodes.Conv_I8));
            }
        }

        private static OpCode UnaryOpcode(int op) => op == 1 ? OpCodes.Not : OpCodes.Neg;

        private static OpCode BinaryOpcode(int op)
        {
            switch (op)
            {
                case 0: return OpCodes.Add;
                case 1: return OpCodes.Sub;
                case 2: return OpCodes.Mul;
                case 3: return OpCodes.And;
                case 4: return OpCodes.Or;
                case 5: return OpCodes.Xor;
                case 6: return OpCodes.Shl;
                case 7: return OpCodes.Shr;
                case 8: return OpCodes.Shr_Un;
                default: throw new InvalidOperationException($"unsupported ALU op {op}.");
            }
        }

        private static void EmitCompare(IList<Instruction> c, Local r, int op, bool is64, int x, int y)
        {
            if (is64)
            {
                LoadReg(c, r, x);
                LoadReg(c, r, y);
            }
            else
            {
                LoadReg32(c, r, x);
                LoadReg32(c, r, y);
            }

            switch (op)
            {
                case 0: c.Add(Instruction.Create(OpCodes.Ceq)); break;
                case 1:
                    c.Add(Instruction.Create(OpCodes.Ceq));
                    c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    c.Add(Instruction.Create(OpCodes.Ceq));
                    break;
                case 2: c.Add(Instruction.Create(OpCodes.Clt)); break;
                case 3: c.Add(Instruction.Create(OpCodes.Clt_Un)); break;
                case 4:
                    c.Add(Instruction.Create(OpCodes.Cgt));
                    c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    c.Add(Instruction.Create(OpCodes.Ceq));
                    break;
                case 5:
                    c.Add(Instruction.Create(OpCodes.Cgt_Un));
                    c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    c.Add(Instruction.Create(OpCodes.Ceq));
                    break;
                case 6: c.Add(Instruction.Create(OpCodes.Cgt)); break;
                case 7: c.Add(Instruction.Create(OpCodes.Cgt_Un)); break;
                case 8:
                    c.Add(Instruction.Create(OpCodes.Clt));
                    c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    c.Add(Instruction.Create(OpCodes.Ceq));
                    break;
                case 9:
                    c.Add(Instruction.Create(OpCodes.Clt_Un));
                    c.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                    c.Add(Instruction.Create(OpCodes.Ceq));
                    break;
                default:
                    throw new InvalidOperationException($"unsupported compare op {op}.");
            }
        }

        private static (int, int) Sel39(int sel, int b, int c, int d)
        {
            switch (sel)
            {
                case 0: return (b, c);
                case 1: return (c, d);
                case 2: return (d, b);
                default: return (c, b);
            }
        }

        private static (int, int, int) Sel38(int sel, int b, int c, int d)
        {
            switch (sel)
            {
                case 0: return (b, c, d);
                case 1: return (c, d, b);
                case 2: return (d, b, c);
                default: return (c, b, d);
            }
        }

        private static (int, int) Sel42(int sel, int b, int c, int d)
        {
            switch (sel)
            {
                case 0: return (b, c);
                case 1: return (c, b);
                case 2: return (c, d);
                default: return (d, b);
            }
        }

        // ---- call sites ----------------------------------------------------------------------------------

        private static void EmitCallSite(EmitContext ctx, int siteIndex)
        {
            var c = ctx.Body.Instructions;
            if (ctx.Program.CallSites == null || siteIndex < 0 || siteIndex >= ctx.Program.CallSites.Length)
                throw new InvalidOperationException($"bad call site index {siteIndex}.");
            var site = ctx.Program.CallSites[siteIndex];
            var target = ctx.Program.Targets[site.Target];
            if (target.WrapperName == null)
                throw new InvalidOperationException($"call target {site.Target} has no delegate.");

            var wrapper = ctx.Module.GetTypes().SelectMany(t => t.Methods)
                .FirstOrDefault(m => m.Name == target.WrapperName && m.IsStatic && m.HasBody);
            if (wrapper == null)
                throw new InvalidOperationException($"wrapper {target.WrapperName} not found in module.");
            if (wrapper.MethodSig.Params.Count != 1 + target.ArgCount)
                throw new InvalidOperationException($"wrapper {target.WrapperName} signature mismatch.");

            // Class17.method_3() (the object-argument mask) selects the delegate family: with a non-zero mask
            // the VM boxes every argument into a Struct7(long, object); with a zero mask it calls the plain
            // (object, long, ...) wrapper.
            var boxed = target.ObjArgMask != 0;
            MethodDef struct7Ctor = null;
            if (boxed && target.ArgCount > 0)
            {
                struct7Ctor = ResolveStruct7Ctor(ctx.Module);
                if (struct7Ctor == null)
                    throw new InvalidOperationException("Struct7(long, object) constructor not found.");
            }

            // destination (array + index pushed before the value)
            if (target.ReturnKind == 2)
                BeginStoreReg(c, ctx.R, site.Dest);
            else if (target.ReturnKind == 1)
            {
                c.Add(Instruction.Create(OpCodes.Ldloc, ctx.Obj));
                EmitInt(c, site.Dest);
            }

            // target object (or null)
            if (site.ObjSlot < 0)
                c.Add(Instruction.Create(OpCodes.Ldnull));
            else
            {
                c.Add(Instruction.Create(OpCodes.Ldloc, ctx.Obj));
                EmitInt(c, site.ObjSlot);
                c.Add(Instruction.Create(OpCodes.Ldelem_Ref));
            }

            // arguments
            for (var i = 0; i < target.ArgCount; i++)
            {
                var src = i < site.Args.Length ? site.Args[i] : 0;
                if (!boxed)
                {
                    LoadReg(c, ctx.R, src);
                    continue;
                }

                if ((target.ObjArgMask & (1 << i)) != 0)
                {
                    c.Add(Instruction.Create(OpCodes.Ldc_I8, 0L));
                    c.Add(Instruction.Create(OpCodes.Ldloc, ctx.Obj));
                    EmitInt(c, src);
                    c.Add(Instruction.Create(OpCodes.Ldelem_Ref));
                }
                else
                {
                    LoadReg(c, ctx.R, src);
                    c.Add(Instruction.Create(OpCodes.Ldnull));
                }

                c.Add(Instruction.Create(OpCodes.Newobj, struct7Ctor));
            }

            c.Add(Instruction.Create(OpCodes.Call, wrapper));

            if (target.ReturnKind == 2)
                c.Add(Instruction.Create(OpCodes.Stelem_I8));
            else if (target.ReturnKind == 1)
                c.Add(Instruction.Create(OpCodes.Stelem_Ref));
            else if (wrapper.MethodSig.RetType.ElementType != ElementType.Void)
                c.Add(Instruction.Create(OpCodes.Pop));
        }

        private static MethodDef ResolveStruct7Ctor(ModuleDef module)
        {
            foreach (var type in module.GetTypes())
            {
                if (!type.IsValueType)
                    continue;
                var fields = type.Fields.Where(f => !f.IsStatic).ToArray();
                if (fields.Length != 2 || fields[0].FieldType.ElementType != ElementType.I8 ||
                    fields[1].FieldType.ElementType != ElementType.Object)
                    continue;
                var ctor = type.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic &&
                                                           m.MethodSig.Params.Count == 2 &&
                                                           m.MethodSig.Params[0].ElementType == ElementType.I8 &&
                                                           m.MethodSig.Params[1].ElementType == ElementType.Object);
                if (ctor != null)
                    return ctor;
            }

            return null;
        }
    }
}
