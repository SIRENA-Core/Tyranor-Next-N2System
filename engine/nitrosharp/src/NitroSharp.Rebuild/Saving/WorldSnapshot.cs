using System;
using System.Collections.Generic;
using System.IO;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;
using Veldrid;

namespace NitroSharp.Saving;

/// <summary>Everything a load needs that has been decoded but not yet put into the running game.</summary>
internal sealed record LoadedWorld(
    Process Process,
    FontSettings Font,
    List<(Choice Source, NsFocusDirection Direction, Choice Target)> NextFocus);

/// <summary>
/// The entity tree in preorder (so parents and sibling order come back as they were), followed by
/// aliases and choice focus links that refer to entities by their position in that list.
/// </summary>
internal static class WorldSnapshot
{
    private enum Kind : byte
    {
        Process,
        Blank,
        Image,
        Sprite,
        Rectangle,
        DialogueBox,
        Text,
        Choice,
        Thread,
        Custom,
        Dialogue,
        CustomVisual
    }

    public static void Write(
        ISaveHost host, BinaryWriter writer, VmStateWriter vm, Action<string> warn)
    {
        WriteFont(writer, host.FontSettings);

        Process process = host.World.MainProcess;
        var entities = new List<Entity>();
        var index = new Dictionary<Entity, int>(ReferenceEqualityComparer.Instance);
        Collect(process);
        void Collect(Entity entity)
        {
            if (entity is Thread { IsSystem: true }) { return; }
            index.Add(entity, entities.Count);
            entities.Add(entity);
            var children = new List<Entity>();
            foreach (Entity child in entity.Children) { children.Add(child); }
            foreach (Entity child in children) { Collect(child); }
        }

        writer.Write(entities.Count);
        foreach (Entity entity in entities)
        {
            writer.Write(entity.Parent is { } parent && index.TryGetValue(parent, out int p) ? p : -1);
            writer.Write(entity.Name.Value);
            WriteEntity(host, writer, vm, entity, warn);
        }

        var aliases = new List<(string, int)>();
        foreach ((EntityAlias alias, Entity target) in process.Aliases.Entries)
        {
            if (index.TryGetValue(target, out int i)) { aliases.Add((alias.Value, i)); }
        }
        writer.Write(aliases.Count);
        foreach ((string alias, int i) in aliases)
        {
            writer.Write(alias);
            writer.Write(i);
        }

        var links = new List<(int, int, int)>();
        if (host.Choices is { } choices)
        {
            foreach (((Choice source, NsFocusDirection direction), Choice target) in choices.NextFocus)
            {
                if (index.TryGetValue(source, out int s) && index.TryGetValue(target, out int t))
                {
                    links.Add((s, (int)direction, t));
                }
            }
        }
        writer.Write(links.Count);
        foreach ((int source, int direction, int target) in links)
        {
            writer.Write(source);
            writer.Write(direction);
            writer.Write(target);
        }
    }

    private static void WriteEntity(
        ISaveHost host, BinaryWriter writer, VmStateWriter vm, Entity entity, Action<string> warn)
    {
        switch (entity)
        {
            case Process:
                writer.Write((byte)Kind.Process);
                entity.SaveFlags(writer);
                break;
            case ISaveableEntity custom:
                writer.Write((byte)(entity is RenderItem ? Kind.CustomVisual : Kind.Custom));
                entity.SaveFlags(writer);
                writer.Write(custom.SaveKind);
                using (var blob = new MemoryStream())
                {
                    using var inner = new BinaryWriter(blob);
                    custom.Save(inner);
                    inner.Flush();
                    writer.WriteBlob(blob.ToArray());
                }
                if (entity is RenderItem visual) { WriteVisual(writer, visual); }
                break;
            case Image image:
                writer.Write((byte)Kind.Image);
                entity.SaveFlags(writer);
                WriteTexture(host, writer, image.Texture, warn);
                break;
            case Sprite sprite:
                writer.Write((byte)Kind.Sprite);
                entity.SaveFlags(writer);
                writer.Write(sprite.Priority);
                WriteTexture(host, writer, sprite.Texture, warn);
                WriteVisual(writer, sprite);
                break;
            case SolidColorRect rect:
                writer.Write((byte)Kind.Rectangle);
                entity.SaveFlags(writer);
                writer.Write(rect.Priority);
                DesignSize size = rect.GetSize(null!);
                writer.Write(size.Width);
                writer.Write(size.Height);
                WriteVisual(writer, rect);
                break;
            case DialogueBox box:
                writer.Write((byte)Kind.DialogueBox);
                entity.SaveFlags(writer);
                writer.Write(box.Priority);
                DesignSize boxSize = box.GetSize(null!);
                writer.Write((uint)boxSize.Width);
                writer.Write((uint)boxSize.Height);
                writer.Write(box.InheritTransform);
                WriteVisual(writer, box);
                break;
            case TextBlock text:
                writer.Write((byte)Kind.Text);
                entity.SaveFlags(writer);
                writer.Write(text.Priority);
                (string markup, FontSettings font, uint? maxWidth, uint? maxHeight) = text.Content;
                writer.Write(markup);
                WriteFont(writer, font);
                writer.Write(maxWidth ?? uint.MaxValue);
                writer.Write(maxHeight ?? uint.MaxValue);
                WriteVisual(writer, text);
                break;
            case DialogueText dialogue:
                writer.Write((byte)Kind.Dialogue);
                entity.SaveFlags(writer);
                writer.Write(dialogue.Priority);
                DialogueTextState state = dialogue.State;
                vm.WriteDialogueBlock(state.Block);
                WriteFont(writer, state.Font);
                writer.Write(state.MaxWidth);
                writer.Write(state.MaxHeight);
                writer.Write(state.LineSpacing);
                writer.Write(state.Events);
                writer.Write(state.Revealed);
                writer.Write(state.Waiting);
                writer.Write(state.Done);
                writer.Write(state.NoLog);
                writer.Write(state.NoIcon);
                writer.Write(state.Instant);
                WriteVisual(writer, dialogue);
                break;
            case Choice choice:
                writer.Write((byte)Kind.Choice);
                entity.SaveFlags(writer);
                choice.SaveState(writer);
                break;
            case Thread thread:
                writer.Write((byte)Kind.Thread);
                entity.SaveFlags(writer);
                writer.Write(thread.IsMain);
                thread.SaveState(writer, vm, host.Now);
                break;
            default:
                if (entity is not BlankEntity)
                {
                    warn($"Entity '{entity.GetAbsolutePath()}' ({entity.GetType().Name}) cannot be saved.");
                }
                writer.Write((byte)Kind.Blank);
                entity.SaveFlags(writer);
                break;
        }
    }

    public static LoadedWorld Read(
        ISaveHost host,
        BinaryReader reader,
        VmStateReader vm,
        IReadOnlyDictionary<string, SavedEntityFactory> factories,
        Action<string> warn)
    {
        FontSettings font = ReadFont(reader);
        int count = reader.ReadCount();
        var entities = new List<Entity>(count);
        var order = new List<(int Sequence, RenderItem Item)>();
        for (int i = 0; i < count; i++)
        {
            int parentIndex = reader.ReadInt32();
            EntityName name = EntityName.Parse(reader.ReadString());
            var kind = (Kind)reader.ReadByte();
            if (kind == Kind.Process)
            {
                if (i != 0) { throw new InvalidDataException("Unexpected process."); }
                var process = new Process(name, null, font);
                process.LoadFlags(reader);
                entities.Add(process);
                continue;
            }
            if ((uint)parentIndex >= (uint)entities.Count) { throw new InvalidDataException("Bad parent."); }
            Entity parent = entities[parentIndex];
            Entity entity = ReadEntity(host, reader, vm, factories, warn, kind, name, parent, order);
            ((EntityInternal)parent).AddChild(entity);
            entities.Add(entity);
        }

        if (entities is not [Process root, ..]) { throw new InvalidDataException("No process."); }
        _ = root.MainThread; // throws if the snapshot has none

        order.Sort(static (a, b) => a.Sequence.CompareTo(b.Sequence));
        foreach ((_, RenderItem item) in order) { item.Resequence(); }

        int aliasCount = reader.ReadCount();
        for (int i = 0; i < aliasCount; i++)
        {
            EntityAlias alias = EntityAlias.CreateUnsafe(reader.ReadString());
            root.Aliases.Set(Entity(reader.ReadInt32()), alias);
        }

        int linkCount = reader.ReadCount();
        var links = new List<(Choice, NsFocusDirection, Choice)>(linkCount);
        for (int i = 0; i < linkCount; i++)
        {
            Entity source = Entity(reader.ReadInt32());
            var direction = (NsFocusDirection)reader.ReadInt32();
            if (source is Choice s && Entity(reader.ReadInt32()) is Choice t) { links.Add((s, direction, t)); }
        }
        return new LoadedWorld(root, font, links);

        Entity Entity(int i) => (uint)i < (uint)entities.Count
            ? entities[i]
            : throw new InvalidDataException("Bad entity reference.");
    }

    private static Entity ReadEntity(
        ISaveHost host,
        BinaryReader reader,
        VmStateReader vm,
        IReadOnlyDictionary<string, SavedEntityFactory> factories,
        Action<string> warn,
        Kind kind,
        EntityName name,
        Entity parent,
        List<(int, RenderItem)> order)
    {
        // Common layout: kind, flags, then the kind specific data.
        long flagsPosition = reader.BaseStream.Position;
        reader.ReadByte();
        Entity entity;
        switch (kind)
        {
            case Kind.Blank:
                entity = new BlankEntity(name, parent);
                break;
            case Kind.Custom:
            case Kind.CustomVisual:
                string saveKind = reader.ReadString();
                byte[] blob = reader.ReadBlob();
                if (factories.TryGetValue(saveKind, out SavedEntityFactory? factory))
                {
                    using var inner = new BinaryReader(new MemoryStream(blob));
                    entity = factory(name, parent, inner);
                }
                else
                {
                    warn($"No loader for saved entity kind '{saveKind}'.");
                    entity = new BlankEntity(name, parent);
                }
                if (kind == Kind.CustomVisual)
                {
                    // The data is there even if the entity could not be rebuilt.
                    RenderItem visual = entity as RenderItem ?? new SolidColorRect(name, parent, 0, default, default);
                    int sequence = ReadVisual(reader, visual);
                    if (ReferenceEquals(visual, entity)) { order.Add((sequence, visual)); }
                }
                break;
            case Kind.Image:
                entity = new Image(name, parent, ReadTexture(host, reader));
                break;
            case Kind.Sprite:
            {
                int priority = reader.ReadInt32();
                var sprite = new Sprite(name, parent, priority, ReadTexture(host, reader));
                order.Add((ReadVisual(reader, sprite), sprite));
                entity = sprite;
                break;
            }
            case Kind.Rectangle:
            {
                int priority = reader.ReadInt32();
                var size = new DesignSize(reader.ReadSingle(), reader.ReadSingle());
                var rect = new SolidColorRect(name, parent, priority, RgbaFloat.White, size);
                order.Add((ReadVisual(reader, rect), rect));
                entity = rect;
                break;
            }
            case Kind.DialogueBox:
            {
                int priority = reader.ReadInt32();
                uint width = reader.ReadUInt32(), height = reader.ReadUInt32();
                bool inherit = reader.ReadBoolean();
                var box = new DialogueBox(name, parent, priority, width, height) { InheritTransform = inherit };
                order.Add((ReadVisual(reader, box), box));
                entity = box;
                break;
            }
            case Kind.Text:
            {
                int priority = reader.ReadInt32();
                string markup = reader.ReadString();
                FontSettings font = ReadFont(reader);
                uint width = reader.ReadUInt32(), height = reader.ReadUInt32();
                entity = host.CreateTextBlock(name, parent, priority, markup, font,
                    width == uint.MaxValue ? null : width, height == uint.MaxValue ? null : height);
                if (entity is RenderItem item) { order.Add((ReadVisual(reader, item), item)); }
                else { ReadVisual(reader, new SolidColorRect(name, parent, priority, default, default)); }
                break;
            }
            case Kind.Dialogue:
            {
                int priority = reader.ReadInt32();
                var state = new DialogueTextState(
                    vm.ReadDialogueBlock(), ReadFont(reader),
                    reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadInt32(),
                    reader.ReadInt32(), reader.ReadSingle(),
                    reader.ReadBoolean(), reader.ReadBoolean(), reader.ReadBoolean(),
                    reader.ReadBoolean(), reader.ReadBoolean());
                if (state.Events is < 0 or > 100_000) { throw new InvalidDataException("Bad reading position."); }
                DialogueText text = host.RestoreDialogueText(name, parent, priority, state);
                order.Add((ReadVisual(reader, text), text));
                entity = text;
                break;
            }
            case Kind.Choice:
                var choice = new Choice(name, parent);
                choice.LoadState(reader);
                entity = choice;
                break;
            case Kind.Thread:
                bool isMain = reader.ReadBoolean();
                entity = Thread.LoadState(name, parent, isMain, reader, vm, host.Now);
                break;
            default:
                throw new InvalidDataException($"Unknown entity kind {(byte)kind}.");
        }

        long end = reader.BaseStream.Position;
        reader.BaseStream.Position = flagsPosition;
        entity.LoadFlags(reader);
        reader.BaseStream.Position = end;
        return entity;
    }

    private static void WriteVisual(BinaryWriter writer, RenderItem item)
    {
        writer.Write(item.Sequence);
        writer.Write(item.Color.ToVector4());
        writer.Write(item.Transform.Position);
        writer.Write(item.Transform.Scale);
        writer.Write(item.Transform.Rotation);
        writer.Write((byte)item.BlendMode);
        writer.Write((byte)item.FilterMode);
        // SetVertex: what rotation and zoom turn around. Vertical text depends on it.
        writer.Write(item.Pivot is not null);
        if (item.Pivot is { } pivot)
        {
            writer.Write(pivot.X);
            writer.Write(pivot.Y);
        }
        item.SaveAnimations(writer);
    }

    /// <returns>The saved creation sequence number.</returns>
    private static int ReadVisual(BinaryReader reader, RenderItem item)
    {
        int sequence = reader.ReadInt32();
        var color = reader.ReadVector4();
        item.Color = new RgbaFloat(color.X, color.Y, color.Z, color.W);
        item.Transform.Position = reader.ReadVector3();
        item.Transform.Scale = reader.ReadVector3();
        item.Transform.Rotation = reader.ReadVector3();
        item.BlendMode = (BlendMode)reader.ReadByte();
        item.FilterMode = (FilterMode)reader.ReadByte();
        item.Pivot = reader.ReadBoolean()
            ? new System.Numerics.Vector2(reader.ReadSingle(), reader.ReadSingle())
            : null;
        item.LoadAnimations(reader);
        return sequence;
    }

    private enum TextureSource : byte { SolidColor, Asset, Pixels }

    private static void WriteTexture(ISaveHost host, BinaryWriter writer, in SpriteTexture texture, Action<string> warn)
    {
        DesignRectU? rect = texture.SourceRectangle;
        if (texture.AssetPath is { } path)
        {
            writer.Write((byte)TextureSource.Asset);
            writer.Write(path);
        }
        else if (texture.Kind != SpriteTextureKind.SolidColor && host.EncodeTexture(texture) is { } png)
        {
            // Screen captures and other generated textures travel with the save.
            writer.Write((byte)TextureSource.Pixels);
            writer.WriteBlob(png);
        }
        else
        {
            if (texture.Kind != SpriteTextureKind.SolidColor) { warn("A generated texture could not be saved."); }
            writer.Write((byte)TextureSource.SolidColor);
            writer.Write(texture.Color.ToVector4());
        }
        writer.Write(rect is not null);
        if (rect is { } r)
        {
            writer.Write(r.Left);
            writer.Write(r.Top);
            writer.Write(r.Width);
            writer.Write(r.Height);
        }
    }

    private static SpriteTexture ReadTexture(ISaveHost host, BinaryReader reader)
    {
        var source = (TextureSource)reader.ReadByte();
        string? path = null;
        byte[]? png = null;
        System.Numerics.Vector4 color = default;
        switch (source)
        {
            case TextureSource.Asset: path = reader.ReadString(); break;
            case TextureSource.Pixels: png = reader.ReadBlob(); break;
            case TextureSource.SolidColor: color = reader.ReadVector4(); break;
            default: throw new InvalidDataException("Unknown texture source.");
        }
        DesignRectU? rect = reader.ReadBoolean()
            ? new DesignRectU(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32())
            : null;
        if (path is not null) { return host.LoadTexture(path, rect); }
        SpriteTexture texture = png is not null
            ? host.LoadPixels(png)
            : SpriteTexture.SolidColor(new RgbaFloat(color.X, color.Y, color.Z, color.W),
                new SizeU<DesignPixel>(rect?.Width ?? 0, rect?.Height ?? 0));
        return rect is null ? texture : texture.WithSourceRectangle(rect);
    }

    private static void WriteFont(BinaryWriter writer, FontSettings font)
    {
        WriteFace(font.DefaultFont);
        writer.Write(font.ItalicFont is not null);
        if (font.ItalicFont is { } italic) { WriteFace(italic); }
        writer.Write(font.DefaultFontSize.Value.Value);
        writer.Write(font.DefaultTextColor);
        writer.Write(font.DefaultOutlineColor is not null);
        if (font.DefaultOutlineColor is { } outline) { writer.Write(outline); }
        writer.Write(font.RubyFontSizeMultiplier);
        writer.Write(font.Vertical);

        void WriteFace(FontFaceKey face)
        {
            writer.Write(face.FamilyName ?? string.Empty);
            writer.Write((int)face.Style);
        }
    }

    private static FontSettings ReadFont(BinaryReader reader)
    {
        FontFaceKey Face() => new(reader.ReadString(), (FontStyle)reader.ReadInt32());
        FontFaceKey defaultFont = Face();
        FontFaceKey? italic = reader.ReadBoolean() ? Face() : null;
        var size = new PtFontSize(FreeTypeBindings.Fixed26Dot6.FromRawValue(reader.ReadInt32()));
        var color = reader.ReadVector4();
        System.Numerics.Vector4? outline = reader.ReadBoolean() ? reader.ReadVector4() : null;
        float ruby = reader.ReadSingle();
        return new FontSettings
        {
            Vertical = reader.ReadBoolean(),
            DefaultFont = defaultFont,
            ItalicFont = italic,
            DefaultFontSize = size,
            DefaultTextColor = color,
            DefaultOutlineColor = outline,
            RubyFontSizeMultiplier = ruby
        };
    }
}
