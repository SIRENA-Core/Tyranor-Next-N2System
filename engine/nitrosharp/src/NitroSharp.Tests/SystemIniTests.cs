using System.IO;
using System.Text;
using Xunit;

namespace NitroSharp.Tests;

public sealed class SystemIniTests
{
    [Fact]
    public void ReadsNumbersPastCommentsAndForeignText()
    {
        byte[] file = [
            .. Encoding.ASCII.GetBytes("; bgm_volume = 1\r\n["), 0x83, 0x54, .. Encoding.ASCII.GetBytes("]\r\n"),
            .. Encoding.ASCII.GetBytes("bgm_volume = 600\r\nword_in_row=26\r\nse_volume = loud\r\nvoice_volume=5000\r\n")
        ];
        SystemIni ini = SystemIni.Parse(new MemoryStream(file));

        Assert.Equal(600, ini.Number("bgm_volume", 0, 1000, fallback: 1000));
        Assert.Equal(26, ini.Number("word_in_row", 8, 200, fallback: 32));
        Assert.Equal(1000, ini.Number("se_volume", 0, 1000, fallback: 1000));
        Assert.Equal(1000, ini.Number("voice_volume", 0, 1000, fallback: 1000));
        Assert.Equal(32, SystemIni.Empty.Number("word_in_row", 8, 200, fallback: 32));
    }
}
