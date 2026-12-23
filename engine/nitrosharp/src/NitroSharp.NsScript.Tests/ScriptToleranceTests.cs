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
        string script, string name = "tol", bool requireClean = false)
    {
        var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, name + ".nss"), script, Encoding.UTF8);
        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule(name + ".nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => requireClean || d.Severity == DiagnosticSeverity.Error));

        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, File.OpenRead(Path.Combine(outDir, "_globals")));
        var builtins = new RecordingBuiltins();
        NsScriptThreadState state = vm.CreateThread(name, "main")!.Value;
        return (vm, state, builtins);
    }

    private static RecordingBuiltins Run(string script, string name = "tol", bool requireClean = false)
    {
        (NsScriptVM vm, NsScriptThreadState state, RecordingBuiltins builtins) = Compile(script, name, requireClean);
        for (int i = 0; i < 2000; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        return builtins;
    }

    [Theory]
    [InlineData("function Setup();\n{\n    SetTone(\"a\", Sepia);\n}\nfunction Later()\n{\n    SetTone(\"b\", Sepia);\n}")]
    [InlineData("function Setup()\n{\n    $b = 1;\n    if($b){ $a = 0;}else {$a = 0);}\n    SetTone(\"a\", Sepia);\n}\nfunction Later()\n{\n    SetTone(\"b\", Sepia);\n}")]
    [InlineData("function Setup\n{\n    SetTone(\"a\", Sepia);\n}\nfunction Later()\n{\n    SetTone(\"b\", Sepia);\n}")]
    [InlineData("function Setup()\n{\n    if(0){ } else(){ SetTone(\"a\", Sepia); }\n}\nfunction Later()\n{\n    SetTone(\"b\", Sepia);\n}")]
    public void StrayPunctuationDoesNotSwallowLaterFunctions(string functions)
    {
        string script = "chapter main\n{\n    Setup();\n    Later();\n}\n" + functions;
        var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "tol.nss"), script, Encoding.UTF8);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        compilation.Emit([compilation.GetSourceModule("tol.nss")], outDir, "_globals");

        var vm = new NsScriptVM(new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8),
            File.OpenRead(Path.Combine(outDir, "_globals")));
        var builtins = new RecordingBuiltins();
        NsScriptThreadState state = vm.CreateThread("tol", "main")!.Value;
        for (int i = 0; i < 2000; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        Assert.Equal(2, builtins.Tones.Count);
    }

    [Theory]
    [InlineData("Substr(\"0101h.nss\", 0, Strstr(\"0101h.nss\", \".nss\") - 1)", "0101h")]
    [InlineData("Substr(\"B_bg\", 0, 2)", "B_")]
    [InlineData("100 + RANDOM(1)", "100")]
    [InlineData("Substr(\"ab\", 1, 9)", "b")]
    [InlineData("Strstr(\"bu01\", \"bu\") * 100 + Strstr(\"ev\", \"bg\") * 10 + Strlen(\"鬼哭街\")", "103")]
    public void StringFunctionsUseTheOriginalPositions(string expression, string expected)
    {
        (NsScriptVM vm, NsScriptThreadState state, RecordingBuiltins builtins) =
            Compile("chapter main\n{\n    $SYSTEM_result = " + expression + ";\n}\n");
        for (int i = 0; i < 100; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        Assert.Equal(expected, vm.GetGlobal("SYSTEM_result").ConvertToString());
    }

    [Theory]
    [InlineData("10 - 3 - 2", "5")]
    [InlineData("10 - (3 - 2)", "9")]
    [InlineData("2 - 3 + 4", "3")]
    [InlineData("100 / 10 / 2", "5")]
    [InlineData("100 / 10 * 2", "20")]
    [InlineData("\"st\" + 1 + 2", "st12")]
    public void OperatorsOfOneRankAreEvaluatedFromTheLeft(string expression, string expected)
    {
        (NsScriptVM vm, NsScriptThreadState state, RecordingBuiltins builtins) =
            Compile("chapter main\n{\n    $SYSTEM_result = " + expression + ";\n}\n");
        for (int i = 0; i < 100; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        Assert.Equal(expected, vm.GetGlobal("SYSTEM_result").ConvertToString());
    }

    // What extra_cglibrary.nss of Demonbane has: a bracket for a brace, and "[]".
    [Fact]
    public void ABranchOpenedWithABracketKeepsTheRestOfTheScript()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                $n = 1;
                if($n > 1){
                    SetTone("a", Sepia);
                }else[
                    SetTone("b", Sepia);
                }
                if($n == 1)[ SetTone("c", Sepia); }
                Later();
            }
            function Later() { SetTone("d", Sepia); }
            """, requireClean: true);

        Assert.Equal(3, builtins.Tones.Count);
    }

    [Fact]
    public void AnEmptyArrayLiteralDropsTheOldElements()
    {
        (NsScriptVM vm, NsScriptThreadState state, RecordingBuiltins builtins) = Compile("""
            chapter main
            {
                Array($a, "x", "y", "z");
                $a = [];
                $SYSTEM_empty = Count($a);
                Array($a);
                $a[0] = "w";
                $SYSTEM_one = Count($a);
                $SYSTEM_first = $a[0];
            }
            """, requireClean: true);
        for (int i = 0; i < 100; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        Assert.Equal("0", vm.GetGlobal("SYSTEM_empty").ConvertToString());
        Assert.Equal("1", vm.GetGlobal("SYSTEM_one").ConvertToString());
        Assert.Equal("w", vm.GetGlobal("SYSTEM_first").ConvertToString());
    }

    [Fact]
    public void SoundEffectSetColorAndEndSceneAreBuiltIn()
    {
        RecordingBuiltins builtins = Run("""
            chapter main
            {
                SoundEffect("SE01", "SEWERPIPE");
                SoundEffect("BGM", "Echo", 60, 70, 170, 170);
                SoundEffect("SE01", null);
                $color = "c7cfcf";
                SetColor("@st01", $color);
                EndScene();
            }
            """, requireClean: true);

        Assert.Equal(["SE01 SEWERPIPE ", "BGM Echo 60,70,170,170", "SE01  "], builtins.Effects);
        Assert.Equal(NsColor.FromRgb(0xc7cfcf), Assert.Single(builtins.Colors));
        Assert.Equal(1, builtins.EndedScenes);
    }

    [Fact]
    public void AScriptsOwnEndSceneIsTheOneCalled()
    {
        RecordingBuiltins builtins = Run("""
            chapter main { EndScene(); }
            function EndScene() { SetTone("a", Sepia); }
            """);

        Assert.Single(builtins.Tones);
        Assert.Equal(0, builtins.EndedScenes);
    }

    [Theory]
    [InlineData("\"a\" + $never + \".png\"", "a.png")]
    [InlineData("$never + \"b\"", "b")]
    [InlineData("\"n\" + ($never + 1)", "n1")]
    public void NeverAssignedVariablesAddNothingToStrings(string expression, string expected)
    {
        (NsScriptVM vm, NsScriptThreadState state, RecordingBuiltins builtins) =
            Compile("chapter main\n{\n    $SYSTEM_result = " + expression + ";\n}\n");
        for (int i = 0; i < 100; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        Assert.Equal(expected, vm.GetGlobal("SYSTEM_result").ConvertToString());
    }

    [Theory]
    // A process body: calling it directly would never return.
    [InlineData("begin:\n    while(1){ Wait(1); }", 1)]
    // A loop the script can leave, and an ordinary function with the label, still run.
    [InlineData("begin:\n    while(1){ SetTone(\"a\", Sepia); break; }", 2)]
    [InlineData("begin:\n    SetTone(\"a\", Sepia);", 2)]
    public void DirectCallsToEndlessProcessBodiesReturn(string body, int tones)
    {
        RecordingBuiltins builtins = Run(
            "chapter main\n{\n    Body();\n    SetTone(\"b\", Sepia);\n}\nfunction Body()\n{\n    " + body + "\n}\n");

        Assert.Equal(tones, builtins.Tones.Count);
    }

    [Fact]
    public void AnAtPrefixedIntegerOperandIsReadAsItsValue()
    {
        RecordingBuiltins builtins = Run("chapter main\n{\n    SetPan(\"se\", 500, @-1000, Dxl1);\n}\n");

        Assert.Equal(-1000, Assert.Single(builtins.Pans));
    }

    [Fact]
    public void RestartingAThreadRunsItsEntryFromTheTop()
    {
        (NsScriptVM vm, NsScriptThreadState state, RecordingBuiltins builtins) = Compile(
            "chapter main\n{\n    Both();\n}\nfunction Both()\n{\n    SetTone(\"a\", Sepia);\n    SetTone(\"b\", Sepia);\n}\n");
        while (builtins.Tones.Count == 0) { vm.Tick(ref state, builtins); }

        Assert.True(state.Restart());
        Assert.Equal(1, state.CallDepth);
        for (int i = 0; i < 100 && !state.IsFinished; i++) { vm.Tick(ref state, builtins); }

        Assert.Equal(3, builtins.Tones.Count);
        Assert.False(state.Restart());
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
        public List<int> Pans { get; } = [];
        public List<string> Effects { get; } = [];
        public List<NsColor> Colors { get; } = [];
        public int EndedScenes { get; private set; }
        public override void SoundEffect(in EntityQuery query, string? effect, ReadOnlySpan<int> parameters)
            => Effects.Add($"{query} {effect} {string.Join(',', parameters.ToArray())}");
        public override void SetColor(in EntityQuery query, NsColor color) => Colors.Add(color);
        public override void EndScene() => EndedScenes++;
        public override void SetPan(in EntityQuery query, TimeSpan duration, int value, NsEaseFunction easeFunction)
            => Pans.Add(value);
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
