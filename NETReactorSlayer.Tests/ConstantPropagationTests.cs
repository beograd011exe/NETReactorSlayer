using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using NETReactorSlayer.Core.Helper;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class ConstantPropagationTests
    {
        // if (arg) s = a; else s = b; return s;
        private static MethodDef TwoPaths(int a, int b)
        {
            var module = new ModuleDefUser("t");
            var int32 = module.CorLibTypes.Int32;
            var method = new MethodDefUser("M", MethodSig.CreateStatic(int32, int32),
                MethodAttributes.Static | MethodAttributes.Public);
            var body = method.Body = new CilBody();
            var s = body.Variables.Add(new Local(int32));
            var join = OpCodes.Ldloc.ToInstruction(s);
            var elseStart = OpCodes.Ldc_I4.ToInstruction(b);
            foreach (var instr in new[]
                     {
                         OpCodes.Ldarg_0.ToInstruction(), OpCodes.Brtrue.ToInstruction(elseStart),
                         OpCodes.Ldc_I4.ToInstruction(a), OpCodes.Stloc.ToInstruction(s), OpCodes.Br.ToInstruction(join),
                         elseStart, OpCodes.Stloc.ToInstruction(s),
                         join, OpCodes.Ret.ToInstruction()
                     })
                body.Instructions.Add(instr);
            return method;
        }

        private static Instruction ReturnedValue(MethodDef m) => m.Body.Instructions[m.Body.Instructions.Count - 2];

        [Fact]
        public void FoldsWhenAllPathsAgree()
        {
            var method = TwoPaths(5, 5);
            Assert.Equal(1, ConstantPropagation.InlineStateLocals(method));
            Assert.Equal(5, ReturnedValue(method).GetLdcI4Value());
        }

        [Fact]
        public void KeepsLoadWhenPathsDisagree()
        {
            var method = TwoPaths(5, 7);
            Assert.Equal(0, ConstantPropagation.InlineStateLocals(method));
            Assert.True(ReturnedValue(method).IsLdloc());
        }

        // NE dispatcher shape that broke unpackme: one stloc, reached by fallthrough with 10 and by a jump with 3.
        //   ldarg.0; brtrue PUSH3; ldc 10; STORE: stloc s; ldloc s; ret; PUSH3: ldc 3; br STORE
        [Fact]
        public void SingleAssignmentIgnoresStoreThatIsAJumpTarget()
        {
            var module = new ModuleDefUser("t");
            var int32 = module.CorLibTypes.Int32;
            var method = new MethodDefUser("M", MethodSig.CreateStatic(int32, int32),
                MethodAttributes.Static | MethodAttributes.Public);
            var body = method.Body = new CilBody();
            var s = body.Variables.Add(new Local(int32));
            var store = OpCodes.Stloc.ToInstruction(s);
            var push3 = OpCodes.Ldc_I4.ToInstruction(3);
            foreach (var instr in new[]
                     {
                         OpCodes.Ldarg_0.ToInstruction(), OpCodes.Brtrue.ToInstruction(push3),
                         OpCodes.Ldc_I4.ToInstruction(10), store, OpCodes.Ldloc.ToInstruction(s),
                         OpCodes.Ret.ToInstruction(), push3, OpCodes.Br.ToInstruction(store)
                     })
                body.Instructions.Add(instr);

            Assert.Equal(0, ConstantPropagation.InlineSingleAssignedInts(method));
            Assert.Equal(0, ConstantPropagation.InlineStateLocals(method));
        }

        [Fact]
        public void SingleAssignmentIgnoresMultiStoreLocals()
        {
            var method = TwoPaths(5, 5); // two stores: not "single assigned"
            Assert.Equal(0, ConstantPropagation.InlineSingleAssignedInts(method));
            Assert.True(method.Body.Instructions.Count(x => x.IsLdloc()) == 1);
        }

        // Builds a method with a switch and a single-assigned base local whose every load is "base * C",
        // mirroring NET Reactor 7.x's cancelling dispatcher mask.
        private static MethodDef FlattenedWithBase(int c1, int c2, int c3)
        {
            var module = new ModuleDefUser("t");
            var int32 = module.CorLibTypes.Int32;
            var method = new MethodDefUser("M", MethodSig.CreateStatic(int32),
                MethodAttributes.Static | MethodAttributes.Public);
            var body = method.Body = new CilBody();
            var @base = body.Variables.Add(new Local(int32));
            var ret = OpCodes.Ret.ToInstruction();
            foreach (var instr in new[]
                     {
                         OpCodes.Ldc_I4.ToInstruction(123), OpCodes.Stloc.ToInstruction(@base), // single seed store
                         OpCodes.Ldloc.ToInstruction(@base), OpCodes.Ldc_I4.ToInstruction(c1), OpCodes.Mul.ToInstruction(),
                         OpCodes.Ldloc.ToInstruction(@base), OpCodes.Ldc_I4.ToInstruction(c2), OpCodes.Mul.ToInstruction(),
                         OpCodes.Ldloc.ToInstruction(@base), OpCodes.Ldc_I4.ToInstruction(c3), OpCodes.Mul.ToInstruction(),
                         OpCodes.Switch.ToInstruction(new[] { ret }),
                         OpCodes.Ret.ToInstruction()
                     })
                body.Instructions.Add(instr);
            return method;
        }

        [Fact]
        public void NeutralizesUniformMaskBase()
        {
            var method = FlattenedWithBase(7, 7, 7); // same multiplier everywhere: a cancelling mask
            Assert.Equal(3, ConstantPropagation.NeutralizeFlatteningBase(method));
            Assert.DoesNotContain(method.Body.Instructions, x => x.IsLdloc());
        }

        [Fact]
        public void LeavesVaryingMultiplierDataAlone()
        {
            // Different multiplier at each site: this is real data (e.g. a length feeding a key), not a mask.
            var method = FlattenedWithBase(7, 11, 13);
            Assert.Equal(0, ConstantPropagation.NeutralizeFlatteningBase(method));
            Assert.Equal(3, method.Body.Instructions.Count(x => x.IsLdloc()));
        }

        [Fact]
        public void IgnoresBaseWhenNoSwitch()
        {
            var method = FlattenedWithBase(7, 7, 7);
            method.Body.Instructions.Remove(method.Body.Instructions.First(x => x.OpCode.Code == Code.Switch));
            Assert.Equal(0, ConstantPropagation.NeutralizeFlatteningBase(method));
        }
    }
}
