using System;
using System.IO;
using System.Linq;
using System.Text;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.Syntax;
using NitroSharp.NsScript.VM;
using Xunit;

namespace NitroSharp.NsScript.Tests;

public sealed class IndexAndArrayTests
{
    [Fact]
    public void ParsesNestedIndexAndBareSigilArguments()
    {
        var indexTree = SyntaxTree.ParseExpression("$A[開始][$i]");
        Assert.Empty(indexTree.Diagnostics);
        var outer = Assert.IsType<IndexExpression>(indexTree.Root);
        var inner = Assert.IsType<IndexExpression>(outer.Target);
        var root = Assert.IsType<NameExpression>(inner.Target);
        Assert.Equal("A", root.Name);
        Assert.Equal(SigilKind.Dollar, root.Sigil);
        var key = Assert.IsType<NameExpression>(inner.Index);
        Assert.Equal("開始", key.Name);
        Assert.Equal(SigilKind.None, key.Sigil);
        var second = Assert.IsType<NameExpression>(outer.Index);
        Assert.Equal("i", second.Name);
        Assert.Equal(SigilKind.Dollar, second.Sigil);

        var flagTree = SyntaxTree.ParseExpression("#flags[\"red\"][0]");
        Assert.Empty(flagTree.Diagnostics);
        var flagOuter = Assert.IsType<IndexExpression>(flagTree.Root);
        var flagInner = Assert.IsType<IndexExpression>(flagOuter.Target);
        var flagRoot = Assert.IsType<NameExpression>(flagInner.Target);
        Assert.Equal("flags", flagRoot.Name);
        Assert.Equal(SigilKind.Hash, flagRoot.Sigil);
        Assert.IsType<LiteralExpression>(flagInner.Index);

        var callTree = SyntaxTree.ParseExpression("VariableValue(#, \"x[1]\")");
        Assert.Empty(callTree.Diagnostics);
        var call = Assert.IsType<FunctionCallExpression>(callTree.Root);
        var sigil = Assert.IsType<LiteralExpression>(call.Arguments[0]);
        Assert.Equal(SigilKind.Hash, sigil.Value.AsSigil());
    }

    [Fact]
    public void ParsesCallChapterWithTargetChapter()
    {
        const string text = "call_chapter nss/extra_gallery.nss->main2;";
        var tree = SyntaxTree.ParseStatement(text);
        Assert.Empty(tree.Diagnostics);
        var stmt = Assert.IsType<CallChapterStatement>(tree.Root);
        Assert.Equal("nss/extra_gallery.nss", stmt.TargetModule.Value);
        Assert.NotNull(stmt.TargetChapter);
        Assert.Equal("main2", stmt.TargetChapter!.Value.Value);
    }

    [Fact]
    public void CompilesAndResolvesCallChapterTargetChapter()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "target.nss"), """
            chapter main {}
            chapter main2 {}
            """, Encoding.UTF8);
        File.WriteAllText(Path.Combine(temp.Path, "entry.nss"), """
            chapter main
            {
                call_chapter nss/target.nss->main2;
            }
            """, Encoding.UTF8);

        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule("entry.nss");
        EmittedCompilation emitted = compilation.EmitDiagnostics([module]);
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void ExecutesArraysAssocArraysCountAndVariableValue()
    {
        using var temp = new TempDirectory();
        string script = """
            chapter main
            {
                Array($a, "x", "y", "z");
                AssocArray($a, "x", "y", "z");
                assert_eq(Count($a), 3);
                Array($a["x"], 10, 20, 30);
                Array($a[開始], "first", "second");
                assert_eq($a["y"], "y");
                assert_eq($a[開始][1], "second");
                assert_eq(Count($a["x"]), 3);
                assert_eq($a["x"][1], 20);
                $a["x"][1] = 25;
                assert_eq($a["x"][1], 25);
                $a["x"][2] += 5;
                assert_eq($a["x"][2], 35);
                $i = 1;
                assert_eq($a["x"][$i], 25);
                $a["x"][$i]++;

                Array(#flags, "red", "blue");
                AssocArray(#flags, "red", "blue");
                Array(#flags["red"], "v0", "v1");
                assert_eq(Count(#flags), 2);
                assert_eq(#flags["red"][1], "v1");
                #flags["red"][1] = "changed";
                assert_eq(#flags["red"][1], "changed");
                assert_eq(#flags[0], #flags["red"]);

                VariableValue($, "dynVar", 7);
                assert_eq(VariableValue($, "dynVar"), 7);
                VariableValue(#, "dynFlag", true);
                assert_eq(VariableValue(#, "dynFlag"), true);
                VariableValue(#, "dynArr[1]", "deep");
                assert_eq(VariableValue(#, "dynArr[1]"), "deep");
                #ConfigCV_test[1] = false;
                VariableValue(#, "ConfigCV_test[1]", true);
                assert_eq(#ConfigCV_test[1], true);

                // Bare words stay text although variables of these names exist somewhere.
                $CG = 1; $okdk = 2; $x = 3; $Start = 4;
                Array($Menu, "画像", "出口");
                AssocArray($Menu, "画像", "出口");
                $画像 = "something else";
                Array($Menu[画像], 534, 114, okdk, CG, Start);
                assert_eq("0" + $Menu[0], "0画像");
                assert_eq($Menu[0][2], "okdk");
                assert_eq("main/" + $Menu[0][3] + "-001.png", "main/CG-001.png");
                Bare(7, "k");
                assert_eq($pair[0] + $pair[1], "k7");

                $name = "box[" + $i + "]";
                VariableValue($, $name, 42);
                assert_eq(VariableValue($, $name), 42);
                Array($a["x"], 1, 2);
                assert_eq(Count($a["x"]), 2);
            }

            // Parameters may be declared and used without a sigil, in arrays as well.
            function Bare(数値, 名前)
            {
                Array($pair, 名前, 数値);
            }
            """;
        File.WriteAllText(Path.Combine(temp.Path, "script.nss"), script, Encoding.UTF8);

        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule("script.nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var globals = File.OpenRead(Path.Combine(outDir, "_globals"));
        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, globals);
        var builtins = new ThrowingBuiltins();
        NsScriptThreadState state = vm.CreateThread("script", "main")!.Value;
        for (int i = 0; i < 10000; i++)
        {
            NsScriptVM.TickResult result = vm.Tick(ref state, builtins);
            if (result == NsScriptVM.TickResult.Yield)
            {
                return;
            }
        }
        Assert.Fail("Script did not finish.");
    }

    [Fact]
    public void ArraySlotKeepsScalarNameWhenSubArrayIsAttached()
    {
        using var temp = new TempDirectory();
        string script = """
            chapter main
            {
                Array($TitleNutName,"途中","開始","読込","設定","特別","出口","書記");
                AssocArray($TitleNutName,"途中","開始","読込","設定","特別","出口","書記");

                Array($TitleNutName[開始],762,150,true,最初から,Start);
                Array($TitleNutName[読込],702,150,true,電光記録,Load);
                Array($TitleNutName[設定],282,150,true,設定画面,Config);
                Array($TitleNutName[途中],822,150,true,しおりから,Quick);
                Array($TitleNutName[特別],222,150,true,特別付加,Extra);
                Array($TitleNutName[出口],162,150,true,終了する,Exit);
                Array($TitleNutName[書記],60,524,false,ライナー画像,LinerNotes);

                assert_eq(Count($TitleNutName), 7);
                assert_eq("タイトル"+$TitleNutName[0], "タイトル途中");
                assert_eq("タイトル"+$TitleNutName[1], "タイトル開始");
                assert_eq("タイトル"+$TitleNutName[6], "タイトル書記");
                assert_eq($TitleNutName[1][0], 762);
                assert_eq($TitleNutName[1][1], 150);
                assert_eq($TitleNutName[1][2], true);
                assert_eq($TitleNutName[1][3], 最初から);
                assert_eq($TitleNutName[6][2], false);
                assert_eq(Count($TitleNutName[1]), 5);

                $WhileCount = 0;
                $trueCount = 0;
                $joined = "";
                while(Count($TitleNutName) > $WhileCount){
                    if($TitleNutName[$WhileCount][2]){
                        $TitleX = $TitleNutName[$WhileCount][0];
                        $TitleNutBase = "タイトル" + $TitleNutName[$WhileCount];
                        assert_eq($TitleNutBase, "タイトル" + $TitleNutName[$WhileCount]);
                        $joined = $joined + $TitleNutBase + ",";
                        $trueCount++;
                    }
                    $WhileCount++;
                }
                assert_eq($trueCount, 6);
                assert_eq($joined, "タイトル途中,タイトル開始,タイトル読込,タイトル設定,タイトル特別,タイトル出口,");

                Array($Menu, "キャンセル", "エキストラ");
                AssocArray($Menu, "キャンセル", "エキストラ");
                $Menu[0][0] = true;
                $Menu["エキストラ"][0] = false;
                assert_eq($Menu[0][0], true);
                assert_eq($Menu["エキストラ"][0], false);
                assert_eq("me"+$Menu[0], "meキャンセル");
                assert_eq("me"+$Menu["エキストラ"], "meエキストラ");
                assert_eq(Count($Menu), 2);

                Array(#Sound, "何か", "@mbgm01", "@mbgm02");
                AssocArray(#Sound, "何か", "@mbgm01", "@mbgm02");
                Array(#Sound["@mbgm01"], "BGM", "BGM-001", "open");
                Array(#Sound[2], "BGM", "BGM-002", "open");
                assert_eq(#Sound[1], "@mbgm01");
                assert_eq(#Sound[2], "@mbgm02");
                assert_eq(#Sound["@mbgm01"][1], "BGM-001");
                assert_eq(#Sound[2][1], "BGM-002");
                assert_eq(Count(#Sound[1]), 3);
                assert_eq(Count(#Sound[2]), 3);
                $picked = #Sound[1];
                assert_eq($picked, "@mbgm01");
                assert_eq(#Sound[$picked][1], "BGM-001");

                Array($nums, 10, 20);
                AssocArray($nums, "ten", "twenty");
                Array($nums["ten"], "child");
                assert_eq($nums[0], 10);
                assert_eq($nums[0][0], "child");
                assert_eq(Count($nums[0]), 1);
            }
            """;
        File.WriteAllText(Path.Combine(temp.Path, "array_cells.nss"), script, Encoding.UTF8);

        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule("array_cells.nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var globals = File.OpenRead(Path.Combine(outDir, "_globals"));
        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, globals);
        var builtins = new ThrowingBuiltins();
        NsScriptThreadState state = vm.CreateThread("array_cells", "main")!.Value;
        for (int i = 0; i < 10000; i++)
        {
            NsScriptVM.TickResult result = vm.Tick(ref state, builtins);
            if (result == NsScriptVM.TickResult.Yield)
            {
                return;
            }
        }
        Assert.Fail("Script did not finish.");
    }

    [Fact]
    public void ArraySlotsSupportEveryScalarOperator()
    {
        using var temp = new TempDirectory();
        string script = """
            chapter main
            {
                // extra_gallery.nss: #CgCount = Count(#Cg) first, then #CgCount[$i] writes.
                Array(#Cg, "a", "b", "c", "d", "e");
                AssocArray(#Cg, "a", "b", "c", "d", "e");
                #CgCount = Count(#Cg);
                #CgCount[0] = 1;
                #CgCount[1] = 2;
                #CgCount[2] = 3;
                assert_eq(#CgCount, 5);
                assert_eq(Count(#CgCount), 3);
                $CgWhile = 1;
                $loops = 0;
                while(#CgCount > $CgWhile){
                    $loops++;
                    $CgWhile++;
                }
                assert_eq($loops, 4);
                assert_eq(#CgCount >= $CgWhile, true);
                assert_eq(#CgCount <= $CgWhile, true);
                assert_eq(#CgCount < $CgWhile, false);
                assert_eq(#CgCount != $CgWhile, false);
                assert_eq(#CgCount == $CgWhile, true);
                assert_eq(#CgCount + 5, 10);
                assert_eq(#CgCount - 2, 3);
                assert_eq(#CgCount * 2, 10);
                assert_eq(#CgCount / 5, 1);
                assert_eq(#CgCount % 3, 2);
                assert_eq(-#CgCount, -5);
                assert_eq(!#CgCount, false);
                assert_eq(#CgCount && true, true);
                assert_eq(#CgCount || false, true);
                #CgCount += 5;
                assert_eq(#CgCount, 10);
                #CgCount -= 4;
                assert_eq(#CgCount, 6);
                #CgCount *= 2;
                assert_eq(#CgCount, 12);
                #CgCount /= 3;
                assert_eq(#CgCount, 4);
                #CgCount++;
                assert_eq(#CgCount, 5);
                #CgCount--;
                assert_eq(#CgCount, 4);
                assert_eq(Count(#CgCount), 3);
                assert_eq(#CgCount[2], 3);

                // Sub-array slots keep their scalar for arithmetic.
                Array(#Cg["a"], "BG", "No", "a1", "a2");
                assert_eq(Count(#Cg["a"]), 4);
                assert_eq(#Cg["a"] + "/x", "a/x");
                assert_eq(#Cg["a"] == "a", true);
                #Cg["a"][0] = #Cg["a"][0] + "2";
                assert_eq(#Cg["a"][0], "BG2");
                assert_eq(#Cg["a"], "a");

                // Numeric scalar slots support arithmetic and comparisons.
                Array($nums, 10, 20);
                AssocArray($nums, "ten", "twenty");
                Array($nums["ten"], 1, 2, 3);
                assert_eq($nums["ten"] * 2, 20);
                assert_eq($nums["ten"] > 5, true);
                $nums["ten"] += 5;
                assert_eq($nums["ten"], 15);
                assert_eq(Count($nums["ten"]), 3);

                // Boolean scalar slots work in conditions.
                Array($flags, true, false);
                AssocArray($flags, "on", "off");
                Array($flags["on"], "child");
                if($flags["on"]){
                    assert_eq(1, 1);
                }else{
                    assert_eq(1, 2);
                }
                assert_eq(!$flags["off"], true);

                // A pure array degrades to 0 / false / "" instead of throwing.
                Array($pure, 1, 2, 3);
                assert_eq($pure > 0, false);
                assert_eq($pure + 1, "1");
                assert_eq(!$pure, true);
                assert_eq(Count($pure), 3);
            }
            """;
        File.WriteAllText(Path.Combine(temp.Path, "operators.nss"), script, Encoding.UTF8);

        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule("operators.nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var globals = File.OpenRead(Path.Combine(outDir, "_globals"));
        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, globals);
        var builtins = new ThrowingBuiltins();
        NsScriptThreadState state = vm.CreateThread("operators", "main")!.Value;
        for (int i = 0; i < 10000; i++)
        {
            NsScriptVM.TickResult result = vm.Tick(ref state, builtins);
            if (result == NsScriptVM.TickResult.Yield)
            {
                return;
            }
        }
        Assert.Fail("Script did not finish.");
    }

    private sealed class ThrowingBuiltins : BuiltInFunctions
    {
        private int _assertions;

        public override void AssertTrue(bool value)
        {
            _assertions++;
            if (!value)
            {
                throw new InvalidOperationException($"Script assertion #{_assertions} failed.");
            }
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "n2script-tests-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
