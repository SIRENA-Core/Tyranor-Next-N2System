using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.VM;
using Xunit;

namespace NitroSharp.Tests;

public sealed partial class SaveTests
{
    private static readonly Dictionary<string, string> s_story = new()
    {
        ["story.nss"] = """
            scene story.nss_MAIN
            {
                $inner = "@->story.nss";
                call_scene $inner;
                call_scene @->side.nss;
                $plain = "side.nss";
                call_scene $plain;
                call_chapter $chapter;
                $log = $log + "m";
            }
            scene story.nss
            {
                $fresh = 3;
                $log = $log + "a";
                call_scene @->side.nss;
                WaitKey();
                $log = $log + "b" + $fresh;
            }
            scene side.nss
            {
                $log = $log + "s";
            }
            """,
        ["extra.nss"] = """
            chapter main { $log = $log + "x"; }
            chapter other { $log = $log + "o"; }
            """
    };

    private const string Caller = """
        chapter main
        {
            $log = "<";
            $name = "story.nss";
            $target = "nss/" + $name + "->" + $name + "_MAIN";
            $chapter = "nss/extra.nss";
            call_scene $target;
            $chapter = "nss/extra.nss->other";
            call_chapter $chapter;
            call_scene nss/story.nss->side.nss;
            $log = $log + ">";
            WaitKey();
        }
        """;

    // Nothing here names the story statically, so it is only compiled when called.
    private static readonly string s_dynamicCaller = Caller.Replace("call_scene nss/story.nss->side.nss;", "");

    private static string Log(Harness game) => game.Vm.CaptureVariables("log")["log"].AsString()!;

    [Fact]
    public void CallsByVariableAndByNameRunAndReturnToTheCaller()
    {
        using var game = new Harness(_root, Caller, s_story);
        game.RunToInput();
        Assert.Equal("<as", Log(game));
        game.RunToInput();
        Assert.Equal("<asb3ssxmos>", Log(game));
        Assert.Empty(game.Errors);
        Assert.Equal(["side.nss", "story.nss", "side.nss", "side.nss", "story.nss_MAIN", "side.nss"], game.Scenes);
        Assert.True(game.Read.Conquest("nss/story.nss", "story.nss", null));
    }

    [Fact]
    public void MissingTargetsAreReportedWithScriptAndLineAndSkipped()
    {
        using var game = new Harness(_root, """
            chapter main
            {
                $count = 0;
                while ($count < 3)
                {
                    $bad = "@->nowhere.nss";
                    call_scene $bad;
                    call_scene nss/absent.nss->main;
                    $count++;
                }
                call_scene @->also_missing;
                call_scene $unset;
                call_chapter nss/story.nss->nope;
                WaitKey();
            }
            """, s_story);
        game.RunToInput();

        Assert.Equal(3, game.Number("count"));
        // Once per call site, however often the loop runs into it.
        Assert.Equal(5, game.Errors.Count);
        Assert.Contains("nowhere.nss", game.Errors[0]);
        Assert.Contains("game.nss:7", game.Errors[0]);
        Assert.Contains("'nss/absent.nss' does not exist", game.Errors[1]);
        Assert.Contains("game.nss:8", game.Errors[1]);
        Assert.Contains("also_missing", game.Errors[2]);
        Assert.Contains("no chapter 'nope'", game.Errors[4]);
    }

    [Fact]
    public void EscapeLeavesTheGivenNumberOfSubroutines()
    {
        using var game = new Harness(_root, """
            chapter main
            {
                $log = "<";
                // Some scripts separate keyword and target with an ideographic space.
                call_scene　@->story;
                $log = $log + ">";
                WaitKey();
            }
            scene story
            {
                Skip();
                $log = $log + "unreachable";
            }
            function Skip()
            {
                $log = $log + "s";
                Escape(2);
                $log = $log + "unreachable";
            }
            """);
        game.RunToInput();
        Assert.Equal("<s>", Log(game));
    }

    [Fact]
    public void SavedInsideANestedSceneAColdStartCompilesWhatItNeedsAndCarriesOn()
    {
        using var game = new Harness(_root, s_dynamicCaller, s_story);
        game.RunToInput();
        Assert.True(game.Saves.Save(1));

        using var cold = new Harness(_root, s_dynamicCaller, s_story);
        // Compiling another module first numbers the global variables differently this time.
        Assert.True(cold.Vm.CreateThread("extra", "main").HasValue);
        Assert.False(cold.Read.Conquest("nss/story.nss", "story.nss", null));
        Assert.True(cold.Saves.Load(1));
        cold.RunToInput();

        Assert.Equal("<asb3ssxmo>", Log(cold));
        Assert.True(cold.Read.Conquest("nss/story.nss", "story.nss", null));
        Assert.True(cold.Read.Conquest("nss/story.nss", "story.nss_MAIN", null));
        Assert.Empty(cold.Errors);
    }

    [Fact]
    public void BackgroundCompilationMakesTheThreadWaitInsteadOfBlocking()
    {
        using var game = new Harness(_root, s_dynamicCaller, s_story);
        game.Locator.Background = true;
        int waits = 0;
        var clock = Stopwatch.StartNew();
        while (!game.Waiting && clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            if (game.Tick() == NsScriptVM.TickResult.Yield)
            {
                waits++;
                System.Threading.Thread.Sleep(1);
            }
        }
        Assert.True(game.Waiting);
        Assert.True(waits > 0);
        Assert.Equal("<as", Log(game));
        Assert.Empty(game.Errors);
    }

    [Fact]
    public void ScenesLargerThan64KilobytesCanBeCalled()
    {
        var scene = new StringBuilder("scene big\n{\n    $log = \"big\";\n");
        for (int i = 0; i < 2000; i++)
        {
            scene.Append($"<PRE @box0>\n[text{i:D5}]\n{{Wait(1);}}\n{new string('x', 40)}\n</PRE>\n");
        }
        scene.Append("}\n");
        using var game = new Harness(_root, """
            chapter main
            {
                $target = "nss/large.nss->big";
                call_scene $target;
                WaitKey();
            }
            """, new Dictionary<string, string> { ["large.nss"] = scene.ToString() });
        game.RunToInput();
        Assert.Equal("big", Log(game));
        Assert.Empty(game.Errors);
    }

    [Fact]
    public void AFailingBuiltInIsReportedAndTheScriptGoesOn()
    {
        using var game = new Harness(_root, """
            chapter main
            {
                Place("Center");
                Fade("x", "soon", 0, null, false);
                $broken = "text" - 1;
                WaitKey();
            }
            function Place($x)
            {
                CreateColor("r", 1, $x, 0, 10, 10, "Black");
            }
            """);
        game.RunToInput();

        // A constant name passed through a function parameter still works.
        Assert.Equal(NsCoordinateKind.Alignment, game.Rectangles.Single().Kind);
        Assert.Equal(2, game.Errors.Count);
        Assert.Contains("game.nss:4", game.Errors[0]);
        Assert.Contains("game.nss:5", game.Errors[1]);
    }
}
