using NETReactorSlayer.Core.Stages;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class NecroBit77Tests
    {
        // The NET Reactor 7.x section-2 header keystream is a MurmurHash3 finalizer whose C# port relies on
        // 32-bit overflow and a logical (unsigned) right shift. These are the values observed on a real 7.7.2
        // sample for the 3-int body-header reader (ctr = 2); a regression in the bit-math would change them.
        [Theory]
        [InlineData(0, 2, unchecked((int)0xe7b3f75e))]
        [InlineData(1, 2, unchecked((int)0xcd6e27e9))]
        [InlineData(2, 2, unchecked((int)0x7ccbc834))]
        public void KeystreamMatchesRealSample(int idx, int ctr, int expected)
        {
            Assert.Equal(expected, MethodDecrypter.NecroBit77Key(idx, ctr));
        }

        [Fact]
        public void KeystreamHighBitAlwaysSet()
        {
            // The finalizer ORs in 0x40000000, so bit 30 is set for every field/counter.
            for (var idx = 0; idx < 8; idx++)
                for (var ctr = 0; ctr < 3; ctr++)
                    Assert.NotEqual(0, MethodDecrypter.NecroBit77Key(idx, ctr) & 0x40000000);
        }
    }
}
