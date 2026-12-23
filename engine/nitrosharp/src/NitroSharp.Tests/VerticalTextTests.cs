using System;
using System.Numerics;
using NitroSharp.Text;
using Xunit;

namespace NitroSharp.Tests;

public sealed class VerticalTextTests
{
    [Theory]
    [InlineData(40)]
    [InlineData(240)]
    public void ATurnedChoiceLabelStartsBelowThePointedCapOfItsBanner(float textWidth)
    {
        const float bannerWidth = 50, lineHeight = 20;
        var turn = Matrix3x2.CreateRotation(MathF.PI / 2, VerticalText.ColumnPivot(bannerWidth));
        Vector2 a = Vector2.Transform(Vector2.Zero, turn);
        Vector2 b = Vector2.Transform(new Vector2(textWidth, lineHeight), turn);

        // The cap of the 50 pixel banner is as high as half its width.
        Assert.Equal(25, Math.Min(a.Y, b.Y), 3);
        Assert.Equal(25 + textWidth, Math.Max(a.Y, b.Y), 3);
        Assert.InRange(Math.Min(a.X, b.X), 0, bannerWidth);
        Assert.InRange(Math.Max(a.X, b.X), 0, bannerWidth);
    }
}
