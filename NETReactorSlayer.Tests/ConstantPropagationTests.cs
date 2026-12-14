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

        [Fact]
        public void SingleAssignmentIgnoresMultiStoreLocals()
        {
            var method = TwoPaths(5, 5); // two stores: not "single assigned"
            Assert.Equal(0, ConstantPropagation.InlineSingleAssignedInts(method));
            Assert.True(method.Body.Instructions.Count(x => x.IsLdloc()) == 1);
        }
    }
}
