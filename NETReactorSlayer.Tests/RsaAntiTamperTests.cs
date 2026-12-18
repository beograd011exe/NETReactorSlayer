using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using NETReactorSlayer.Core.Stages;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class RsaAntiTamperTests
    {
        /// <summary>
        /// Builds the NET Reactor 7.x shape: a managed wrapper that calls
        /// RSACryptoServiceProvider.VerifyHash and converts the bool to a long (true = 1).
        /// </summary>
        private static (ModuleDef module, MethodDef wrapper, MethodDef unrelated) Build(
            string verifyMethod = "VerifyHash", string verifyType = "RSACryptoServiceProvider")
        {
            var module = new ModuleDefUser("t");
            var type = new TypeDefUser("Ns", "T", module.CorLibTypes.Object.TypeDefOrRef);
            module.Types.Add(type);

            var rsa = new TypeRefUser(module, "System.Security.Cryptography", verifyType,
                module.CorLibTypes.AssemblyRef);
            var byteArray = new SZArraySig(module.CorLibTypes.Byte);
            var verify = new MemberRefUser(module, verifyMethod,
                MethodSig.CreateInstance(module.CorLibTypes.Boolean, byteArray,
                    module.CorLibTypes.String, byteArray), rsa);

            var wrapper = new MethodDefUser("Wrapper",
                MethodSig.CreateStatic(module.CorLibTypes.Int64, module.CorLibTypes.Object,
                    module.CorLibTypes.Object, module.CorLibTypes.Object, module.CorLibTypes.Object),
                MethodAttributes.Static | MethodAttributes.Public);
            type.Methods.Add(wrapper);
            var body = wrapper.Body = new CilBody();
            body.Instructions.Add(OpCodes.Ldarg_1.ToInstruction());
            body.Instructions.Add(OpCodes.Castclass.ToInstruction(rsa));
            body.Instructions.Add(OpCodes.Ldarg_2.ToInstruction());
            body.Instructions.Add(OpCodes.Ldarg_3.ToInstruction());
            body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
            body.Instructions.Add(OpCodes.Callvirt.ToInstruction(verify));
            body.Instructions.Add(OpCodes.Ldc_I4_0.ToInstruction());
            body.Instructions.Add(OpCodes.Conv_I8.ToInstruction());
            body.Instructions.Add(OpCodes.Ret.ToInstruction());

            var unrelated = new MethodDefUser("Other",
                MethodSig.CreateStatic(module.CorLibTypes.Int64),
                MethodAttributes.Static | MethodAttributes.Public);
            type.Methods.Add(unrelated);
            var other = unrelated.Body = new CilBody();
            other.Instructions.Add(OpCodes.Ldc_I4_0.ToInstruction());
            other.Instructions.Add(OpCodes.Conv_I8.ToInstruction());
            other.Instructions.Add(OpCodes.Ret.ToInstruction());

            return (module, wrapper, unrelated);
        }

        [Fact]
        public void WrapperAroundVerifyHashReturnsTrue()
        {
            var (module, wrapper, _) = Build();

            var patched = AntiManipulationPatcher.NeutraliseRsaVerify(module);

            Assert.Equal(1, patched);
            Assert.Equal(3, wrapper.Body.Instructions.Count);
            Assert.Equal(Code.Ldc_I4_1, wrapper.Body.Instructions[0].OpCode.Code);
            Assert.Equal(Code.Conv_I8, wrapper.Body.Instructions[1].OpCode.Code);
            Assert.Equal(Code.Ret, wrapper.Body.Instructions[2].OpCode.Code);
            Assert.DoesNotContain(wrapper.Body.Instructions, x => x.OpCode.Code == Code.Callvirt);
        }

        [Fact]
        public void BooleanWrapperReturnsTrueWithoutConv()
        {
            var (module, wrapper, _) = Build();
            wrapper.MethodSig.RetType = module.CorLibTypes.Boolean;

            AntiManipulationPatcher.NeutraliseRsaVerify(module);

            Assert.Equal(2, wrapper.Body.Instructions.Count);
            Assert.Equal(Code.Ldc_I4_1, wrapper.Body.Instructions[0].OpCode.Code);
            Assert.Equal(Code.Ret, wrapper.Body.Instructions[1].OpCode.Code);
        }

        [Fact]
        public void LeavesUnrelatedMethodsAlone()
        {
            var (module, _, unrelated) = Build();
            var before = unrelated.Body.Instructions.Select(x => x.OpCode.Code).ToArray();

            AntiManipulationPatcher.NeutraliseRsaVerify(module);

            Assert.Equal(before, unrelated.Body.Instructions.Select(x => x.OpCode.Code).ToArray());
        }

        [Theory]
        [InlineData("VerifyData", "RSACryptoServiceProvider")]
        [InlineData("VerifySignature", "RSACryptoServiceProvider")]
        [InlineData("VerifyData", "DSACryptoServiceProvider")]
        public void OtherVerifyApisAreAlsoNeutralised(string method, string type)
        {
            var (module, wrapper, _) = Build(method, type);

            var patched = AntiManipulationPatcher.NeutraliseRsaVerify(module);

            Assert.Equal(1, patched);
            Assert.Equal(Code.Ldc_I4_1, wrapper.Body.Instructions[0].OpCode.Code);
            Assert.Equal(Code.Ret, wrapper.Body.Instructions[2].OpCode.Code);
        }

        [Fact]
        public void DoesNotPatchLookalikeType()
        {
            var (module, wrapper, _) = Build("VerifyHash", "MyCryptoProvider");
            var before = wrapper.Body.Instructions.Select(x => x.OpCode.Code).ToArray();

            var patched = AntiManipulationPatcher.NeutraliseRsaVerify(module);

            Assert.Equal(0, patched);
            Assert.Equal(before, wrapper.Body.Instructions.Select(x => x.OpCode.Code).ToArray());
        }
    }
}
