using System;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using NETReactorSlayer.Core.Virtualization.RegVm;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class RegisterVmTests
    {
        private static RegVmProgram BuildProgram(params RegVmInsn[] insns) => new RegVmProgram
        {
            Id = 1,
            Insns = insns,
            RegCount = 4,
            LongArgCount = 0,
            ObjCount = 0,
            LongArgRegs = new int[0],
            ObjArgSlots = new int[0],
            ArgKinds = new int[0],
            Constants = new object[0],
            CallSites = new RegVmCallSite[0],
            Targets = new RegVmTarget[0],
            JumpTables = new int[0][]
        };

        private static RegVmDecoded EmptyDecoded(RegVmProgram program)
        {
            var n = program.Insns.Length;
            var dec = new RegVmDecoded
            {
                Program = program,
                BranchKind = Enumerable.Repeat(-1, n).ToArray(),
                BranchTarget = Enumerable.Repeat(-1, n).ToArray(),
                BranchTable = Enumerable.Repeat(-1, n).ToArray(),
                AluWord = new ulong[n],
                AluImmForm = new bool[n],
                AluImmIndex = new int[n]
            };
            return dec;
        }

        private static MethodDef BuildStub(ModuleDef module, string name)
        {
            var type = new TypeDefUser("Ns", "T", module.CorLibTypes.Object.TypeDefOrRef);
            module.Types.Add(type);
            var stub = new MethodDefUser(name, MethodSig.CreateStatic(module.CorLibTypes.Int64),
                MethodAttributes.Static | MethodAttributes.Public);
            type.Methods.Add(stub);
            stub.Body = new CilBody();
            return stub;
        }

        [Fact]
        public void TranslatesLoadImmediateAndReturn()
        {
            var module = new ModuleDefUser("t");
            var stub = BuildStub(module, "F");
            var program = BuildProgram(
                new RegVmInsn { Handler = 16, A = 2, Imm = 42 },   // r[2] = 42
                new RegVmInsn { Handler = 240, B = 2 });           // return r[2]
            var body = RegVmTranslator.Translate(stub, program, EmptyDecoded(program), module);

            Assert.Equal(2, body.Variables.Count);
            Assert.Contains(body.Instructions, x => x.OpCode.Code == Code.Ldc_I8 && (long)x.Operand == 42L);
            Assert.Contains(body.Instructions, x => x.OpCode.Code == Code.Stelem_I8);
            Assert.Equal(Code.Ret, body.Instructions.Last().OpCode.Code);
        }

        [Fact]
        public void TranslatesRegisterCopy()
        {
            var module = new ModuleDefUser("t");
            var stub = BuildStub(module, "F");
            var program = BuildProgram(
                new RegVmInsn { Handler = 16, A = 1, Imm = 7 },
                new RegVmInsn { Handler = 18, A = 2, B = 1 },      // r[2] = r[1]
                new RegVmInsn { Handler = 240, B = 2 });
            var body = RegVmTranslator.Translate(stub, program, EmptyDecoded(program), module);

            Assert.Contains(body.Instructions, x => x.OpCode.Code == Code.Ldelem_I8);
            Assert.Equal(Code.Ret, body.Instructions.Last().OpCode.Code);
        }

        [Fact]
        public void ThrowsOnUnsupportedHandler()
        {
            var module = new ModuleDefUser("t");
            var stub = BuildStub(module, "F");
            var program = BuildProgram(new RegVmInsn { Handler = 250 });
            Assert.Throws<InvalidOperationException>(() =>
                RegVmTranslator.Translate(stub, program, EmptyDecoded(program), module));
        }

        [Fact]
        public void RejectsArgumentCountMismatch()
        {
            var module = new ModuleDefUser("t");
            var stub = BuildStub(module, "F");
            var program = BuildProgram(new RegVmInsn { Handler = 223 });
            program.ArgKinds = new[] { 1 };
            Assert.Throws<InvalidOperationException>(() =>
                RegVmTranslator.Translate(stub, program, EmptyDecoded(program), module));
        }
    }
}
