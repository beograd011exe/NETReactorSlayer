using NETReactorSlayer.Core.Profiling;
using NETReactorSlayer.Core.Virtualization.RegVm;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class ProtectionProfileTests
    {
        [Fact]
        public void DescribeReportsVersionRegisterVmAndFeatures()
        {
            var profile = new ProtectionProfile
            {
                RegisterVmDetected = true,
                RegisterVmKind = "semantic",
                RegisterVmOperandOrder = "DCAB",
                RegisterVmPrograms = 11,
                RegisterVmMethodsRestored = 10,
                RegisterVmMethodsFailed = 1,
                NecroBitDetected = true,
                NecroBitGeneration = "7.x body table",
                NecroBitBodiesRestored = 47,
                AntiTamper = true,
                StringEncryption = true
            };

            var text = profile.Describe();

            Assert.Contains(".NET Reactor 7.7.2", text);
            Assert.Contains("semantic opcodes (operand order DCAB)", text);
            Assert.Contains("11 program(s), 10 method(s) restored, 1 failed", text);
            Assert.Contains("NecroBit: 7.x body table, 47 body(ies) restored", text);
            Assert.Contains("anti-tamper", text);
            Assert.Contains("string-encryption", text);
        }

        [Fact]
        public void ReactorVersionFallsBackToNecroBitAndStackVm()
        {
            Assert.Equal("7.7.2", new ProtectionProfile { RegisterVmDetected = true }.ReactorVersion);
            Assert.Equal("7.x", new ProtectionProfile { NecroBitGeneration = "7.x body table" }.ReactorVersion);
            Assert.Equal("6.x", new ProtectionProfile { NecroBitGeneration = "legacy native" }.ReactorVersion);
            Assert.Equal("6.x", new ProtectionProfile { StackVmDetected = true }.ReactorVersion);
            Assert.Equal("unknown", new ProtectionProfile().ReactorVersion);
        }

        [Fact]
        public void DecrypterSignaturePinsExactMinorVersion()
        {
            var v65 = new ProtectionProfile
            {
                NecroBitDetected = true,
                NecroBitGeneration = "legacy native",
                NecroBitBodiesRestored = 42,
                DecrypterKind = "DecrypterV2",
                DecrypterVersion = "V6X"
            };
            Assert.Equal("6.5", v65.ReactorVersion);
            Assert.Contains(".NET Reactor 6.5", v65.Describe());
            Assert.Contains("decrypter signature V6X", v65.Describe());
            Assert.Contains("\"decrypter_version_hint\": \"6.5\"", v65.ToJson());

            var v69 = new ProtectionProfile
            {
                NecroBitGeneration = "legacy native",
                DecrypterVersion = "V69"
            };
            Assert.Equal("6.9", v69.ReactorVersion);
        }

        [Fact]
        public void ToJsonContainsProfileFields()
        {
            var profile = new ProtectionProfile
            {
                TargetPath = @"C:\samples\a b.exe",
                TargetSha256 = "deadbeef",
                RegisterVmDetected = true,
                RegisterVmKind = "copyD",
                RegisterVmPrograms = 4,
                RegisterVmMethodsRestored = 4,
                NecroBitDetected = true,
                NecroBitGeneration = "7.x body table",
                NecroBitBodiesRestored = 47
            };

            var json = profile.ToJson();

            Assert.Contains("\"tool\": \"NETReactorSlayer++\"", json);
            Assert.Contains("\"reactor_version\": \"7.7.2\"", json);
            Assert.Contains("\"kind\": \"copyD\"", json);
            Assert.Contains("\"methods_restored\": 4", json);
            Assert.Contains("\"generation\": \"7.x body table\"", json);
            Assert.Contains("\"target_path\": \"C:\\\\samples\\\\a b.exe\"", json);
        }

        [Fact]
        public void RoleMapMatchReturnsVersionedProfile()
        {
            var d = new RegVmProgram
            {
                Insns = new[]
                {
                    new RegVmInsn { Handler = 16 },
                    new RegVmInsn { Handler = 240 }
                }
            };
            Assert.Same(RegVmRoleMap.ProfileDInfo, RegVmRoleMap.Match(d));
            Assert.Equal("copyD", RegVmRoleMap.Match(d).Kind);

            var semantic = new RegVmProgram
            {
                PlainInsns = new[] { new RegVmPlainInsn(), new RegVmPlainInsn() },
                Insns = new[]
                {
                    new RegVmInsn { Handler = 6 },   // LdImm32 in the semantic map
                    new RegVmInsn { Handler = 230 }  // Return
                }
            };
            var match = RegVmRoleMap.Match(semantic);
            Assert.Same(RegVmRoleMap.SemanticInfo, match);
            Assert.Equal("semantic", match.Kind);
        }
    }
}
