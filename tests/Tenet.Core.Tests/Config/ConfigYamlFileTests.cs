using Tenet.Core.Config.Yaml;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Config;

// The reader never trusts a stream's reported length: a repository can point the config at /dev/zero (length 0,
// endless) or at a file that grows after it was measured (FR-19).
public sealed class ConfigYamlFileTests
{
    private const string Label = ".tenet/config.yml";

    [Theory]
    [InlineData(0L)]
    [InlineData(10L)]
    public void FR19_StreamThatLiesAboutItsLength_IsReadOnlyUpToTheCap(long reportedLength)
    {
        var stream = new EndlessStream(reportedLength);

        var result = ConfigYamlFile.ReadBounded(stream, Label);

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("larger than 65536 bytes", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(ConfigLimits.MaxFileBytes + 1, stream.BytesRead);
    }

    // A pipe, a terminal or /dev/stdin cannot seek; reading it could block a hook, so it is refused unread.
    [Fact]
    public void FR19_StreamThatCannotSeek_IsRefusedWithoutReading()
    {
        var stream = new EndlessStream(0, canSeek: false);

        var result = ConfigYamlFile.ReadBounded(stream, Label);

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Equal(0, stream.BytesRead);
    }

    [Fact]
    public void StreamWithinTheCap_IsReadAsUtf8()
    {
        var bytes = "﻿version: 1\n# café\n"u8.ToArray();

        var result = ConfigYamlFile.ReadBounded(new MemoryStream(bytes), Label);

        Assert.Equal("version: 1\n# café\n", result.Value);
    }

    /// <summary>A seekable stream of endless 'a' bytes that reports a fixed (wrong) length, like /dev/zero.</summary>
    private sealed class EndlessStream(long reportedLength, bool canSeek = true) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => canSeek;

        public override bool CanWrite => false;

        public override long Length => canSeek ? reportedLength : throw new NotSupportedException();

        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            BytesRead += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
