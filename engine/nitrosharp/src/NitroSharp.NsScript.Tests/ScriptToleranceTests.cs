using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.Syntax.Markup;
using NitroSharp.NsScript.VM;
using Xunit;

namespace NitroSharp.NsScript.Tests;

/// <summary>
/// Regression tests for the Muramasa script quirks: wrong argument types must be
/// skipped instead of killing the thread, and the tone/shade/zoom operands must map
/// to the values the scripts expect.
/// </summary>
public sealed class ScriptToleranceTests
{
    private static (NsScriptVM Vm, NsScriptThreadState State, RecordingBuiltins Builtins) Compile(
        string script, string name = "tol")
    {
        var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, name + ".nss"), script, Encoding.UTF8);
        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule(name + ".nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, File.OpenRead(Path.Combine(outDir, "_globals")));
        var builtins = new RecordingBuiltins();
        NsScriptThreadState state = vm.CreateThread(name, "main")!.Value;
        return (vm, state, builtins);
    }

    private static RecordingBuiltins Run(string script, string name = "tol")
    {
        (NsScriptVM vm, NsScriptThreadState state, RecordingBuiltins builtins) = Compile(script, name);
        for (int i = 0; i < 2000; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        return builtins;
    }

    [Fact]
    public void UnknownToneNamesReachTheHostInsteadOfThrowing()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                SetTone("a", Monochrome);
                SetTone("a", Sepia);
                SetTone("a", NegaPosi);
                SetTone("a", KitanoBlue);
                SetTone("a", null);
            }
            """);

        Assert.Equal(
            [NsTone.Monochrome, NsTone.Sepia, NsTone.NegaPositive, NsTone.KitanoBlue, null],
            builtins.Tones);
    }

    [Fact]
    public void StringsAreTrueUnlessEmptyAndEqualTheConstantTheyName()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                $choice = "ask";
                if(!$choice){ SetTone("a", Sepia); }
                $choice = "";
                if(!$choice){ SetTone("a", Monochrome); }
                Array($roll, "BLACK", "WHITE");
                $back = $roll[0];
                if($back == "WHITE"){ SetTone("a", Sepia); }
                if($back == "BLACK"){ SetTone("a", NegaPosi); }
            }
            """);

        Assert.Equal([NsTone.Monochrome, NsTone.NegaPositive], builtins.Tones);
    }

    [Fact]
    public void EveryShadeGradeMapsToABlurPassCount()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                SetShade("a", EXTRALIGHT);
                SetShade("a", LIGHT);
                SetShade("a", MEDIUM);
                SetShade("a", SEMIHEAVY);
                SetShade("a", HEAVY);
                SetShade("a", EXTRAHEAVY);
                SetShade("a", NOMORE);
            }
            """);

        Assert.Equal([2u, 4u, 8u, 12u, 16u, 24u, 0u], builtins.BlurPasses);
    }

    [Fact]
    public void ZoomAcceptsRelativeScaleOperands()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                Zoom("a", 300, @250, @250, Dxl2, false);
                Zoom("a", 300, 2000, 2000, null, true);
            }
            """);

        Assert.Equal(2, builtins.Zooms.Count);
        Assert.True(builtins.Zooms[0].X.IsDelta);
        Assert.True(builtins.Zooms[0].Y.IsDelta);
        Assert.Equal(250f, builtins.Zooms[0].X.Numerator);
        Assert.False(builtins.Zooms[1].X.IsDelta);
        Assert.Equal(2000f, builtins.Zooms[1].X.Numerator);
    }

    [Fact]
    public void FadeWithBooleanInTheEaseSlotTreatsItAsWaitFlag()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                Fade("a", 0, 0, false);
                Fade("a", 300, 1000, null, true);
            }
            """);

        Assert.Equal(2, builtins.Fades.Count);
        Assert.Equal(NsEaseFunction.Linear, builtins.Fades[0].Ease);
        Assert.Equal(TimeSpan.Zero, builtins.Fades[0].Wait);
        Assert.Equal(NsEaseFunction.Linear, builtins.Fades[1].Ease);
        Assert.Equal(TimeSpan.FromMilliseconds(300), builtins.Fades[1].Wait);
    }

    [Fact]
    public void MoveWithFourOperandsKeepsCoordinates()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                Move("a", 0, 0, -100, false);
                Move("a", 300, @0, @60, null, Axl1);
            }
            """);

        Assert.Equal(2, builtins.Moves.Count);
        Assert.Equal(0f, builtins.Moves[0].X);
        Assert.Equal(-100f, builtins.Moves[0].Y);
        Assert.Equal(NsEaseFunction.Linear, builtins.Moves[0].Ease);
        Assert.Equal(NsEaseFunction.QuadraticEaseIn, builtins.Moves[1].Ease);
    }

    [Fact]
    public void BadArgumentSkipsTheCallAndExecutionContinues()
    {
        // The 5th operand of SetFont is the weight; a string there cannot be
        // converted, so the call is skipped. The following SetTone must still run.
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                SetFont("f", 18, #FFFFFF, #000000, "bogus", None);
                SetTone("a", Sepia);
            }
            """);

        Assert.Equal([NsTone.Sepia], builtins.Tones);
    }

    [Fact]
    public void EngineFailuresStillPropagate()
    {
        (NsScriptVM vm, NsScriptThreadState state, ThrowingBuiltins builtins) = CompileThrowing("""
            chapter main
            {
                SetTone("a", Sepia);
            }
            """);

        Assert.Throws<InvalidOperationException>(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
            }
        });
    }

    private static (NsScriptVM Vm, NsScriptThreadState State, ThrowingBuiltins Builtins) CompileThrowing(
        string script)
    {
        var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "boom.nss"), script, Encoding.UTF8);
        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule("boom.nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, File.OpenRead(Path.Combine(outDir, "_globals")));
        return (vm, vm.CreateThread("boom", "main")!.Value, new ThrowingBuiltins());
    }

    [Fact]
    public void UnknownMarkupTagKeepsItsText()
    {
        MarkupContent content = MarkupContent.Parse(
            "有新鲜的<VALUE name=$材料名前>。", out HashSet<string> unsupported);
        Assert.Contains("VALUE", unsupported, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("有新鲜的。", Flatten(content));
    }

    [Fact]
    public void ClosingTagIsCaseInsensitive()
    {
        MarkupContent content = MarkupContent.Parse("<FONT size=\"32\">喂!!</Font>", out _);
        Assert.Equal("喂!!", Flatten(content));
    }

    [Fact]
    public void QuotedAttributeValuesKeepTheirSpaces()
    {
        MarkupContent content = MarkupContent.Parse("<RUBY text=\"law and justice\">法与正义</RUBY>。", out _);
        var ruby = Assert.IsType<RubyElement>(content.Children[0]);
        Assert.Equal("law and justice", ruby.RubyText);
        Assert.Equal("法与正义。", Flatten(content));
    }

    [Fact]
    public void StrayWordsInsideATagDoNotBreakTheLine()
    {
        MarkupContent content = MarkupContent.Parse("<RUBY TEXT=\"a\"DVD\"\">影碟</RUBY>。", out _);
        Assert.Equal("影碟。", Flatten(content));
    }

    private static string Flatten(MarkupNode node)
    {
        var sb = new StringBuilder();
        switch (node)
        {
            case MarkupText text:
                sb.Append(text.Text);
                break;
            case MarkupContent content:
                foreach (MarkupNode child in content.Children) { sb.Append(Flatten(child)); }
                break;
            case FontElement font:
                sb.Append(Flatten(font.Content));
                break;
            case RubyElement ruby:
                sb.Append(Flatten(ruby.RubyBase));
                break;
            case ItalicElement italic:
                sb.Append(Flatten(italic.Content));
                break;
        }

        return sb.ToString();
    }

    private sealed class RecordingBuiltins : BuiltInFunctions
    {
        public List<NsTone?> Tones { get; } = [];
        public List<uint> BlurPasses { get; } = [];
        public List<(NsRational X, NsRational Y)> Zooms { get; } = [];
        public List<(NsEaseFunction Ease, TimeSpan Wait)> Fades { get; } = [];
        public List<(float X, float Y, NsEaseFunction Ease)> Moves { get; } = [];

        public override void SetTone(in EntityQuery query, NsTone? tone) => Tones.Add(tone);
        public override void BoxBlur(in EntityQuery query, uint nbPasses) => BlurPasses.Add(nbPasses);

        public override void Zoom(
            in EntityQuery query, TimeSpan duration, NsRational dstScaleX, NsRational dstScaleY,
            NsEaseFunction easeFunction, TimeSpan waitTimeout)
            => Zooms.Add((dstScaleX, dstScaleY));

        public override void Fade(
            in EntityQuery query, TimeSpan duration, NsRational dstOpacity,
            NsEaseFunction easeFunction, TimeSpan waitTimeout)
            => Fades.Add((easeFunction, waitTimeout));

        public override void Move(
            in EntityQuery query, TimeSpan duration, NsCoordinate dstX, NsCoordinate dstY,
            NsEaseFunction easeFunction, TimeSpan waitTimeout)
            => Moves.Add((dstX.Value.pos, dstY.Value.pos, easeFunction));
    }

    private sealed class ThrowingBuiltins : BuiltInFunctions
    {
        public override void SetTone(in EntityQuery query, NsTone? tone)
            => throw new InvalidOperationException("engine defect");
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "n2tol-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
