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

namespace NETReactorSlayer.Core.Virtualization
{
    /// <summary>
    ///     Names for NET Reactor's VM opcodes. The semantics of each opcode were recovered from the
    ///     interpreter switch inside the obfuscator's dispatcher ("CombineTransaction" / the
    ///     <c>case (NotificationCall)N:</c> block). Opcodes that only ever appear as aliases of another
    ///     opcode are noted in the comment.
    ///     Operand kinds (none/int32/int64/float/double/switch) are NOT listed here on purpose: the
    ///     authoritative table ships inside the VM module, so a build that renumbers its opcodes still parses.
    /// </summary>
    internal static class VmOps
    {
        private static readonly Dictionary<byte, string> Names = new()
        {
            { 0, "conv.r8" }, // InterruptTester
            { 1, "blt" }, // DisableField            (y < x)
            { 2, "conv.ovf.u1" }, // ImplementResponsiveBuilder (checked byte)
            { 3, "stelem" }, // alias of 146
            { 4, "conv.i4" }, // DefineStaticContext
            { 5, "conv.i4" }, // DefineScopeCollector
            { 6, "conv.ovf.i1" }, // ImplementSeparatedStack (checked sbyte)
            { 7, "dup" }, // ReplaceTag
            { 8, "conv.i" }, // SolveMap
            { 9, "conv.i" }, // DefineLogicalFactory
            { 10, "stloc" }, // _TaskPolicyArray[i] = pop
            { 11, "ldarg" }, // push _CollectionEventElements[i]
            { 12, "conv.i8" }, // EnforceSimpleWriter
            { 13, "switch" }, // jump table
            { 14, "ldobj" }, // typed load through a managed pointer
            { 15, "bne.un" }, // DefineIntegratedModel  (y != x)
            { 16, "nop" }, // alias of 30/65/91/162/171
            { 17, "shl" }, // HandleConfig
            { 18, "conv.i" }, // DefineStrategy
            { 19, "conv.ovf.u8" }, // CountSender (checked ulong)
            { 20, "div" }, // ReadGateway
            { 21, "sub.ovf" }, // DefineActiveExecutor (checked)
            { 22, "ldobj" }, // untyped load through a pointer (dictionary backed)
            { 23, "ble" }, // DefineScheduledAuthorizer (y <= x)
            { 24, "conv.u4" }, // FormatCalc
            { 25, "invalid" }, // shares the "throw" body
            { 26, "ldflda" }, // MapPolicy(field, instance)
            { 27, "conv.r8" }, // CloneAllocator
            { 28, "conv.i4" }, // EnforceStatelessWrapper
            { 29, "stelem" }, // alias of 146
            { 30, "nop" },
            { 31, "conv.ovf.u2" }, // DefineConnectedCalc (checked ushort)
            { 32, "clt" }, // EnforceAdvancedSingleton
            { 33, "shr" }, // DefineGenericConnection
            { 34, "conv.i4" }, // DefineSortedAdapter (checked int)
            { 35, "stobj" }, // untyped store through a pointer (dictionary backed)
            { 36, "mul.ovf" }, // EvaluateAnnotation (checked)
            { 37, "ldloc" }, // push _TaskPolicyArray[i]
            { 38, "initobj" }, // typed default initialisation
            { 39, "conv.ovf.u2" }, // TestBuilder (checked ushort)
            { 40, "brfalse" }, // DefineEditableSingleton
            { 41, "ret" }, // _RequesterServiceErrorCode = -3
            { 42, "ldfld" }, // ResolveField(token).GetValue(instance)
            { 43, "stelem" }, // alias of 146
            { 44, "conv.i" }, // EnforceOrderedStrategy
            { 45, "bge" }, // DefineLiteralChecker (y >= x)
            { 46, "ldlen" }, // array.Length
            { 47, "stelem" }, // alias of 146
            { 48, "stelem" }, // SetValue(value, index)
            { 49, "stind" }, // ExecuteListener (store through a pointer)
            { 50, "cgt" }, // ImplementJoinedProxy / DefineIntegratedModel
            { 51, "conv.i" }, // EnforcePassiveState
            { 52, "conv.ovf.u8" }, // GetTask (checked ulong)
            { 53, "conv.i8" }, // reinterpret *(long*) (native pointer source)
            { 54, "sizeof" }, // EnforceIntegratedGenerator(ResolveType(token))
            { 55, "endfilter" }, // isPolicyDispatcher = pop
            { 56, "conv.u4" }, // DefineCustomTask
            { 57, "isinst" }, // type check, pushes null on failure
            { 58, "ldelem.i" }, // native int element
            { 59, "ldelem.i8" },
            { 60, "ldtoken" }, // ResolveType/Method/Field/Member
            { 61, "ldelem.u1" },
            { 62, "ldnull" }, // push EvaluatorStruct(null)
            { 63, "ldc.i8" },
            { 64, "neg" }, // DefineExternalChain
            { 65, "nop" },
            { 66, "ldelem.i4" },
            { 67, "conv.i" }, // ImplementAttachedStream
            { 68, "cpblk" }, // ImplementReadableCompiler(dest, byteCount, src)
            { 69, "conv.ovf.u2" }, // *((ushort*)ptr)
            { 70, "sub.ovf" }, // EnforceRemoteAnnotation (checked)
            { 71, "ldc.r8" },
            { 72, "invalid" }, // alias of 25
            { 73, "stind" }, // alias of 49
            { 74, "conv.i8" }, // ImplementReadableSynchronizer
            { 75, "conv.ovf.i2" }, // DefineSetParser (checked short)
            { 76, "beq" }, // ManageFunction (y == x)
            { 77, "rethrow" }, // throw policyToken
            { 78, "ldc.r4" },
            { 79, "conv.ovf.u4" }, // DefineLocalSender (checked uint)
            { 80, "ldsflda" }, // MapPolicy(field, null)
            { 81, "conv.r8" }, // *((double*)ptr)
            { 82, "invalid" },
            { 83, "stelem" }, // typed SetValue with an explicit type token
            { 84, "xor" }, // ImplementRandomEngine
            { 85, "invalid" },
            { 86, "conv.ovf.i2" }, // *((short*)ptr)
            { 87, "invalid" },
            { 88, "newobj" },
            { 89, "pop" },
            { 90, "callvirt" },
            { 91, "nop" },
            { 92, "ldelem.r4" },
            { 93, "ceq" }, // ManageFunction, push bool
            { 94, "stind" }, // alias of 49
            { 95, "ldelem.i2" },
            { 96, "conv.ovf.i1" }, // *((sbyte*)ptr)
            { 97, "unbox.any" }, // replace the stack slot with its typed value
            { 98, "newarr" }, // Array.CreateInstance(elementType, count)
            { 99, "div" }, // ImplementAdjustableObserver
            { 100, "br" },
            { 101, "not" }, // DecompressEnumerator (~value)
            { 102, "ckfinite" }, // double.IsNaN / IsInfinity checks
            { 103, "stelem" }, // alias of 146
            { 104, "bgt" }, // DefinePortableOrder (y > x)
            { 105, "conv.ovf.i2" }, // EnforceConcreteAuditor
            { 106, "conv.ovf.i2" }, // SortValidator
            { 107, "cpblk" }, // ReflectProject(dest, src, byteCount)
            { 108, "unbox.any" }, // DefineGroupedAdapter + DefineExpandableTester
            { 109, "castclass" }, // DefineScopeCollector().DefineInterruptibleAuthorizer
            { 110, "bgt" }, // ImplementGeneralTokenizer (y > x)
            { 111, "rem" }, // EncryptDefinition
            { 112, "conv.ovf.u1" }, // *((byte*)ptr)
            { 113, "stind" }, // ConcatReg variant of 49
            { 114, "ldelem.u4" },
            { 115, "mul.ovf" }, // RestartClient (checked)
            { 116, "invalid" },
            { 117, "call" },
            { 118, "clt" }, // DisableField, push bool
            { 119, "add" }, // Add
            { 120, "localloc" }, // Marshal.AllocHGlobal
            { 121, "conv.r4" }, // ConcatReg
            { 122, "add.ovf" }, // EnforceFilteredSchema (checked)
            { 123, "ldarga" }, // CollectionBuilder(index, interpreter)
            { 124, "nop" },
            { 125, "shr" }, // EnforceExtendedNotifier
            { 126, "ldsfld" }, // ResolveField(token).GetValue(null)
            { 127, "conv.ovf.u1" }, // ImplementTransformableCollection
            { 128, "ldstr" }, // string pool / #US token
            { 129, "stfld" }, // ResolveField(token).SetValue(instance, value)
            { 130, "invalid" },
            { 131, "conv.ovf.i2" }, // CompressResolver
            { 132, "starg" }, // _CollectionEventElements[i] = pop
            { 133, "ldelem.r8" },
            { 134, "ldelem.any" }, // element type taken from the array
            { 135, "clt/brtrue" }, // EnforceAdvancedSingleton + branch
            { 136, "stelem" }, // alias of 146
            { 137, "ldelem.i1" },
            { 138, "conv.ovf.u1" }, // DefineCustomizableBridge
            { 139, "stind" }, // alias of 49
            { 140, "conv.ovf.u1" }, // PushWrapper (checked byte)
            { 141, "conv.u4" }, // EnforceAccessibleEvaluator
            { 142, "brtrue" }, // DefineEditableSingleton
            { 143, "ldelem.u2" },
            { 144, "bne.un" }, // ImplementJoinedProxy / DefineIntegratedModel
            { 145, "ldftn" }, // method handle of the most derived override
            { 146, "stelem" }, // SetValue with the array's element type
            { 147, "conv.i4" }, // *((int*)ptr)
            { 148, "conv.ovf.u1" }, // DefineBasicEmitter (checked byte)
            { 149, "stind" }, // alias of 49
            { 150, "conv.i8" }, // EnforceGroupedCompiler
            { 151, "sub" }, // EnforceFlexibleParameter
            { 152, "ldloca" }, // new PolicyEncryptor(index, interpreter)
            { 153, "stsfld" }, // ResolveField(token).SetValue(null, value)
            { 154, "mul" }, // EnableExecutor
            { 155, "stobj" }, // typed store through a managed pointer
            { 156, "bgt" }, // ImplementGeneralTokenizer, push bool
            { 157, "ldelema" }, // IterableInspectorPolicy(index, array)
            { 158, "leave" }, // _RequesterServiceErrorCode = target, unwind
            { 159, "stind" }, // SolveMap variant of 49
            { 160, "endfinally" }, // isAdjustableAggregator = true
            { 161, "ldelem.any" }, // typed element load with a type token
            { 162, "nop" },
            { 163, "stind" }, // CloneAllocator variant of 49
            { 164, "ldftn" }, // ResolveMethod(token).MethodHandle
            { 165, "throw" }, // throw (Exception)pop
            { 166, "ldc.i4" },
            { 167, "or" }, // ImplementConfigurableProgram
            { 168, "rem" }, // DefineInternalSorter
            { 169, "add.ovf" }, // AssessInspector (checked)
            { 170, "bge" }, // DefineMonoTransaction (y >= x)
            { 171, "nop" },
            { 172, "conv.i" }, // SolveMap (native pointer source)
            { 173, "conv.u4" }, // *((uint*)ptr)
            { 174, "and" }, // DefineSymbolicEnumerator
            { 175, "conv.r4" }, // ConcatReg (native pointer source)
        };

        public static string Name(byte op) => Names.TryGetValue(op, out var name) ? name : $"op{op}";
    }
}
