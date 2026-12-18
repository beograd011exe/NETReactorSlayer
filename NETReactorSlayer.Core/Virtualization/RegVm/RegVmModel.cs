using System;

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
    }

    internal sealed class RegVmTarget
    {
        public string WrapperName;
        public int ArgCount;
        public int ObjArgMask;
        public int ReturnKind; // 0 void, 1 object, 2 long
    }

    internal sealed class RegVmProgram
    {
        public int Id;
        public RegVmInsn[] Insns;
        public int RegCount;
        public int LongArgCount;
        public int ObjCount;
        public int ExceptionSlots;
        public int[] LongArgRegs;
        public int[] ObjArgSlots;
        public int[] ArgKinds;
        public object[] Constants;
        public RegVmCallSite[] CallSites;
        public RegVmTarget[] Targets;
        public int[][] JumpTables;
        public uint Key0;
        public ulong Key64;
        public int Mask8;
    }
}
