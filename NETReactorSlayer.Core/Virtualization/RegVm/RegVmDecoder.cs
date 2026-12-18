using System;

namespace NETReactorSlayer.Core.Virtualization.RegVm
{
    /// <summary>Decoded program: per-instruction operands, branch targets and ALU selector words.</summary>
    internal sealed class RegVmDecoded
    {
        public RegVmProgram Program;
        public int[] BranchKind;    // handler 8: 0..7, -1 = not a branch
        public int[] BranchTarget;  // resolved target index, -1 if none
        public int[] BranchTable;   // kind 5: jump table index
        public ulong[] AluWord;     // handler 9: selector word (n)
        public bool[] AluImmForm;   // handler 9: "reg OP imm32" form
        public int[] AluImmIndex;   // handler 9 imm form: the non-negative index
    }

    /// <summary>
    ///     Static replica of <c>Class28.smethod_9</c>'s per-instruction decode: reseed flag, rolling key,
    ///     per-instruction key <c>num7</c>, operand un-XOR and opcode un-scramble. Ported from vmdec.py,
    ///     validated there against all 7,412 instructions of the profile-D sample (0 mismatches).
    /// </summary>
    internal static class RegVmDecoder
    {
        public static RegVmDecoded Decode(RegVmProgram p, RegVmRole[] roleMap)
        {
            var n = p.Insns.Length;
            var dec = new RegVmDecoded
            {
                Program = p,
                BranchKind = new int[n],
                BranchTarget = new int[n],
                BranchTable = new int[n],
                AluWord = new ulong[n],
                AluImmForm = new bool[n],
                AluImmIndex = new int[n]
            };
            for (var i = 0; i < n; i++)
            {
                dec.BranchKind[i] = -1;
                dec.BranchTarget[i] = -1;
                dec.BranchTable[i] = -1;
            }

            uint u0 = p.Key0, rolling = 0;
            unchecked
            {
                for (var k = 0; k < n; k++)
                {
                    var ins = p.Insns[k];
                    byte b = ins.EncOp, b2 = ins.EncKey;
                    var h = ins.EncSum;
                    var flag = ((h & 0x8000) != 0) ^ Smethod11((ushort)(h & 0x7FFF), b2, k, u0);
                    if (flag)
                    {
                        var n6 = u0 ^ (uint)((k + 1) * -1028477387) ^ (uint)((b2 + 1) * 668265261);
                        n6 ^= n6 >> 15;
                        n6 *= 2221713035u;
                        rolling = n6 ^ (n6 >> 16);
                    }

                    var num6 = rolling + (uint)((k + 1) * -1640531527);
                    num6 ^= (uint)((int)u0 + (b2 + 1) * -1028477387);
                    num6 ^= num6 >> 15;
                    num6 *= 2221713035u;
                    num6 ^= num6 >> 16;
                    num6 *= 2146121005u;
                    num6 ^= num6 >> 15;
                    num6 &= 0x7FFFFFFF;
                    var num7 = num6 == 0 ? 1831565813u : num6;

                    var num11 = (int)u0 + k * -1640531527 ^ (int)rolling;
                    var b3 = (byte)(num11 ^ (int)((uint)num11 >> 11) ^ (b2 * 167));
                    var sh = (int)((uint)num11 >> 27) & 7;
                    var b4 = (byte)(b - b2);
                    var op = (byte)(((b4 >> sh) | (b4 << ((8 - sh) & 7))) ^ b3);

                    var num4 = rolling ^ u0 ^ (uint)(b * -1640531527) ^ (uint)((b2 + 1) << 17) ^
                               (uint)((k + 1) * -2048144789);
                    num4 = (num4 << 9) | (num4 >> 23);
                    num4 = (uint)((int)num4 * -1028477387 + 668265261);
                    rolling = num4 ^ (num4 >> 16);

                    ins.A = Smethod3(ins.EncA, num7, 3);
                    ins.B = Smethod3(ins.EncB, num7, 0);
                    ins.C = Smethod3(ins.EncC, num7, 2);
                    ins.D = Smethod3(ins.EncD, num7, 1);
                    ins.Imm = Smethod4(ins.EncImm, num7);
                    ins.Op = (op - 10) & 0xFF;
                    ins.Handler = op;
                    ins.Reseed = flag;
                    ins.Key = num7;

                    var role = roleMap == null ? RegVmRole.None : roleMap[ins.Handler];
                    if (role == RegVmRole.Branch)
                        DecodeBranch(p, dec, k, ins, u0);
                    else if (role == RegVmRole.Alu)
                        DecodeAlu(p, dec, k, ins, u0);
                }
            }

            return dec;
        }

        /// <summary>Fills the branch targets / ALU selector words once the handler role map is known.</summary>
        public static void DecodeControl(RegVmProgram p, RegVmDecoded dec, RegVmRole[] roleMap,
            bool permuteOperands = false)
        {
            // The profile-E runtime copy reads the four encoded operands in a different order:
            // handler A = decoded B, handler B = decoded D, handler C = decoded C, handler D = decoded A.
            if (permuteOperands)
                foreach (var ins in p.Insns)
                {
                    var a = ins.A;
                    var b = ins.B;
                    var d = ins.D;
                    ins.A = b;
                    ins.B = d;
                    ins.D = a;
                }

            for (var k = 0; k < p.Insns.Length; k++)
            {
                var ins = p.Insns[k];
                var role = roleMap[ins.Handler];
                if (role == RegVmRole.Branch)
                    DecodeBranch(p, dec, k, ins, p.Key0);
                else if (role == RegVmRole.Alu)
                    DecodeAlu(p, dec, k, ins, p.Key0);
            }
        }

        private static void DecodeBranch(RegVmProgram p, RegVmDecoded dec, int k, RegVmInsn ins, uint u0)
        {
            unchecked
            {
                var n38 = ins.Imm ^ (long)Class20S6(u0, k, ins.Key, 1128680535u);
                var kind = (int)(n38 & 7);
                var mask = MaskAt(p, k);
                var src = kind == 0 || kind == 5 || kind == 6 || kind == 7 ? ins.B : ins.C;
                dec.BranchKind[k] = kind;
                dec.BranchTarget[k] = kind == 5 ? -1 : src ^ (int)mask;
                if (kind == 5)
                    dec.BranchTable[k] = (int)((n38 >> 3) - 1);
            }
        }

        private static void DecodeAlu(RegVmProgram p, RegVmDecoded dec, int k, RegVmInsn ins, uint u0)
        {
            unchecked
            {
                if ((ins.C < 0) != (ins.D < 0))
                {
                    var idx = ins.C < 0 ? -ins.C - 1 : -ins.D - 1;
                    dec.AluImmForm[k] = true;
                    dec.AluImmIndex[k] = idx;
                    dec.AluWord[k] = (uint)(idx ^ Class20S5(u0, k, ins.Key));
                }
                else
                {
                    dec.AluWord[k] = (ulong)(ins.Imm ^ (long)Class20S6(u0, k, ins.Key, 1398100037u));
                }
            }
        }

        public static uint MaskAt(RegVmProgram p, int k)
        {
            unchecked
            {
                var u64 = p.Key64;
                var lo = (uint)u64;
                var hi = (uint)(u64 >> 32);
                var x = lo ^ Rol32(hi, 11);
                x += (uint)(k * -1640531527);
                x ^= 0x85EBCA6B;
                var h = Rol32(x, k & 0x1F);
                return (h ^ (h >> 16)) & (uint)p.Mask8;
            }
        }

        /// <summary>
        /// Switch-branch target mask. Unlike a direct branch (MaskAt), the VM keys this mask on both the
        /// instruction index and the index within the jump table (see Class28.smethod_9, case 254 kind 5).
        /// </summary>
        public static uint MaskAtTable(RegVmProgram p, int k, int tableIndex)
        {
            unchecked
            {
                var u64 = p.Key64;
                var x = (uint)u64 ^ Rol32((uint)(u64 >> 32), 11);
                x += (uint)(k * -1640531527);
                x ^= (uint)((tableIndex + 1) * -2048144789);
                var h = Rol32(x, (k ^ tableIndex) & 0x1F);
                return (h ^ (h >> 16)) & (uint)p.Mask8;
            }
        }

        public static uint Rol32(uint x, int n)
        {
            n &= 31;
            return n == 0 ? x : (x << n) | (x >> ((32 - n) & 31));
        }

        private static bool Smethod11(ushort h, byte b2, int k, uint u0)
        {
            unchecked
            {
                var num = (int)u0 + (k + 1) * -1640531527 + ((b2 + 1) << 24) + h;
                return ((num ^ (int)((uint)num >> 16)) & 1) != 0;
            }
        }

        private static int Smethod2(uint u, int slot)
        {
            unchecked
            {
                return (int)(u + (uint)((slot + 1) * -1640531527));
            }
        }

        private static int Smethod3(int x, uint u, int slot)
        {
            unchecked
            {
                if (u == 0)
                    return x;
                if ((u & 0x80000000u) != 0)
                    return x ^ Smethod2(u & 0x7FFFFFFF, slot);
                var num = u + (uint)((slot + 1) * -1640531527);
                num ^= num >> 16;
                num *= 2146121005u;
                num ^= num >> 15;
                return x ^ (int)num;
            }
        }

        private static long Smethod4(long value, uint u)
        {
            unchecked
            {
                if (u == 0)
                    return value;
                if ((u & 0x80000000u) != 0)
                {
                    var num = u & 0x7FFFFFFF;
                    var num2 = num + 632510433;
                    var num3 = ((ulong)(num ^ 0x42B2AE35) << 32) | num2;
                    return value ^ (long)num3;
                }

                var num4 = u ^ 0xA5B357E1;
                num4 ^= num4 >> 16;
                num4 *= 2221713035u;
                num4 ^= num4 >> 16;
                var num5 = u ^ 0xC2B2AE35u; // -1028477387 as uint
                var num6 = (int)((num5 ^ (num5 >> 15)) * 2146121005u);
                var hi = (uint)(num6 ^ (int)((uint)num6 >> 16));
                var num7 = ((ulong)hi << 32) | num4;
                return value ^ (long)num7;
            }
        }

        public static ulong Class20S6(uint u, int k, uint key, uint c)
        {
            unchecked
            {
                var num = u ^ key ^ (uint)(k * -1640531527) ^ c;
                num ^= num >> 16;
                num ^= num << 5;
                var num2 = (int)(u + c + (key << 1)) ^ (k * -1028477387);
                var num3 = num2 ^ (num2 << 13);
                var hi = (uint)(num3 ^ (int)((uint)num3 >> 17));
                return ((ulong)hi << 32) | num;
            }
        }

        public static uint Class20S5(uint u, int k, uint key)
        {
            unchecked
            {
                var num = u ^ key ^ (uint)(k * -2048144789) ^ 0x434F4E53u;
                num ^= num >> 16;
                num ^= num << 7;
                return (num ^ (num >> 11)) & 0x3FFFu;
            }
        }
    }
}
