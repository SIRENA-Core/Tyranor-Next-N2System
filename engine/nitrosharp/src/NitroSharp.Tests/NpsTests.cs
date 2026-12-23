using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NitroSharp.Content;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Compiler;
using NitroSharp.Nps;
using Xunit;

namespace NitroSharp.Tests;

/// <summary>PK2 archives and the NPS scripts of the games that use them.</summary>
public sealed class NpsTests : IDisposable
{
    private static readonly Encoding s_sjis = GameEncoding.Get("shift_jis");
    private static readonly Encoding s_gbk = GameEncoding.Get("gbk");
    private readonly string _root = Directory.CreateTempSubdirectory("nps").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Pk2_ReadsDeflatedAndStoredEntries()
    {
        byte[] script = s_gbk.GetBytes("<clear>正文<k>");
        byte[] image = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10];
        string path = WritePk2("a.pk2", ("脚本1.nps", script, true), ("背景_夜.PNG", image, false));

        using MemoryMappedFile file = Map(path);
        using Pk2File archive = Pk2File.TryLoad(file, s_gbk)!;

        // Names are Shift-JIS even when the text is not, and are looked up in any case.
        Assert.Equal(["脚本1.nps", "背景_夜.png"], archive.EnumerateFiles());
        Assert.Equal(script, Read(archive.OpenStream("脚本1.NPS")));
        Assert.Equal(image, Read(archive.OpenStream("背景_夜.png")));
        Assert.False(archive.Contains("_test.pk2"));
        Assert.Throws<FileNotFoundException>(() => archive.OpenStream("none"));
    }

    [Fact]
    public void Pk2_RejectsOtherAndBrokenFiles()
    {
        string other = Path.Combine(_root, "other");
        File.WriteAllBytes(other, "NPA\u0001 and so on"u8.ToArray());
        using (MemoryMappedFile file = Map(other)) { Assert.Null(Pk2File.TryLoad(file, s_sjis)); }

        byte[] bytes = File.ReadAllBytes(WritePk2("b.pk2", ("a.nps", new byte[100], false)));
        int index = bytes.AsSpan().IndexOf("INDX"u8);
        // Size of the second table row.
        BitConverter.TryWriteBytes(bytes.AsSpan(index + 8 + 12 + 4), 0x7FFFFFFF);
        string broken = Path.Combine(_root, "broken");
        File.WriteAllBytes(broken, bytes);
        using (MemoryMappedFile file = Map(broken))
        {
            Assert.Throws<ArchiveException>(() => Pk2File.TryLoad(file, s_sjis));
        }
    }

    [Fact]
    public void PicturesWaitForTheWipe()
    {
        string code = Translate("""
            <background src="夜"><BOX TYPE=1>「一」<k><bustup name="甲" face="笑" align="right">
            <LAYER SRC="#ffffff" TRANSPARENT="50"><wipe effect="fade" time="7">
            """);

        int text = code.IndexOf("「一」<k>", StringComparison.Ordinal);
        int begin = code.IndexOf("NpsWipeBegin(700);", StringComparison.Ordinal);
        int background = code.IndexOf("NpsPicture(\"NpsBackground\",100,\"image/夜\",1000);", StringComparison.Ordinal);
        int figure = code.IndexOf("NpsFigure(\"NpsRight\",220,560,\"image/甲_笑\");", StringComparison.Ordinal);
        int layer = code.IndexOf("NpsColor(\"NpsLayer2\",320,\"#ffffff\",500);", StringComparison.Ordinal);
        int end = code.IndexOf("NpsWipeEnd(700);", StringComparison.Ordinal);
        Assert.True(0 < text && text < begin && begin < background && background < figure && figure < layer && layer < end, code);
        Assert.Contains("NpsSetBox(1,2,300,113);", code);
    }

    [Fact]
    public void SoundInsideAPageGoesWithTheText()
    {
        string code = Translate("前<k><se src=\"鈴\" mode=\"on\" option=\"single\">後<k><bgm src=\"曲\" mode=\"fadeout\" option=\"Loop\">");

        Assert.Contains("前<k>{NpsPlaySound(\"sound/鈴\",0,false);}後<k>", code);
        Assert.Contains("NpsStopMusic(2000);", code);
        Assert.Equal(1, Count(code, "NpsText();"));
    }

    [Fact]
    public void TextFlowsOnUntilTheWindowIsFull()
    {
        // The default window takes 5 lines of 30 characters.
        string line = new('字', 60);
        string code = Translate($"{line}<k>\r\n{line}\r\n<k>{line}<k>");
        Assert.Contains($"{line}<k>{line}<k>\n\n{line}<k>", code);

        // More than a window at once is split instead of running over the edge.
        code = Translate(new string('字', 200) + "<k>");
        Assert.Contains(new string('字', 150) + "<k>\n\n" + new string('字', 50) + "<k>", code);
    }

    [Fact]
    public void RubyAndSpecialCharactersSurvive()
    {
        string code = Translate("<R ALT=\"よみ\">字</R>{a}//[b]<!-- <bgm src=\"x\"> --><!--<bgm src=\"y\">><!--注>c<unknown><k>", out List<string> warnings);
        Assert.Contains("<RUBY text=\"よみ\">字</RUBY>｛a｝／／［b］c<k>", code);
        Assert.DoesNotContain("NpsPlayMusic", code);
        Assert.Equal(["unknown tag <unknown>"], warnings);
    }

    [Fact]
    public void TranslatedScriptKeepsShiftJisFileNames()
    {
        // The text is GBK while the attribute still holds the original bytes.
        byte[] script = [.. s_gbk.GetBytes("汉字"), .. "<k><background src=\""u8, .. s_sjis.GetBytes("桃園・夜"), .. "\"><wipe time=\"0\">"u8];
        string code = NpsTranslator.Translate("a", script, s_gbk, [], x => "image/" + s_sjis.GetString(x), _ => null);
        Assert.Contains("汉字<k>", code);
        Assert.Contains("\"image/桃園・夜\"", code);
    }

    [Fact]
    public void DamagedFileNameFindsTheClosestFile()
    {
        string[] files = ["image/b_関帝廟_夜.jpg", "image/b_桃園_昼夢.jpg", "image/b_桃園_夜廃墟.jpg"];
        // One character was replaced by a GBK one of the same length.
        byte[] name = s_sjis.GetBytes("B_関帝廟_夜");
        s_gbk.GetBytes("帝").CopyTo(name, 4);
        Assert.Equal(files[0], NpsScripts.FindClosest(files, name));
        Assert.Null(NpsScripts.FindClosest(files, s_sjis.GetBytes("c_刀の打ち合い")));
        // Two equally close files say nothing.
        Assert.Null(NpsScripts.FindClosest(["a_bcdefg1.wav", "a_bcdefg2.wav"], "a_bcdefg3"u8.ToArray()));
    }

    [Fact]
    public void AttributeWithOneQuoteIsRead()
    {
        Assert.Equal("夜", NpsTag.Parse(s_sjis.GetBytes("background src=夜\"")).Text("src", s_sjis));
        Assert.Equal(7, NpsTag.Parse("WIPE effect = \"fade\"  TIME=\"7\""u8).Number("time", 0));
    }

    [Fact]
    public void ReadsTextWindows()
    {
        NpsBox[] boxes = NpsScripts.ReadBoxes(new MemoryStream(
            "[BOX0]\r\nBoxLeft\t\t=40\r\nBoxtop=400\r\nframename\t=\r\n[BOX2]\r\nBoxWidth=480\r\nBoxHeight\t=113\r\n"u8.ToArray()));
        Assert.Equal([new NpsBox(40, 400, 720, 180), NpsBox.Default, new NpsBox(40, 400, 480, 113)], boxes);
    }

    [Fact]
    public void WholeGameCompiles()
    {
        WritePk2("SCRIPT.PK2",
            ("textbox.ini", "[BOX0]\r\nBoxLeft=40\r\n"u8.ToArray(), true),
            ("脚本1.nps", s_gbk.GetBytes("<clear><background src=\"#000000\"><wipe time=\"3\"><whiteout><wait time=\"1\">正文<k><a href=\"").Concat(s_sjis.GetBytes("脚本2")).Concat("\">"u8.ToArray()).ToArray(), true),
            ("脚本2.nps", s_gbk.GetBytes("<bgm src=\"uta\" mode=\"fadein\">完<k><scroll>"), true));
        WritePk2("IMAGE.PK2", ("title.png", new byte[8], false), ("staff.jpg", new byte[8], false));
        WritePk2("SOUND.PK2", ("uta.wav", new byte[8], false));
        MountPoint[] mounts = new[] { ("nss", "SCRIPT.PK2"), ("image", "IMAGE.PK2"), ("sound", "SOUND.PK2") }
            .Select(x => new MountPoint { MountName = x.Item1, ArchiveName = x.Item2, FileNamesIni = null }).ToArray();
        using var content = new ContentManager(_root, null, mounts, s_gbk);
        NpsSettings settings = NpsSettings.Read(JsonDocument.Parse("""
            {
              "startScript": "脚本1",
              "title": {
                "background": "title", "music": "uta", "clickSound": "none",
                "start": { "image": "start", "x": 1, "y": 2 },
                "load": { "image": "load", "x": 3, "y": 4 },
                "exit": { "image": "exit", "x": 5, "y": 6 }
              },
              "credits": ["staff", "missing"],
              "creditsEnd": "title"
            }
            """).RootElement);
        var warnings = new List<string>();
        var scripts = new NpsScripts(settings, content, "nss", "VL Gothic", s_gbk, warnings.Add);

        var resolver = new DefaultSourceReferenceResolver(Path.Combine(_root, "nss"), scripts.Names, scripts.TryOpen);
        var session = new CompilationSession(new Compilation(resolver, NpsScripts.OutputEncoding));
        SourceModuleSymbol[] modules = scripts.Names.Select(session.Compilation.GetSourceModule).ToArray();
        Assert.Empty(session.Compile(modules, _ => new MemoryStream()));
        Assert.Empty(warnings);

        string source = new StreamReader(scripts.TryOpen("nps_settings.nss")!).ReadToEnd();
        Assert.Contains("$NpsStartScript = \"nss/脚本1.nss\";", source);
        Assert.Contains("NpsCreditsAdd(\"NpsRoll01\",\"image/staff.jpg\");", source);
        Assert.DoesNotContain("NpsRoll02", source);
        string story = new StreamReader(scripts.TryOpen("脚本1.nss")!).ReadToEnd();
        Assert.Contains("$NpsNext = \"nss/脚本2.nss\";", story);
    }

    [Theory]
    [InlineData(false, "shift_jis", "VL Gothic", "SCRIPT.PK2")]
    [InlineData(true, "gbk", "黑体", "script.chs")]
    public void TranslatedScriptArchiveReplacesTheOriginalOnlyWhenPresent(
        bool present, string encoding, string font, string scripts)
    {
        if (present) { File.WriteAllBytes(Path.Combine(_root, "script.chs"), []); }
        var json = new JsonObject
        {
            ["activeProfile"] = null,
            ["designResolution"] = "800x600",
            ["encoding"] = "shift_jis"
        };
        foreach ((string key, string value) in new[]
        {
            ("product.name", "game"), ("product.displayName", "game"), ("dev.contentRoot", _root),
            ("font.family", "VL Gothic"), ("icons.waitLine", "a%d#2"), ("icons.waitPage", "a%d#2"),
            ("icons.waitAuto", "a%d#2"), ("icons.backlogVoice", "a%d#2")
        })
        {
            json[key] = value;
        }
        json["dev.mounts"] = JsonNode.Parse("""
            [
              { "mount": "nss", "archive": "script.chs", "encoding": "gbk", "font.family": "黑体" },
              { "mount": "image", "archive": "IMAGE.PK2" },
              { "mount": "nss", "archive": "SCRIPT.PK2" }
            ]
            """);

        GameProfile read = GameProfile.Read(new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString())));

        Assert.Equal(encoding, read.EncodingName);
        Assert.Equal(font, read.FontFamily);
        Assert.Equal(["IMAGE.PK2", scripts], read.MountPoints!.Select(x => x.ArchiveName).Order(StringComparer.Ordinal));
    }

    private static string Translate(string script) => Translate(script, out _);

    private static string Translate(string script, out List<string> warnings)
    {
        warnings = [];
        return NpsTranslator.Translate(
            "test", s_sjis.GetBytes(script), s_sjis, [NpsBox.Default, new NpsBox(1, 2, 300, 113)],
            x => "image/" + s_sjis.GetString(x), x => "sound/" + s_sjis.GetString(x), warnings.Add);
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    private static MemoryMappedFile Map(string path) => MemoryMappedFile.CreateFromFile(
        path, FileMode.Open, mapName: null, capacity: 0, MemoryMappedFileAccess.Read);

    private static byte[] Read(Stream stream)
    {
        using (stream)
        {
            var result = new MemoryStream();
            stream.CopyTo(result);
            return result.ToArray();
        }
    }

    private string WritePk2(string fileName, params (string Name, byte[] Content, bool Deflate)[] files)
    {
        byte[] names = Deflate(s_sjis.GetBytes(string.Join('\r', files.Select(x => x.Name).Prepend("_test.PK2")) + "\r"));
        byte[][] data = files.Select(x => x.Deflate ? Deflate(x.Content) : x.Content).ToArray();
        string path = Path.Combine(_root, fileName);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("ARCV"u8);
        writer.Write(names.Length);
        writer.Write(names);
        writer.Write("INDX"u8);
        writer.Write((files.Length + 1) * 12);
        int offset = 8 + names.Length + 8 + (files.Length + 1) * 12 + 8;
        foreach (int size in data.Select(x => x.Length).Prepend(0))
        {
            writer.Write(offset);
            writer.Write(size);
            writer.Write(0x48EA534F);
            offset += size;
        }
        writer.Write("DATA"u8);
        writer.Write(0);
        foreach (byte[] item in data) { writer.Write(item); }
        return path;
    }

    private static byte[] Deflate(byte[] content)
    {
        var result = new MemoryStream();
        result.Write(BitConverter.GetBytes(content.Length | 'Z' << 24));
        using (var zlib = new ZLibStream(result, CompressionLevel.Optimal, leaveOpen: true)) { zlib.Write(content); }
        return result.ToArray();
    }
}
