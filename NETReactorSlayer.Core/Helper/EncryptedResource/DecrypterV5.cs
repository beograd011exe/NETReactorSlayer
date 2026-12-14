using System;
using System.Collections.Generic;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace NETReactorSlayer.Core.Helper;

internal partial class EncryptedResource
{
    // Ported from the "Fixed12" fork: resource layout seen in NE trial builds.
    // Rolling-sum XOR: sum += key[i] (key = key ^ iv when both exist) + K, where K is the
    // ldc.i4 constant added to the accumulator in the decrypter method.
    private class DecrypterV5 : IDecrypter
    {
        public DecrypterV5(MethodDef method)
        {
            _key = GetDecryptionKey(method);
            _iv = GetDecryptionIV(method);
            _decrypterMethod = method;
        }

        public byte[] Decrypt(EmbeddedResource resource)
        {
            var encrypted = resource.CreateReader().ToArray();
            var decrypted = new byte[encrypted.Length];
            var sum = 0U;

            // Copy: the original XORed the IV into _key in place, so a second Decrypt() gave garbage.
            byte[] key = null;
            if (_key != null && _iv != null)
            {
                key = (byte[])_key.Clone();
                for (var i = 0; i < _iv.Length && i < key.Length; i++)
                    key[i] ^= _iv[i];
            }

            for (var i = 0; i < encrypted.Length; i += 4)
            {
                if (key != null)
                    sum += ReadUInt32(key, i % key.Length);
                sum += _sumConstant;
                WriteUInt32(decrypted, i, sum ^ ReadUInt32(encrypted, i));
            }

            return decrypted;
        }

        public bool Initialize()
        {
            var instrs = _decrypterMethod.Body.Instructions;
            var locals = _decrypterMethod.Body.Variables;
            for (var i = 0; i < instrs.Count - 11; i++)
            {
                // ldloc V; stloc V; ldloc V; ldc.i4 K; add; stloc V
                if (instrs[i].IsLdloc() && instrs[i + 1].IsStloc() && instrs[i + 2].IsLdloc() &&
                    instrs[i + 3].IsLdcI4() && instrs[i + 4].OpCode == OpCodes.Add && instrs[i + 5].IsStloc())
                {
                    var local = instrs[i].GetLocal(locals);
                    if (local == null || instrs[i + 1].GetLocal(locals) != local ||
                        instrs[i + 2].GetLocal(locals) != local || instrs[i + 5].GetLocal(locals) != local)
                        continue;
                    _sumConstant = (uint)instrs[i + 3].GetLdcI4Value();
                    return true;
                }

                // ldc.i4 K; add; stloc; ldloc; ldloc; ldc.i4.1; sub; bne.un; ldloc; ldc.i4.0; ble
                if (instrs[i].IsLdcI4() && instrs[i + 1].OpCode == OpCodes.Add && instrs[i + 2].IsStloc() &&
                    instrs[i + 3].IsLdloc() && instrs[i + 4].IsLdloc() && instrs[i + 5].OpCode == OpCodes.Ldc_I4_1 &&
                    instrs[i + 6].OpCode == OpCodes.Sub &&
                    (instrs[i + 7].OpCode == OpCodes.Bne_Un || instrs[i + 7].OpCode == OpCodes.Bne_Un_S) &&
                    instrs[i + 8].IsLdloc() && instrs[i + 9].OpCode == OpCodes.Ldc_I4_0 &&
                    (instrs[i + 10].OpCode == OpCodes.Ble || instrs[i + 10].OpCode == OpCodes.Ble_S))
                {
                    _sumConstant = (uint)instrs[i].GetLdcI4Value();
                    return true;
                }
            }

            return false;
        }

        private static uint ReadUInt32(byte[] ary, int index)
        {
            var sizeLeft = ary.Length - index;
            if (sizeLeft >= 4)
                return BitConverter.ToUInt32(ary, index);
            return sizeLeft switch
            {
                1 => ary[index],
                2 => (uint)(ary[index] | (ary[index + 1] << 8)),
                3 => (uint)(ary[index] | (ary[index + 1] << 8) | (ary[index + 2] << 16)),
                _ => throw new ApplicationException("Can't read data")
            };
        }

        private static void WriteUInt32(IList<byte> ary, int index, uint value)
        {
            var num = ary.Count - index;
            if (num >= 1)
                ary[index] = (byte)value;
            if (num >= 2)
                ary[index + 1] = (byte)(value >> 8);
            if (num >= 3)
                ary[index + 2] = (byte)(value >> 16);
            if (num >= 4)
                ary[index + 3] = (byte)(value >> 24);
        }

        private uint _sumConstant;
        private readonly byte[] _key, _iv;
        private readonly MethodDef _decrypterMethod;
    }
}
