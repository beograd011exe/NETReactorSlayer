using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using NETReactorSlayer.Core.Helper;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class ArithmeticFolderTests
    {
        private static MethodDef NewMethod(out ModuleDef module)
        {
            var def = new ModuleDefUser("fold-test.dll") { RuntimeVersion = "v4.0.30319", Kind = ModuleKind.Dll };
            new AssemblyDefUser("fold-test").Modules.Add(def);
            module = def;
            var type = new TypeDefUser("T", "P", def.CorLibTypes.Object.TypeDefOrRef);
            def.Types.Add(type);
            var m = new MethodDefUser("M", MethodSig.CreateStatic(def.CorLibTypes.Void),
                MethodImplAttributes.IL, MethodAttributes.Static) { Body = new CilBody() };
            type.Methods.Add(m);
            return m;
        }

        private static IMethod GetLength(ModuleDef module) =>
            new MemberRefUser(module, "get_Length",
                MethodSig.CreateInstance(module.CorLibTypes.Int32), module.CorLibTypes.String.ToTypeDefOrRef());

        [Fact]
        public void FoldsBinaryAndUnary()
        {
            var m = NewMethod(out _);
            foreach (var i in new[]
                     {
                         OpCodes.Ldc_I4.ToInstruction(7), OpCodes.Ldc_I4.ToInstruction(13),
                         OpCodes.Mul.ToInstruction(), OpCodes.Neg.ToInstruction(), OpCodes.Pop.ToInstruction(),
                         OpCodes.Ret.ToInstruction()
                     })
                m.Body.Instructions.Add(i);

            ArithmeticFolder.Fold(m);
            var consts = m.Body.Instructions.Where(x => x.IsLdcI4()).ToList();
            Assert.Single(consts);
            Assert.Equal(-91, consts[0].GetLdcI4Value());
        }

        [Fact]
        public void FoldsDupGetLengthAndResolvesChainedKey()
        {
            // ldstr "ABCDE" ; dup ; callvirt get_Length ; stloc0 ; ldc X ; ldloc0 ; ldc K ; mul ; xor ; pop ; pop ; ret
            // mirrors NET Reactor 7.x: the key of the next string is computed from the previous string's Length.
            var m = NewMethod(out var module);
            m.Body.Variables.Add(new Local(module.CorLibTypes.Int32)); // loc0 = length
            var instrs = m.Body.Instructions;
            foreach (var i in new[]
                     {
                         OpCodes.Ldstr.ToInstruction("ABCDE"),
                         OpCodes.Dup.ToInstruction(),
                         OpCodes.Callvirt.ToInstruction(GetLength(module)),
                         OpCodes.Stloc.ToInstruction(m.Body.Variables[0]),
                         OpCodes.Ldc_I4.ToInstruction(0x1234),
                         OpCodes.Ldloc.ToInstruction(m.Body.Variables[0]),
                         OpCodes.Ldc_I4.ToInstruction(99),
                         OpCodes.Mul.ToInstruction(),
                         OpCodes.Xor.ToInstruction(),
                         OpCodes.Pop.ToInstruction(),
                         OpCodes.Pop.ToInstruction(),
                         OpCodes.Ret.ToInstruction()
                     })
                instrs.Add(i);

            // Mirror the stage loop: iterate both passes to a fixpoint.
            for (var round = 0; round < 8; round++)
            {
                var changed = ConstantPropagation.PropagateLocalCopies(m) > 0;
                changed |= ArithmeticFolder.Fold(m) > 0;
                if (!changed)
                    break;
            }

            // get_Length must be gone, and the key must have folded to the single constant 0x1234 ^ (5 * 99).
            Assert.DoesNotContain(instrs, x => x.OpCode.Code == Code.Callvirt);
            var expected = 0x1234 ^ (5 * 99);
            Assert.Contains(instrs, x => x.IsLdcI4() && x.GetLdcI4Value() == expected);
            // The string literal survives for its real use (it was dup'd for AppendLine in the real code).
            Assert.Contains(instrs, x => x.OpCode.Code == Code.Ldstr);
        }

        [Fact]
        public void FoldsOpaqueNullIsinstPredicate()
        {
            // (arg0 != null) ^ (arg0 is string[])  ->  0, for a string[] parameter.
            var def = new ModuleDefUser("opaque.dll") { RuntimeVersion = "v4.0.30319", Kind = ModuleKind.Dll };
            new AssemblyDefUser("opaque").Modules.Add(def);
            var type = new TypeDefUser("T", "P", def.CorLibTypes.Object.TypeDefOrRef);
            def.Types.Add(type);
            var stringArray = new SZArraySig(def.CorLibTypes.String);
            var m = new MethodDefUser("M", MethodSig.CreateStatic(def.CorLibTypes.Int32, stringArray),
                MethodImplAttributes.IL, MethodAttributes.Static) { Body = new CilBody() };
            type.Methods.Add(m);
            var arg = m.Parameters[0];
            foreach (var i in new[]
                     {
                         OpCodes.Ldarg.ToInstruction(arg), OpCodes.Ldnull.ToInstruction(), OpCodes.Cgt_Un.ToInstruction(),
                         OpCodes.Ldarg.ToInstruction(arg), OpCodes.Isinst.ToInstruction(stringArray.ToTypeDefOrRef()),
                         OpCodes.Ldnull.ToInstruction(), OpCodes.Cgt_Un.ToInstruction(), OpCodes.Xor.ToInstruction(),
                         OpCodes.Ret.ToInstruction()
                     })
                m.Body.Instructions.Add(i);

            ArithmeticFolder.Fold(m);
            Assert.DoesNotContain(m.Body.Instructions, x => x.OpCode.Code == Code.Isinst);
            Assert.Equal(2, m.Body.Instructions.Count); // ldc.i4.0 ; ret
            Assert.Equal(0, m.Body.Instructions[0].GetLdcI4Value());
        }
    }
}
