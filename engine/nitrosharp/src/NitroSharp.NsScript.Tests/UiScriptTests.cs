using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.Syntax;
using NitroSharp.NsScript.VM;
using Xunit;

namespace NitroSharp.NsScript.Tests;

public sealed class UiScriptTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("n2-ui-script").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("#00000", 0, 0, 0)]
    [InlineData("#FFFFFF", 255, 255, 255)]
    [InlineData("#fff", 0, 15, 255)]
    [InlineData("#1234567", 0x23, 0x45, 0x67)]
    [InlineData("\"#bb7420\"", 0xbb, 0x74, 0x20)]
    [InlineData(" 0x0000FF ", 0, 0, 255)]
    [InlineData("white", 255, 255, 255)]
    public void ColorStringsAreReadLeniently(string text, int r, int g, int b)
    {
        NsColor color = NsColor.FromString(text);
        Assert.Equal((r, g, b), ((int)color.R, (int)color.G, (int)color.B));
    }

    [Fact]
    public void TextThatIsNoColorIsRejected()
    {
        // The dispatcher skips the built-in with a warning, like any other malformed argument.
        Assert.Null(NsColor.TryFromString("nonsense"));
        Assert.Equal(NsColor.White, NsColor.TryFromString("＃FFFFFF"));
        Assert.Throws<NsxArgumentException>(() => NsColor.FromString("nonsense"));
    }

    [Fact]
    public void ScriptColorsOfAnyShapeReachSetFont()
    {
        var builtins = Run("""
            chapter main
            {
                SetFont("font",21,#00000,#FFFFFF,500,NONE);
                SetFont("font",11,#bb7420,"#BB7420",500,null);
                SetFont("font",11,"#00000",#FFF,500,null);
            }
            """);

        Assert.Equal(
            [(0, 0xFFFFFF), (0xbb7420, 0xbb7420), (0, 0x000FFF)],
            builtins.FontColors);
    }

    [Fact]
    public void CameraBuiltInsReachTheHost()
    {
        var builtins = Run("""
            chapter main
            {
                CreateCamera("cam",0,0,250);
                MoveCamera("@cam",500,@+210,@-150,@+150,Dxl1,true);
            }
            """);

        Assert.Equal(["create 0 0 250", "move 500 @210 @-150 @150 500"], builtins.Cameras);
    }

    [Fact]
    public void DrawEffectAndStencilOperandsReachTheHost()
    {
        var builtins = Run("""
            chapter main
            {
                DrawEffect("pic", 1500, "HardSplit ", 0, 1000, Axl1);
                CreateStencil("mask",0,center,InBottom,128,"cg/st/a.png",false);
                CreateStencil("mask",20000i,0,0,1,"cg/st/b.png",false);
                Rotate("pic", 500, @0, @0, @-4, 0, true);
                WaitAction("pic", "nulll");
                SetAlias("@pic", "@pic");
            }
            """);

        Assert.Equal(["1500 HardSplit 0 1 0", "stencil 128 cg/st/a.png", "stencil 1 cg/st/b.png", "rotate Linear 500", "wait forever", "alias pic"], builtins.Effects);
    }

    [Fact]
    public void ClearVariablesKeepsFlagsAndTheVariablesOfTheEngine()
    {
        var builtins = Run("""
            chapter main
            {
                $done = 1; #seen = 1; $SYSTEM_text_interval = 48;
                VariableValue($, "dynamic", 5);
                ClearScore(LOCAL);
                if($done || VariableValue($, "dynamic")){ SetAlias("a","leftover"); }
                if(#seen && $SYSTEM_text_interval == 48){ SetAlias("a","kept"); }
                if($done < 1){ SetAlias("a","zero"); }
            }
            """);

        Assert.Equal(["alias kept", "alias zero"], builtins.Effects);
    }

    [Fact]
    public void RulerInsideABlockCommentDoesNotCloseIt()
    {
        // Shipped scripts comment out whole tails of dead code that contain "//====*/" rulers;
        // closing there would leave statements outside any function.
        SyntaxTree tree = SyntaxTree.ParseText(SourceText.From("""
            function before() { }
            /*
            function dead1() {
            //==============================*/
                if($x){ }
            }
            function dead2() { }
            */
            function after() { }
            """));

        var root = (SourceFileRoot)tree.Root;
        Assert.Empty(tree.Diagnostics);
        Assert.Equal(["before", "after"], root.SubroutineDeclarations.Select(x => x.Name.Value));
    }

    [Fact]
    public void TextBlockPartsAfterACodeBlockStayReadableAndTheCodeRunsAsACall()
    {
        var builtins = Run("""
            chapter main
            {
            <PRE @box0>
            [text001]
            first

            {   Wait(7); }
            second
            {   Wait(8); }
            third
            </PRE>
                LoadIt();
                Wait(9);
            }

            function LoadIt()
            {
                LoadText("main", "@box0", "@text001", 550, 150, 0, 27);
            }
            """, runCodeBlocks: true);

        Assert.Equal(["Markup", "BlankLine", "CodeBlock", "Markup", "CodeBlock", "Markup"], builtins.Parts);
        Assert.Equal([7, 8, 9], builtins.Waits);
    }

    [Fact]
    public void CaseLabelsNamedByVariablesMatchTheirValue()
    {
        // `case $name` waits on the choice the variable names, not on an entity called "$name".
        var builtins = Run("""
            chapter main
            {
                Array($choices,"first","other");
                $name="second";
                select
                {
                    case $choices[0] { Wait(1); }
                    case $name { Wait(2); }
                }
                Wait(3);
            }
            """);

        Assert.Equal(["first", "second"], builtins.Queries.Take(2));
        Assert.Equal([2, 3], builtins.Waits);
    }

    private Recorder Run(string script, bool runCodeBlocks = false)
    {
        File.WriteAllText(Path.Combine(_root, "script.nss"), script, Encoding.UTF8);
        string outDir = Path.Combine(_root, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(_root, Encoding.UTF8);
        EmittedCompilation emitted = compilation.Emit(
            [compilation.GetSourceModule("script.nss")], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var globals = File.OpenRead(Path.Combine(outDir, "_globals"));
        var vm = new NsScriptVM(new FileSystemNsxModuleLocator(outDir, _root, Encoding.UTF8), globals);
        var recorder = new Recorder { Machine = vm, RunCodeBlocks = runCodeBlocks };
        recorder.State = vm.CreateThread("script", "main")!.Value;
        for (int i = 0; i < 1000 && recorder.State.CallDepth > 0; i++)
        {
            vm.Tick(ref recorder.State, recorder);
        }
        return recorder;
    }

    private sealed class Recorder : BuiltInFunctions
    {
        public NsScriptVM Machine = null!;
        public NsScriptThreadState State;
        public bool RunCodeBlocks;
        public List<(int, int)> FontColors { get; } = [];
        public List<string> Parts { get; } = [];
        public List<int> Waits { get; } = [];
        public List<string> Cameras { get; } = [];
        public List<string> Effects { get; } = [];

        public override void CreateCamera(in EntityPath path, NsCoordinate x, NsCoordinate y, NsNumeric z)
            => Cameras.Add($"create {x.Value.pos} {y.Value.pos} {z.Value}");

        public override void MoveCamera(in EntityQuery query, TimeSpan duration, NsCoordinate x, NsCoordinate y,
            NsNumeric z, NsEaseFunction easeFunction, TimeSpan waitTimeout)
        {
            Assert.True(x.Value.isRelative && y.Value.isRelative && z.IsDelta);
            Cameras.Add($"move {duration.TotalMilliseconds} @{x.Value.pos} @{y.Value.pos} @{z.Value} {waitTimeout.TotalMilliseconds}");
        }

        public override void DrawEffect(in EntityQuery query, TimeSpan duration, string effect, NsRational startAmplitude,
            NsRational endAmplitude, NsEaseFunction easeFunction, TimeSpan waitTimeout)
            => Effects.Add($"{duration.TotalMilliseconds} {effect.Trim()} {(float)startAmplitude.Rebase(1)} {(float)endAmplitude.Rebase(1)} {waitTimeout.TotalMilliseconds}");

        public override void CreateStencil(in EntityPath path, int priority, NsCoordinate x, NsCoordinate y, int threshold, string imagePath, bool inheritTransform)
            => Effects.Add($"stencil {threshold} {imagePath}");

        public override void Rotate(in EntityQuery query, TimeSpan duration, NsNumeric dstRotationX, NsNumeric dstRotationY,
            NsNumeric dstRotationZ, NsEaseFunction easeFunction, TimeSpan waitTimeout)
            => Effects.Add($"rotate {easeFunction} {waitTimeout.TotalMilliseconds}");

        public override void WaitAction(in EntityQuery query, TimeSpan? timeout)
            => Effects.Add(timeout is null ? "wait forever" : $"wait {timeout}");

        public override void SetAlias(in EntityQuery query, in EntityAlias alias) => Effects.Add($"alias {alias}");

        public override void ClearScore(bool global) => Machine.ClearVariables(global);
        public List<string> Queries { get; } = [];

        public override void BeginSelect() { }
        public override void SelectEnd() { }

        public override bool HandleInputEvents(in EntityQuery uiElementPath)
        {
            Queries.Add(uiElementPath.Parts[0].Pattern.ToString()!);
            return Queries.Count == 2;
        }
        private DialogueBlockRef? _block;

        public override void SetFont(string family, uint size, NsColor color, NsColor outlineColor,
            NsFontWeight weight, NsOutlineOffset outlineOffset)
            => FontColors.Add((Rgb(color), Rgb(outlineColor)));

        private static int Rgb(NsColor c) => c.R << 16 | c.G << 8 | c.B;

        public override void Wait(TimeSpan delay) => Waits.Add((int)delay.TotalMilliseconds);

        public override void LoadText(string subroutineName, in EntityPath boxName, string blockName,
            uint maxWidth, uint maxHeight, int letterSpacing, int lineSpacing)
        {
            _block = Machine.FindDialogueBlock(ref State, subroutineName, blockName);
            Assert.NotNull(_block);
            foreach (CompiledDialogueBlockPart part in _block.Value.Block.Parts)
            {
                Parts.Add(part.GetType().Name);
            }
            if (!RunCodeBlocks) { return; }
            // Pushed in reverse so that they run in order when this call returns.
            foreach (CompiledDialogueBlockPart part in _block.Value.Block.Parts.Reverse())
            {
                if (part is CompiledDialogueBlockPart.CodeBlock code)
                {
                    Machine.CallCodeBlock(ref State, _block.Value, code);
                }
            }
        }
    }
}
