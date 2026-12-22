namespace NitroSharp.Graphics;

internal sealed class DialogueBox : ConstraintBox
{
    private readonly DesignSize _size;

    public DialogueBox(EntityName name, Entity? parent, int priority, uint width, uint height)
        : base(name, parent, priority)
    {
        _size = new DesignSize(width, height);
    }

    public bool InheritTransform { get; init; } = true;

    public override DesignSize GetSize(RenderContext ctx) => _size;

    public override bool IsContainer => true;
}
