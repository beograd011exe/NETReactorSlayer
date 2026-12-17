using System;
using System.IO;
using System.IO.Compression;
using NETReactorSlayer.Core.Helper;
using Xunit;

namespace NETReactorSlayer.Tests
{
    public class PayloadDecompressorTests
    {
        /// <summary>A minimal stand-in for the payload: something that starts with the DOS header.</summary>
        private static byte[] FakeModule()
        {
            var data = new byte[4096];
            data[0] = (byte)'M';
            data[1] = (byte)'Z';
            for (var i = 2; i < data.Length; i++)
                data[i] = (byte)(i * 31);
            return data;
        }

        private static byte[] RawDeflate(byte[] data)
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
                deflate.Write(data, 0, data.Length);
            return output.ToArray();
        }

        /// <summary>
        /// The regression this file exists for: NE 6.x stores the payload as raw deflate, and the codec chain
        /// used to stop at Brotli, which returns an empty buffer instead of throwing on foreign data.
        /// </summary>
        [Fact]
        public void UnpacksRawDeflatePayload()
        {
            var payload = FakeModule();
            Assert.Equal(payload, PayloadDecompressor.Decompress(RawDeflate(payload)));
        }

        /// <summary>QuickLZ "stored" (uncompressed) block: signature at both ends, no compression flag.</summary>
        [Fact]
        public void UnpacksUncompressedQuickLzBlock()
        {
            var payload = FakeModule();
            const int signature = 0x5A4C4351;
            const int headerLength = 32;
            // header | payload | 4-byte trailing signature
            var block = new byte[headerLength + payload.Length + 4];

            BitConverter.GetBytes(signature).CopyTo(block, 0);
            BitConverter.GetBytes(block.Length).CopyTo(block, 8);
            BitConverter.GetBytes(payload.Length).CopyTo(block, 12);
            BitConverter.GetBytes(0).CopyTo(block, 16); // isDataCompressed = false
            payload.CopyTo(block, headerLength);
            BitConverter.GetBytes(signature).CopyTo(block, block.Length - 4);

            Assert.Equal(payload, PayloadDecompressor.Decompress(block));
        }

        [Fact]
        public void ReturnsNullForUnrecognisedPayload()
        {
            var noise = new byte[2048];
            var random = new Random(1234);
            random.NextBytes(noise);

            Assert.Null(PayloadDecompressor.Decompress(noise));
        }

        /// <summary>Decompressing fine but not being a module is not success either.</summary>
        [Fact]
        public void ReturnsNullWhenPayloadIsNotAModule()
        {
            var notAModule = new byte[4096];
            Assert.Null(PayloadDecompressor.Decompress(RawDeflate(notAModule)));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(0x40)]
        public void RejectsTruncatedInput(int length)
        {
            Assert.Null(PayloadDecompressor.Decompress(new byte[length]));
        }
    }
}
