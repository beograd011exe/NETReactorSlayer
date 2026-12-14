using System.IO;
using System.Linq;
using NETReactorSlayer.Core;
using NETReactorSlayer.Core.Stages;
using NETReactorSlayer.De4dot;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class RandomNameCheckerTests
    {
        [Theory]
        [InlineData("GetSHA256")]
        [InlineData("ReadInt32")]
        [InlineData("FromBase64")]
        [InlineData("Win32Error")]
        [InlineData("CryptoHandlerHelper")]
        [InlineData("isEnabled")]
        public void ReadableNamesAreKept(string name) => Assert.True(RandomNameChecker.LooksReadable(name));

        [Theory]
        [InlineData("qXJ8kFz2Lm")]
        [InlineData("kLmNoPqRsT")]
        [InlineData("AbEcIdOfUg")]
        [InlineData("x7Kp2QwZr9")]
        [InlineData("aB3cD4eF5gH6")]
        public void RandomNamesAreNotReadable(string name) => Assert.False(RandomNameChecker.LooksReadable(name));
    }

    public class OptionsTests : System.IDisposable
    {
        private readonly string _file = Path.GetTempFileName();

        public void Dispose() => File.Delete(_file);

        private bool HasStage<T>(Options options) => options.Stages.Any(x => x is T);

        [Fact]
        public void TrailingBareFlagsAreApplied()
        {
            var options = new Options(new[] { _file, "--dont-rename", "--no-pause" });
            Assert.True(options.NoPause);
            Assert.False(options.SymbolRenamer);
            Assert.False(HasStage<SymbolRenamer>(options));
        }

        [Fact]
        public void DontRenameFalseKeepsRenaming()
        {
            var options = new Options(new[] { _file, "--dont-rename", "false" });
            Assert.True(HasStage<SymbolRenamer>(options));
        }

        [Fact]
        public void GuiRenameUncheckedDisablesRenaming()
        {
            // The GUI sends "--rename ntmfe False" when the Rename box is unchecked.
            var options = new Options(new[] { _file, "--rename", "ntmfe", "False", "--no-pause", "True" });
            Assert.False(HasStage<SymbolRenamer>(options));
            Assert.True(options.NoPause);
        }

        [Fact]
        public void StageFlagsAndUnknownArgs()
        {
            var options = new Options(new[] { _file, "--dec-strings", "False", "--static-only", "--bogus" });
            Assert.False(HasStage<StringDecrypter>(options));
            Assert.True(options.StaticOnly);
            Assert.Equal(new[] { "--bogus" }, options.UnknownArguments);
            Assert.Equal(Path.GetFullPath(_file), options.SourcePath);
        }
    }
}
