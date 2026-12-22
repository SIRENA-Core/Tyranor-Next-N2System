namespace NitroSharp.NsScript;

/// <summary>
/// A value expressed in thousandths (<c>1000</c> == <c>1.0</c>).
/// <see cref="IsDelta"/> marks an <c>@n</c> operand, which the scripts use for
/// values relative to the current one (for example <c>Zoom(entity, 300, @250, @250, ...)</c>
/// means "shrink by a quarter").
/// </summary>
public readonly struct NsRational(float numerator, float denominator, bool isDelta = false)
{
    public float Numerator { get; } = numerator;
    public float Denominator { get; } = denominator;

    /// <summary>True when the operand was written as <c>@n</c>.</summary>
    public bool IsDelta { get; } = isDelta;

    public NsRational Rebase(float newBase)
    {
        float newNumerator = Numerator * newBase / Denominator;
        return new NsRational(newNumerator, newBase, IsDelta);
    }

    public static implicit operator float(NsRational rational)
        => rational.Numerator / rational.Denominator;

    public override string ToString()
        => (IsDelta ? "@" : string.Empty) + $"{Numerator} / {Denominator}";
}
