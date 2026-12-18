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

using System;
using System.Collections.Generic;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using NETReactorSlayer.Core.Abstractions;
using NETReactorSlayer.Core.Virtualization.RegVm;

namespace NETReactorSlayer.Core.Stages
{
    /// <summary>
    ///     Devirtualizes NET Reactor 7.7.2's register-based VM (the one driven by
    ///     <c>Class34.smethod_25(int, object[], int[], object)</c> / <c>Class28.smethod_3</c> in the renamed
    ///     sample). Unlike the 6.x stack VM handled by <see cref="CodeVirtualization" />, this VM keeps its
    ///     program in an encrypted embedded resource that only the protected assembly's own loader can decode.
    ///     The stage therefore lets the loader run (type initializers), dumps every VM context object through
    ///     reflection, decodes the per-instruction keystream offline and translates each program back to IL.
    ///     Requires the dynamic path (skipped under <c>--static-only</c>).
    /// </summary>
    internal class RegisterVmDevirtualizer : IStage
    {
        public static int RestoredMethods { get; private set; }
        public static int FailedMethods { get; private set; }

        public void Run(IContext context)
        {
            try
            {
                RunInternal(context);
            }
            catch (Exception ex)
            {
                context.Logger.Error($"Register-VM devirtualization failed ({ex.GetType().Name}): {ex.Message}");
            }
        }

        private static void RunInternal(IContext context)
        {
            var module = context.Module;
            var assembly = context.Assembly;
            if (module == null || assembly == null || context.Options.StaticOnly)
                return;
            if (Environment.GetEnvironmentVariable("NE_SKIP_REGVM") == "1")
                return;

            var dispatchers = module.GetTypes()
                .Where(t => t.Fields.Any(f => f.IsStatic && IsIntPtrArray(f.FieldType)))
                .ToList();
            if (dispatchers.Count == 0)
                return;

            var programs = RegVmLoader.Load(module, assembly, msg => context.Logger.Warn(msg));
            if (programs.Count == 0)
                return;

            var dispatcherSet = new HashSet<TypeDef>(dispatchers);
            var restored = 0;
            var failed = new List<string>();

            foreach (var type in module.GetTypes())
            foreach (var method in type.Methods.ToList())
            {
                if (!method.HasBody)
                    continue;
                var id = FindVmId(method, dispatcherSet, programs);
                if (id < 0)
                    continue;

                try
                {
                    var program = programs[id];
                    // Safety gate: jump tables whose entries point outside the instruction stream use an
                    // encoding we have not reversed (the NE string-decrypter VM); leaving that stub intact
                    // is safer than emitting a method that silently decrypts with the wrong key.
                    if (program.JumpTables != null && program.JumpTables.Any(t => t != null &&
                            t.Any(x => x < 0 || x >= program.Insns.Length)))
                        throw new InvalidOperationException("jump-table targets outside the instruction stream.");
                    var decoded = RegVmDecoder.Decode(program, null);
                    var roles = RegVmRoleMap.Pick(program);
                    if (roles == null)
                        throw new InvalidOperationException("no known handler map covers this VM runtime copy.");
                    RegVmDecoder.DecodeControl(program, decoded, roles, roles == RegVmRoleMap.ProfileE);
                    if (Environment.GetEnvironmentVariable("NE_DEBUG_VM") == "1")
                    {
                        var hist = program.Insns.GroupBy(x => roles[x.Handler]).OrderBy(g => g.Key)
                            .Select(g => $"{g.Key}x{g.Count()}");
                        Console.WriteLine($"vm#{id} insns={program.Insns.Length} regs={program.RegCount} longArgs={program.LongArgCount} obj={program.ObjCount} key0={program.Key0:x} key64={program.Key64:x} mask8={program.Mask8} kinds=[{string.Join(",", program.ArgKinds ?? new int[0])}] roles: {string.Join(" ", hist)}");
                    }
                    var body = RegVmTranslator.Translate(method, program, decoded, roles, module);
                    method.FreeMethodBody();
                    method.Body = body;
                    restored++;
                }
                catch (Exception ex)
                {
                    if (Environment.GetEnvironmentVariable("NE_DEBUG_VM") == "1")
                        Console.WriteLine(ex);
                    failed.Add($"{method.FullName} vm#{id}: {ex.Message}");
                }
            }

            RestoredMethods = restored;
            FailedMethods = failed.Count;
            if (restored > 0)
                context.Logger.Info($"{restored} virtualized method(s) devirtualized (7.7.2 register VM).");
            if (failed.Count > 0)
            {
                context.Logger.Warn($"{failed.Count} register-VM method(s) could not be devirtualized:");
                foreach (var line in failed.Take(5))
                    context.Logger.Warn("  " + line);
            }
        }

        private static int FindVmId(MethodDef method, HashSet<TypeDef> dispatchers,
            Dictionary<int, RegVmProgram> programs)
        {
            var insns = method.Body.Instructions;
            for (var i = 0; i < insns.Count; i++)
            {
                if (insns[i].OpCode.Code != Code.Call)
                    continue;
                if (!(insns[i].Operand is MethodDef callee))
                    continue;
                if (!dispatchers.Contains(callee.DeclaringType))
                    continue;
                if (callee.MethodSig == null || callee.MethodSig.Params.Count == 0 ||
                    callee.MethodSig.Params[0].ElementType != ElementType.I4)
                    continue;

                for (var j = i - 1; j >= 0 && j >= i - 16; j--)
                {
                    var insn = insns[j];
                    if (!TryGetInt32(insn, out var value))
                        continue;
                    if (programs.ContainsKey(value))
                        return value;
                }
            }

            return -1;
        }

        private static bool TryGetInt32(Instruction insn, out int value)
        {
            switch (insn.OpCode.Code)
            {
                case Code.Ldc_I4: value = (int)insn.Operand; return true;
                case Code.Ldc_I4_S: value = (sbyte)insn.Operand; return true;
                case Code.Ldc_I4_0: value = 0; return true;
                case Code.Ldc_I4_1: value = 1; return true;
                case Code.Ldc_I4_2: value = 2; return true;
                case Code.Ldc_I4_3: value = 3; return true;
                case Code.Ldc_I4_4: value = 4; return true;
                case Code.Ldc_I4_5: value = 5; return true;
                case Code.Ldc_I4_6: value = 6; return true;
                case Code.Ldc_I4_7: value = 7; return true;
                case Code.Ldc_I4_8: value = 8; return true;
                case Code.Ldc_I4_M1: value = -1; return true;
                default: value = 0; return false;
            }
        }

        private static bool IsIntPtrArray(TypeSig sig)
        {
            if (!(sig is SZArraySig arr))
                return false;
            var e = arr.Next;
            if (e.ElementType == ElementType.I)
                return true;
            return e is TypeDefOrRefSig tdr && tdr.TypeRef != null && tdr.TypeRef.Name == "IntPtr";
        }
    }
}
