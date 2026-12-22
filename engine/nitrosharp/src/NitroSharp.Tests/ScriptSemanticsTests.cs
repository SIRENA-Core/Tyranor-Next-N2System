using System.Collections.Generic;
using NitroSharp.NsScript;
using Xunit;

namespace NitroSharp.Tests;

public sealed partial class SaveTests
{
    [Fact]
    public void RelativeAmountsStayRelativeThroughArithmetic()
    {
        using var game = new Harness(_root, """
            chapter main
            {
                $x = @-50;
                $minus = $x - 9;
                $scaled = ($x / 10) * 2 + 1;
                $again = @$x;
                $prefixed = "@" + $x;
                $negated = -$x;
                $counted = $x;
                $counted++;
                $below = $x < 0;
                $above = $x > 0;
                WaitKey();
            }
            """);
        game.RunToInput();

        float Relative(string name) => game.Vm.CaptureVariables(name)[name].AsDeltaNumber()!.Value;
        Assert.Equal(-59, Relative("minus"));
        Assert.Equal(-9, Relative("scaled"));
        Assert.Equal(-50, Relative("again"));
        Assert.Equal(-50, Relative("prefixed"));
        Assert.Equal(50, Relative("negated"));
        Assert.Equal(-49, Relative("counted"));
        Assert.Equal(1, game.Number("below"));
        Assert.Equal(0, game.Number("above"));
        Assert.Empty(game.Errors);
    }

    [Fact]
    public void ShorthandsTheScriptsUseReachTheHostWithAlignedOperands()
    {
        using var game = new Harness(_root, """
            chapter main
            {
                Move("@StL*", 1000, @, @-30, null, false);
                $x = "@+100";
                $y = "@" + "@0";
                Move("@@sprite", 0, $x, $y, null, false);
                Hide(@StR*, 1000, false);
                Hide("black".0.true);
                Hide("black".1500.true);
                WaitKey();
            }
            function Hide($name, $time, $wait)
            {
                Fade($name, $time, 0, null, $wait);
            }
            """);
        game.RunToInput();

        Assert.Equal(
            [
                "Move @StL* 1000 @0 @-30 Linear",
                "Move @sprite 0 @100 @0 Linear",
                "Fade @StR* 1000 0",
                "Fade black 0 0",
                "Fade black 1500 0"
            ],
            game.Calls);
        Assert.Empty(game.Errors);
    }
}
