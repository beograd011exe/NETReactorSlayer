using System;
using System.Collections.Generic;
using dnlib.DotNet;

namespace NETReactorSlayer.Core.Virtualization.RegVm
{
    /// <summary>One dumped instruction of a NET Reactor 7.7.2 register-VM program (encoded form + decoded operands).</summary>
    internal sealed class RegVmInsn
    {
        public int Index;
        public byte EncOp;
        public byte EncKey;
        public ushort EncSum;
        public int EncA, EncB, EncC, EncD;
        public long EncImm;

        // decoded
        public int Op;
        public int Handler;
        public int A, B, C, D;
        public long Imm;
        public bool Reseed;
        public uint Key;
    }

    internal sealed class RegVmCallSite
    {
        public int Target;
        public int Dest;
        public int ObjSlot;
        public int[] Args;
        public int TargetSlot = -1;
    }

    internal sealed class RegVmGenericTarget
    {
        public MethodDef Wrapper;
        public int ArgCount;
        public int ObjArgMask;
        public int ReturnKind;
    }

    /// <summary>One entry of the VM's exception-handler table (a CLR-style handler clause in VM terms).</summary>
    internal sealed class RegVmExceptionFrame
    {
        public int EncPc;       // 0x82: encrypted handler pc
        public int HandlerKind; // 0x83: 0 = catch, non-zero = finally/fault
        public int CatchKind;   // 0x84: 0 DivideByZero, 1 Arithmetic, 2 System, 3 runtime type, 4 Overflow,
                                //       5 ArgumentOutOfRange, 6 catch-all
        public int K0, K1, K2;  // 0x85..0x87: key material for the handler-pc decryption
        public int Slot;        // 0x88: object slot that receives the exception (catch)
        public int TypeSlot;    // 0x89: runtime type slot for CatchKind 3
    }

    /// <summary>A protected pc range: pcs [Start, End) are covered by frames of region <see cref="RegionIndex"/>.</summary>
    internal sealed class RegVmRegion
    {
        public int Start;
        public int End;
        public int RegionIndex;
    }

    internal sealed class RegVmTarget
    {
        public string WrapperName;
        public int ArgCount;
        public int ObjArgMask;
        public int ReturnKind; // 0 void, 1 object, 2 long
    }

    internal sealed class RegVmCallback
    {
        public int Slot;
        public string Name;
    }

    /// <summary>Semantic role of a VM handler. The handler numbers are permuted per protected build (each
    /// assembly embeds its own obfuscated copy of the VM runtime), so the translator works on roles.</summary>
    internal enum RegVmRole
    {
        None = 0,
        LdImm32,          // r[A] = (long)(int)imm
        LdImm64,          // r[A] = imm
        Mov,              // r[A] = r[B]
        MovObj,           // obj[A] = obj[B]
        ConstObj,         // obj[A] = constants[imm]
        ConstRtObj,       // obj[A] = runtimeObjects[imm]
        NullObj,          // obj[A] = null
        Return,           // return r[B]
        RetVoid,          // return 0
        Branch,           // kinded branch (0..7)
        Alu,              // ALU meta-op / imm form
        CallSite,         // call through Class16/Class17
        Div32,            // r[A] = (int)r[B] / (int)r[C]
        Rem32,            // r[A] = (int)r[B] % (int)r[C]
        Trunc32,          // r[A] = (long)(int)r[B]
        UInt32,           // r[A] = (long)(uint)r[B]
        Byte32,           // r[A] = (long)(byte)r[B]
        CallbackVoid,     // Class27 slot 5: cb(obj[B]) -> obj[A] = obj[B]
        CallbackObj,      // Class27 slot 4: obj[A] = cb()
        Callback3,        // Class27 slot 3: r[A] = r[C]; cb(obj[B], r[C])
        CallbackLong,     // Class27 slot 2: r[A] = cb(obj[B])
        CallbackLongVoid, // Class27 slot 1: r[A] = r[B]; cb(r[B])
        CallbackClass41,  // Class41 slot 4: obj[A] = cb()
        ArrayGet,         // r[A] = Class21.smethod_0((Array)obj[B], (int)r[C], imm)
        ArrayLen,         // r[A] = ((Array)obj[B]).LongLength
        ArraySet,         // r[A] = Class21.smethod_1((Array)obj[B], (int)r[C], r[D], imm)
        NewByteArr,       // obj[A] = new byte[r[B]]
        Throw,            // throw (Exception)obj[B]
        ExNew,            // struct19[A] = new Struct19(2, B, imm)   (VM exception frame)
        ExCall17,         // VM exception value store
        ExCall20,         // VM exception match / handler entry
        F64Add,           // r[A] = double bits add
        F64Sub,           // r[A] = double bits sub
        F64Mul,           // r[A] = double bits mul
        F64Div,           // r[A] = double bits div
        Rem64,            // r[A] = (long)((ulong)r[B] % (ulong)r[C])
        ReturnObj,        // return obj[B]
        Convert,          // typed conversion dispatcher
        CallbackClass41Long, // obj[A] = Class41[imm](r[B])
        Callback3D,       // r[A] = r[D]; cb(obj[B], r[D])
        DescCopy,         // struct21[A] = struct21[B]
        DescMatch,        // struct21 descriptor match / handler
        ExEntry,          // VM exception handler entry
        ArrayGetObj       // obj[A] = ((Array)obj[B]).GetValue((int)r[C])
    }

    /// <summary>A versioned description of one register-VM runtime copy (handler map or semantic opcode map).</summary>
    internal sealed class RegVmProfile
    {
        public string Kind;     // "semantic", "copyD", "copyE"
        public string Label;    // human readable description
        public bool Semantic;   // true when roles are keyed by the plaintext semantic opcode stream
        public RegVmRole[] Roles;
    }

    internal static class RegVmRoleMap
    {
        /// <summary>Handler numbers of the runtime copy embedded in the profile-D sample (slay_D).</summary>
        public static readonly RegVmRole[] ProfileD = Build(new[]
        {
            (16, RegVmRole.LdImm32), (25, RegVmRole.LdImm64), (18, RegVmRole.Mov),
            (28, RegVmRole.MovObj), (11, RegVmRole.ConstObj), (24, RegVmRole.ConstRtObj),
            (21, RegVmRole.NullObj), (240, RegVmRole.Return), (223, RegVmRole.RetVoid),
            (8, RegVmRole.Branch), (9, RegVmRole.Alu), (229, RegVmRole.CallSite),
            (42, RegVmRole.Div32), (52, RegVmRole.Rem32),
            (107, RegVmRole.Trunc32), (137, RegVmRole.Trunc32), (121, RegVmRole.UInt32),
            (143, RegVmRole.Byte32),
            (3, RegVmRole.CallbackVoid), (7, RegVmRole.CallbackObj), (228, RegVmRole.Callback3),
            (175, RegVmRole.CallbackLong), (207, RegVmRole.CallbackLongVoid),
            (242, RegVmRole.CallbackClass41),
            (183, RegVmRole.ArrayGet), (192, RegVmRole.ArrayLen), (193, RegVmRole.ArraySet),
            (238, RegVmRole.NewByteArr), (241, RegVmRole.Throw),
            (27, RegVmRole.ExNew), (17, RegVmRole.ExCall17), (20, RegVmRole.ExCall20)
        });

        /// <summary>Handler numbers of the runtime copy embedded in the profile-E sample (slay_E).</summary>
        public static readonly RegVmRole[] ProfileE = Build(new[]
        {
            (39, RegVmRole.LdImm32), (32, RegVmRole.LdImm64), (37, RegVmRole.LdImm64),
            (33, RegVmRole.Mov), (27, RegVmRole.MovObj), (42, RegVmRole.ConstObj),
            (36, RegVmRole.NullObj), (71, RegVmRole.Return), (125, RegVmRole.RetVoid),
            (47, RegVmRole.Branch), (48, RegVmRole.Alu), (84, RegVmRole.CallSite),
            (9, RegVmRole.Div32), (3, RegVmRole.Rem32)
        });

        public static readonly RegVmRole[][] All = { ProfileD, ProfileE };

        /// <summary>Versioned profile descriptors for the handler-number maps (older runtime copies).</summary>
        public static readonly RegVmProfile ProfileDInfo = new RegVmProfile
        {
            Kind = "copyD", Label = "NET Reactor 7.7.2 register VM (runtime copy D, handler-number map)",
            Semantic = false, Roles = ProfileD
        };

        public static readonly RegVmProfile ProfileEInfo = new RegVmProfile
        {
            Kind = "copyE", Label = "NET Reactor 7.7.2 register VM (runtime copy E, handler-number map)",
            Semantic = false, Roles = ProfileE
        };

        /// <summary>
        ///     Role map keyed by the semantic <c>Enum1</c> opcode value from the plaintext instruction stream.
        ///     Unlike the per-build handler numbers this mapping is stable across protected builds.
        /// </summary>
        public static readonly RegVmRole[] Semantic = BuildSemantic();

        /// <summary>Versioned profile descriptor for the 7.7.2 semantic opcode map (plaintext instruction stream).</summary>
        public static readonly RegVmProfile SemanticInfo = new RegVmProfile
        {
            Kind = "semantic", Label = "NET Reactor 7.7.2 register VM (semantic opcodes)",
            Semantic = true, Roles = Semantic
        };

        private static RegVmRole[] BuildSemantic()
        {
            var map = new RegVmRole[256];
            for (var handler = 0; handler < 256; handler++)
            {
                var role = ProfileD[handler];
                if (role != RegVmRole.None)
                    map[(handler - 10) & 0xFF] = role;
            }

            map[3] = RegVmRole.DescCopy;
            map[4] = RegVmRole.LdImm64;
            map[13] = RegVmRole.Convert;
            map[16] = RegVmRole.DescMatch;
            map[77] = RegVmRole.Rem64;
            map[81] = RegVmRole.F64Add;
            map[84] = RegVmRole.F64Sub;
            map[89] = RegVmRole.F64Div;
            map[91] = RegVmRole.F64Mul;
            map[179] = RegVmRole.ExEntry;
            map[205] = RegVmRole.ArrayGetObj;
            map[213] = RegVmRole.RetVoid;
            map[218] = RegVmRole.Callback3D;
            map[236] = RegVmRole.ReturnObj;
            map[242] = RegVmRole.CallbackClass41Long;
            return map;
        }

        private static RegVmRole[] Build((int handler, RegVmRole role)[] entries)
        {
            var map = new RegVmRole[256];
            foreach (var (handler, role) in entries)
                map[handler] = role;
            return map;
        }

        /// <summary>Returns the versioned profile that covers every handler of the program, or null.</summary>
        public static RegVmProfile Match(RegVmProgram program)
        {
            if (program.PlainInsns != null)
            {
                var ok = true;
                foreach (var insn in program.Insns)
                    if (Semantic[insn.Handler] == RegVmRole.None)
                    {
                        ok = false;
                        break;
                    }

                if (ok)
                    return SemanticInfo;
            }

            foreach (var profile in new[] { ProfileDInfo, ProfileEInfo })
            {
                var ok = true;
                foreach (var insn in program.Insns)
                    if (profile.Roles[insn.Handler] == RegVmRole.None)
                    {
                        ok = false;
                        break;
                    }

                if (ok)
                    return profile;
            }

            return null;
        }

        public static RegVmRole[] Pick(RegVmProgram program) => Match(program)?.Roles;
    }

    internal sealed class RegVmPlainInsn
    {
        public int Op;
        public int A, B, C, D;
        public long Imm;
    }

    internal sealed class RegVmProgram
    {
        public int Id;
        public RegVmInsn[] Insns;
        public RegVmPlainInsn[] PlainInsns;
        public int RegCount;
        public int LongArgCount;
        public int ObjCount;
        public int ExceptionSlots;
        public int[] LongArgRegs;
        public int[] ObjArgSlots;
        public int[] ByRefSlots;
        public int[] ArgKinds;
        public object[] Constants;
        public object[] RuntimeObjects;
        public RegVmCallSite[] CallSites;
        public Dictionary<int, RegVmGenericTarget> GenericTargets;
        public RegVmTarget[] Targets;
        public RegVmCallback[] Callbacks;
        public RegVmCallback[] Class41Callbacks;
        public int[][] JumpTables;
        public RegVmExceptionFrame[] ExceptionFrames;   // flat handler list (frame table)
        public RegVmExceptionFrame[][] ExceptionRegions; // per-region handler candidates
        public RegVmRegion[] ExceptionRegionMap;         // protected pc ranges -> region index
        public int ExceptionKind;
        public uint Key0;
        public ulong Key64;
        public int Mask8;
    }
}
