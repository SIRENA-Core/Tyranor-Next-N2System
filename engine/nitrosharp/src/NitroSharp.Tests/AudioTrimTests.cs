using NitroSharp.Media;
using Xunit;

namespace NitroSharp.Tests;

public sealed class AudioTrimTests
{
    [Theory]
    [InlineData(2, new byte[] { 3, 4 })]
    [InlineData(0, new byte[] { 1, 2, 3, 4 })]
    // A loop start beyond the decoded frame leaves nothing instead of throwing.
    [InlineData(9, new byte[0])]
    public void SamplesBeforeTheLoopStartAreDropped(int offset, byte[] expected)
    {
        byte[] samples = [1, 2, 3, 4, 0, 0];

        int length = MediaStream.DropLeading(samples, 4, offset);

        Assert.Equal(expected, samples[..length]);
    }
}
