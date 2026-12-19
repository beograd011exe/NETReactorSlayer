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

        private static RegVmRole[] TestRoles()
        {
            var roles = new RegVmRole[256];
            roles[16] = RegVmRole.LdImm32;
            roles[18] = RegVmRole.Mov;
            roles[240] = RegVmRole.Return;
            roles[223] = RegVmRole.RetVoid;
            return roles;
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
            var body = RegVmTranslator.Translate(stub, program, EmptyDecoded(program), TestRoles(), module);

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
            var body = RegVmTranslator.Translate(stub, program, EmptyDecoded(program), TestRoles(), module);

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
                RegVmTranslator.Translate(stub, program, EmptyDecoded(program), TestRoles(), module));
        }

        [Fact]
        public void JumpTableEntriesAreKeyedByInstructionAndTableIndex()
        {
            var program = BuildProgram(new RegVmInsn { Handler = 8 });
            program.Key64 = 0xF00CDF0C4A4BA54DUL;
            program.Mask8 = 8191;
            int[] raw = { 3858, 3494, 3925, 3989 };
            int[] expected = { 4546, 5129, 4579, 5115 };
            for (var i = 0; i < raw.Length; i++)
                Assert.Equal(expected[i], unchecked(raw[i] ^ (int)RegVmDecoder.MaskAtTable(program, 4530, i)));
        }

        [Fact]
        public void RoleMapPicksTheMatchingRuntimeCopy()
        {
            var d = BuildProgram(new RegVmInsn { Handler = 16 }, new RegVmInsn { Handler = 240 });
            var e = BuildProgram(new RegVmInsn { Handler = 39 }, new RegVmInsn { Handler = 71 });

            Assert.Same(RegVmRoleMap.ProfileD, RegVmRoleMap.Pick(d));
            Assert.Same(RegVmRoleMap.ProfileE, RegVmRoleMap.Pick(e));
        }

        [Fact]
        public void ProfileEPermutesDecodedOperands()
        {
            var program = BuildProgram(new RegVmInsn { Handler = 33 });
            var decoded = RegVmDecoder.Decode(program, null);
            program.Insns[0].A = 1;
            program.Insns[0].B = 2;
            program.Insns[0].C = 3;
            program.Insns[0].D = 4;
            RegVmDecoder.DecodeControl(program, decoded, RegVmRoleMap.ProfileE, permuteOperands: true);

            var insn = program.Insns[0];
            Assert.Equal(2, insn.A);
            Assert.Equal(4, insn.B);
            Assert.Equal(3, insn.C);
            Assert.Equal(1, insn.D);
        }

        [Fact]
        public void RejectsArgumentCountMismatch()
        {
            var module = new ModuleDefUser("t");
            var stub = BuildStub(module, "F");
            var program = BuildProgram(new RegVmInsn { Handler = 223 });
            program.ArgKinds = new[] { 1 };
            Assert.Throws<InvalidOperationException>(() =>
                RegVmTranslator.Translate(stub, program, EmptyDecoded(program), TestRoles(), module));
        }

        [Fact]
        public void TranslatesStructuredExceptionHandlerRegion()
        {
            var module = new ModuleDefUser("t");
            var stub = BuildStub(module, "F");
            var roles = TestRoles();
            roles[8] = RegVmRole.Branch;
            roles[42] = RegVmRole.Div32;
            roles[179] = RegVmRole.ExEntry;

            var program = BuildProgram(
                new RegVmInsn { Handler = 16, A = 1, Imm = 10 },   // r[1] = 10
                new RegVmInsn { Handler = 42, A = 2, B = 1, C = 1 }, // r[2] = r[1] / r[1]
                new RegVmInsn { Handler = 179, Imm = 1 },           // catch entry
                new RegVmInsn { Handler = 18, A = 3, B = 2 },       // catch body
                new RegVmInsn { Handler = 179, Imm = 0 },           // finally entry
                new RegVmInsn { Handler = 18, A = 4, B = 3 },       // finally body
                new RegVmInsn { Handler = 8, B = 16, Imm = 7 },     // kind 7: endfinally
                new RegVmInsn { Handler = 240, B = 2 });            // return r[2]
            program.ExceptionRegions = new[]
            {
                new[]
                {
                    new RegVmExceptionFrame { HandlerKind = 0, CatchKind = 0, Slot = 1 },
                    new RegVmExceptionFrame { HandlerKind = 2 }
                }
            };
            program.ExceptionRegionMap = new[]
            {
                new RegVmRegion { Start = 0, End = 3, RegionIndex = 0 },
                new RegVmRegion { Start = 3, End = 5, RegionIndex = 0 }
            };
            var decoded = EmptyDecoded(program);
            decoded.BranchKind[6] = 7;
            decoded.BranchTarget[6] = 5;

            var body = RegVmTranslator.Translate(stub, program, decoded, roles, module);

            Assert.Equal(2, body.ExceptionHandlers.Count);
            var catchHandler = body.ExceptionHandlers.Single(x => x.HandlerType == ExceptionHandlerType.Catch);
            Assert.Equal("System.DivideByZeroException", catchHandler.CatchType.FullName);
            Assert.Contains(body.ExceptionHandlers, x => x.HandlerType == ExceptionHandlerType.Finally);
            Assert.Contains(body.Instructions, x => x.OpCode.Code == Code.Leave);
            Assert.Contains(body.Instructions, x => x.OpCode.Code == Code.Endfinally);
            // the catch handler stores the CLR exception into the VM object slot from the frame table
            Assert.Equal(Code.Stloc, catchHandler.HandlerStart.OpCode.Code);
            Assert.Contains(body.Instructions, x => x.OpCode.Code == Code.Stelem_Ref);
        }
    }
}
