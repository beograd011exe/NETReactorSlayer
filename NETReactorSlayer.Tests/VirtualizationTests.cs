using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using NETReactorSlayer.Core.Virtualization;
using Xunit;

namespace NETReactorSlayer.Tests
{
    /// <summary>
    ///     Builds the container NET Reactor's VM module uses, so the parser is exercised against the real
    ///     layout instead of a hand written blob.
    /// </summary>
    internal sealed class VmModuleBuilder
    {
        private readonly List<byte> _bytes = new();
        private readonly List<(byte Op, byte Kind)> _opcodes = new();
        private readonly List<string> _strings = new();
        private readonly List<List<byte>> _methods = new();

        public VmModuleBuilder Opcode(byte op, byte kind)
        {
            _opcodes.Add((op, kind));
            return this;
        }

        public VmModuleBuilder String(string value)
        {
            _strings.Add(value);
            return this;
        }

        public VmModuleBuilder Method(int token, int[] locals, int instructionCount, byte[] instructions,
            int handlerCount = 0)
        {
            var blob = new List<byte>();
            void Int(int value) => blob.AddRange(EncodeInt(value));

            Int(token);
            Int(locals.Length);
            Int(handlerCount);
            Int(instructionCount);
            foreach (var local in locals)
                Int(local);
            blob.AddRange(instructions);
            _methods.Add(blob);
            return this;
        }

        public byte[] Build()
        {
            _bytes.Clear();
            Void(_opcodes.Count);
            foreach (var (op, kind) in _opcodes)
            {
                _bytes.Add(op);
                _bytes.Add(kind);
            }

            Void(_strings.Count);
            foreach (var value in _strings)
            {
                var raw = Encoding.Unicode.GetBytes(value);
                Void(raw.Length);
                _bytes.AddRange(raw);
            }

            Void(_methods.Count);
            foreach (var method in _methods)
                Void(method.Count);
            foreach (var method in _methods)
                _bytes.AddRange(method);

            return _bytes.ToArray();
        }

        private void Void(int value) => _bytes.AddRange(EncodeInt(value));

        /// <summary>NET Reactor's variable length encoding: 6 bits in the first byte, 7 in the rest.</summary>
        public static byte[] Encode(int value) => EncodeInt(value).ToArray();

        private static IEnumerable<byte> EncodeInt(int value)
        {
            var negative = value < 0;
            var remaining = negative ? (uint)~value : (uint)value;

            var first = (byte)(remaining & 0x3F);
            remaining >>= 6;
            if (negative)
                first |= 0x40;

            if (remaining == 0)
            {
                yield return first;
                yield break;
            }

            yield return (byte)(first | 0x80);
            while (remaining > 0)
            {
                var current = (byte)(remaining & 0x7F);
                remaining >>= 7;
                yield return remaining > 0 ? (byte)(current | 0x80) : current;
            }
        }
    }

    public class VmModuleTests
    {
        [Fact]
        public void ParsesSyntheticModule()
        {
            var instructions = new[]
            {
                (byte)166 // ldc.i4
            }.Concat(VmModuleBuilder.Encode(1234)).Concat(new[]
            {
                (byte)41 // ret
            }).ToArray();

            var data = new VmModuleBuilder()
                .Opcode(166, 1) // ldc.i4
                .Opcode(41, 0) // ret
                .String("hello")
                .Method(0x06000008, new[] { 5, 0x20 }, 2, instructions)
                .Build();

            Assert.True(VmModule.TryParse(data, out var module, out var error), error);
            Assert.Equal(2, module.OpCount);
            Assert.Equal(VmOperandKind.Int32, (VmOperandKind)module.OpTable[166]);
            Assert.Equal(VmOperandKind.None, (VmOperandKind)module.OpTable[41]);
            Assert.Equal("hello", module.Strings.Single());

            var method = module.Methods.Single();
            Assert.Equal(0x06000008, method.Token);
            Assert.Equal(new[] { 5, 0x20 }, method.Locals);
            Assert.Equal(2, method.Instructions.Count);
            Assert.Equal(166, method.Instructions[0].Op);
            Assert.Equal(1234, method.Instructions[0].Operand);
            Assert.Equal(41, method.Instructions[1].Op);
        }

        [Fact]
        public void RejectsGarbage()
        {
            Assert.False(VmModule.TryParse(Array.Empty<byte>(), out _, out _));
            Assert.False(VmModule.TryParse(Encoding.ASCII.GetBytes("not a vm module at all"), out _, out _));
            Assert.False(VmModule.TryParse(new byte[64], out _, out _));
        }

        [Fact]
        public void RejectsTrailingData()
        {
            var data = new VmModuleBuilder()
                .Opcode(124, 0) // nop
                .Method(0x06000001, Array.Empty<int>(), 1, new byte[] { 124 })
                .Build();
            var padded = data.Concat(new byte[64]).ToArray();

            Assert.True(VmModule.TryParse(data, out _, out _));
            Assert.False(VmModule.TryParse(padded, out _, out var error));
            Assert.Contains("unparsed", error);
        }
    }

    public class IlEmulatorTests
    {
        /// <summary>Creates a static <c>int Run()</c> in a throwaway module.</summary>
        private static MethodDef CreateIntMethod(out ModuleDef module)
        {
            var definition = new ModuleDefUser("emulator-test.exe") { RuntimeVersion = "v4.0.30319" };
            module = definition;

            var type = new TypeDefUser("Test", "Program", definition.CorLibTypes.Object.TypeDefOrRef);
            definition.Types.Add(type);

            var method = new MethodDefUser("Run", MethodSig.CreateStatic(definition.CorLibTypes.Int32),
                MethodImplAttributes.IL, MethodAttributes.Static) { Body = new CilBody() };
            type.Methods.Add(method);
            return method;
        }

        private static object Run(MethodDef method, params object[] args) =>
            new IlEmulator(method.Module).Interpret(method, null, args);

        private static void Emit(MethodDef method, params Instruction[] instructions)
        {
            foreach (var instruction in instructions)
                method.Body.Instructions.Add(instruction);
        }

        [Fact]
        public void ArithmeticWrapsAt32Bits()
        {
            var method = CreateIntMethod(out _);
            Emit(method,
                new Instruction(OpCodes.Ldc_I4, unchecked((int)0x478447B0)),
                new Instruction(OpCodes.Ldc_I4, 0x0B06DA),
                new Instruction(OpCodes.Mul),
                new Instruction(OpCodes.Ret));

            var expected = unchecked((int)(0x478447B0u * 0x0B06DAu));
            Assert.Equal(expected, (int)Run(method));
        }

        [Fact]
        public void ShiftCountsAreMaskedTo32Bits()
        {
            var method = CreateIntMethod(out _);
            Emit(method,
                new Instruction(OpCodes.Ldc_I4, 94),
                new Instruction(OpCodes.Ldc_I4, 24),
                new Instruction(OpCodes.Shl),
                new Instruction(OpCodes.Ret));

            Assert.Equal(94 << 24, (int)Run(method));
        }

        [Fact]
        public void UnsignedRemainderUses64BitOperands()
        {
            // (ulong)(uint)(897701640 * 897701640) % 350432224, as NE's key stream computes it.
            var method = CreateIntMethod(out _);
            Emit(method,
                new Instruction(OpCodes.Ldc_I4, 897701640),
                new Instruction(OpCodes.Dup),
                new Instruction(OpCodes.Mul),
                new Instruction(OpCodes.Conv_U8),
                new Instruction(OpCodes.Ldc_I4, 350432224),
                new Instruction(OpCodes.Conv_I8),
                new Instruction(OpCodes.Rem_Un),
                new Instruction(OpCodes.Conv_U4),
                new Instruction(OpCodes.Ret));

            var expected = unchecked((int)((ulong)(uint)unchecked(897701640 * 897701640) % 350432224));
            Assert.Equal(expected, (int)Run(method));
            Assert.Equal(0x13951140, expected);
        }

        [Fact]
        public void LoopsAndBranchesWork()
        {
            var method = CreateIntMethod(out var module);
            var loop = new Instruction(OpCodes.Nop);
            var exit = new Instruction(OpCodes.Nop);
            Emit(method,
                new Instruction(OpCodes.Ldc_I4_0),
                new Instruction(OpCodes.Stloc_0), // sum
                new Instruction(OpCodes.Ldc_I4_1),
                new Instruction(OpCodes.Stloc_1), // i
                loop,
                new Instruction(OpCodes.Ldloc_1),
                new Instruction(OpCodes.Ldc_I4_4),
                new Instruction(OpCodes.Bgt, exit),
                new Instruction(OpCodes.Ldloc_0),
                new Instruction(OpCodes.Ldloc_1),
                new Instruction(OpCodes.Add),
                new Instruction(OpCodes.Stloc_0),
                new Instruction(OpCodes.Ldloc_1),
                new Instruction(OpCodes.Ldc_I4_1),
                new Instruction(OpCodes.Add),
                new Instruction(OpCodes.Stloc_1),
                new Instruction(OpCodes.Br, loop),
                exit,
                new Instruction(OpCodes.Ldloc_0),
                new Instruction(OpCodes.Ret));

            method.Body.Variables.Add(new Local(module.CorLibTypes.Int32));
            method.Body.Variables.Add(new Local(module.CorLibTypes.Int32));

            Assert.Equal(1 + 2 + 3 + 4, (int)Run(method));
        }

        [Fact]
        public void UnsupportedOpcodeIsReported()
        {
            var method = CreateIntMethod(out _);
            Emit(method,
                new Instruction(OpCodes.Ldloca_S, method.Body.Variables),
                new Instruction(OpCodes.Ret));

            Assert.Throws<EmulationException>(() => Run(method));
        }

        [Fact]
        public void StepBudgetIsPerTopLevelCall()
        {
            // 9 steps per iteration (~5.4M): one run fits the 8M budget, two runs on one emulator did not.
            var method = CreateIntMethod(out var module);
            var loop = new Instruction(OpCodes.Nop);
            var exit = new Instruction(OpCodes.Nop);
            Emit(method,
                new Instruction(OpCodes.Ldc_I4_0),
                new Instruction(OpCodes.Stloc_0),
                loop,
                new Instruction(OpCodes.Ldloc_0),
                new Instruction(OpCodes.Ldc_I4, 600_000),
                new Instruction(OpCodes.Bge, exit),
                new Instruction(OpCodes.Ldloc_0),
                new Instruction(OpCodes.Ldc_I4_1),
                new Instruction(OpCodes.Add),
                new Instruction(OpCodes.Stloc_0),
                new Instruction(OpCodes.Br, loop),
                exit,
                new Instruction(OpCodes.Ldloc_0),
                new Instruction(OpCodes.Ret));
            method.Body.Variables.Add(new Local(module.CorLibTypes.Int32));

            var emulator = new IlEmulator(module);
            Assert.Equal(600_000, (int)emulator.Interpret(method, null));
            Assert.Equal(600_000, (int)emulator.Interpret(method, null));
        }
    }

    public class VmDevirtualizerTests
    {
        [Fact]
        public void LdvirtftnConsumesTheObject()
        {
            var user = new ModuleDefUser("devirt-test.dll") { RuntimeVersion = "v4.0.30319", Kind = ModuleKind.Dll };
            new AssemblyDefUser("devirt-test").Modules.Add(user);
            var type = new TypeDefUser("Test", "Program", user.CorLibTypes.Object.TypeDefOrRef);
            user.Types.Add(type);
            var virtualMethod = new MethodDefUser("M", MethodSig.CreateInstance(user.CorLibTypes.Void),
                MethodImplAttributes.IL,
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot |
                MethodAttributes.HideBySig) { Body = new CilBody() };
            virtualMethod.Body.Instructions.Add(OpCodes.Ret.ToInstruction());
            var stub = new MethodDefUser("T",
                MethodSig.CreateStatic(user.CorLibTypes.Void, user.CorLibTypes.Object),
                MethodImplAttributes.IL, MethodAttributes.Public | MethodAttributes.Static) { Body = new CilBody() };
            stub.Body.Instructions.Add(OpCodes.Ret.ToInstruction());
            type.Methods.Add(virtualMethod);
            type.Methods.Add(stub);

            using var stream = new System.IO.MemoryStream();
            user.Write(stream);
            var module = ModuleDefMD.Load(stream.ToArray());
            var program = module.Find("Test.Program", false);
            var token = program.FindMethod("M").MDToken.ToInt32();

            // ldarg 0 ; op145 M ; pop ; ret
            var code = new byte[] { 11 }.Concat(VmModuleBuilder.Encode(0))
                .Concat(new byte[] { 145 }).Concat(VmModuleBuilder.Encode(token))
                .Concat(new byte[] { 89, 41 }).ToArray();
            var data = new VmModuleBuilder()
                .Opcode(11, 1).Opcode(145, 1).Opcode(89, 0).Opcode(41, 0)
                .Method(token, Array.Empty<int>(), 4, code)
                .Build();
            Assert.True(VmModule.TryParse(data, out var vm, out var error), error);

            var body = new VmDevirtualizer(module, vm).Translate(0, program.FindMethod("T"));

            Assert.Contains(body.Instructions, x => x.OpCode.Code == Code.Ldvirtftn);
            Assert.DoesNotContain(body.Instructions, x => x.OpCode.Code == Code.Ldftn);
        }
    }
}
