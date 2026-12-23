using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text;
using NitroSharp.Common;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Input;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.VM;
using NitroSharp.Saving;
using NitroSharp.Text;
using Veldrid;
using ZeroLog;

namespace NitroSharp;

internal sealed partial class Builtins : BuiltInFunctions
{
    private readonly GameContext _ctx;
    private readonly World _world;
    private readonly Log _log;
    private readonly HashSet<string> _warnedUnsupported = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warnedRequests = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warnedMissingTextures = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warnedMissingAudio = new(StringComparer.Ordinal);
    private ChoiceController? _choiceController;
    private long _choiceInputFrameId = long.MinValue;
    private long _selectIteration;
    private Vector2 _lastSelectPointer;
    private ChoiceInputState _choiceInput;

    public Builtins(GameContext gameContext)
    {
        _ctx = gameContext;
        _world = gameContext.World;
        _log = gameContext.RootLog;
    }

    internal Thread CurrentThread => _world.CurrentProcess.CurrentThread;
    private Stopwatch Clock => _ctx.Clock;

    internal SmallList<Entity> Query(in EntityQuery query) => _world.Query(query);

    private bool ResolveEntityPath(in EntityPath path, out EntityName name, out Entity? parent)
    {
        if (_world.TryResolvePath(path, out name, out parent)) { return true; }

        _log.Warn($"Failed to resolve entity path: \"{path.ToString()}\"");
        return false;
    }

    protected override void NotImplemented(string functionName = "")
    {
        WarnUnsupported(functionName);
    }

    private void WarnUnsupported(string name)
    {
        if (_warnedUnsupported.Add(name))
        {
            _log.Warn($"Thread '{CurrentThread.Name.ToString()}' | {name} is not implemented");
        }
    }

    protected override T NotImplemented<T>(string functionName = "")
    {
        NotImplemented(functionName);
        return default!;
    }

    public override int GetPlatformId() => 100;

    public override int GetSecondsElapsed() => (int)Clock.Elapsed.TotalSeconds;

    // With extension: scripts build scene names from it ("x.nss_MAIN").
    public override string GetCurrentModuleName() => CurrentModule is { } module ? module.Name + ".nss" : string.Empty;

    public override void SetShortcut(string key, string scriptPath)
    {
        _ctx.InputContext.RegisterShortcut(key, scriptPath);
    }

    /// <summary>"nss/dir/x.nss" names the module "dir/x".</summary>
    internal static string ShortcutModuleName(string scriptPath, string scriptRoot)
    {
        string path = scriptPath.Replace('\\', '/').TrimStart('/');
        string prefix = scriptRoot.Replace('\\', '/').Trim('/') + "/";
        if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { path = path[prefix.Length..]; }
        return path.EndsWith(".nss", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
    }

    public void LaunchShortcut(string scriptPath)
    {
        string moduleName = ShortcutModuleName(scriptPath, _ctx.Profile.ScriptRoot);
        string threadName = Path.GetFileName(moduleName);
        if (string.IsNullOrEmpty(threadName)) { return; }
        // One system menu at a time; it must not replace itself while running.
        if (_world.HasActiveSystemThread) { return; }
        NsScriptThreadState? state;
        try { state = _ctx.VM.CreateThread(moduleName, "main"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Shortcut script '{scriptPath}' is not available: {e.Message}");
            return;
        }
        if (state.HasValue)
        {
            _ctx.InputContext.ClearScriptVariables();
            _ctx.Saves.BeginSystemMenu();
            var thread = new Thread(
                EntityName.Parse(threadName),
                _world.CurrentProcess,
                state.Value,
                isMain: false)
            {
                IsSystem = true
            };
            thread.Start();
            _world.AddEntity(thread);
        }
    }

    private string? ResolveDataPath(string path)
    {
        string root = _ctx.WorkDirectory;
        if (string.IsNullOrEmpty(root))
        {
            root = Path.Combine(Path.GetTempPath(), "N2System", _ctx.Profile.Name);
        }
        string normalized = path.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0) { return null; }
        string[] parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            if (part is "." or ".." || part.Contains(':'))
            {
                return null;
            }
        }
        string sandbox = Path.GetFullPath(Path.Combine(root, "data"));
        string full = Path.GetFullPath(Path.Combine(sandbox,
            string.Join(Path.DirectorySeparatorChar, parts)));
        string prefix = sandbox.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    public override string ReadFile(string path)
    {
        if (SaveStore.MapVirtual(path) is { } saved) { return ReadSaveFile(saved); }
        string? full = ResolveDataPath(path);
        if (full is null || !File.Exists(full))
        {
            return "0";
        }
        try
        {
            return File.ReadAllText(full, Encoding.UTF8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"ReadFile('{path}'): {e.Message}");
            return "0";
        }
    }

    public override void WriteFile(string path, string content, bool append)
    {
        if (SaveStore.MapVirtual(path) is { } saved)
        {
            if (append) { content = ReadSaveFile(saved) is var old && old != "0" ? old + content : content; }
            _ctx.Saves.Store.Write(saved, new UTF8Encoding(false).GetBytes(content));
            return;
        }
        string? full = ResolveDataPath(path);
        if (full is null)
        {
            _log.Warn($"WriteFile rejected unsafe path: '{path}'");
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            if (append)
            {
                File.AppendAllText(full, content, new UTF8Encoding(false));
            }
            else
            {
                File.WriteAllText(full, content, new UTF8Encoding(false));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"WriteFile('{path}'): {e.Message}");
        }
    }



    public override void EnableDirect3DHAL() { }

    public override void System(ReadOnlySpan<ConstantValue> args) => WarnUnsupported("System");

    public override void Message(ReadOnlySpan<ConstantValue> args) => WarnUnsupported("Message");

    public override void DialogChangeState() => WarnUnsupported("DialogChangeState");

    public override void DialogChangeState2() => WarnUnsupported("DialogChangeState2");

    public override void DialogConfigStorage() => WarnUnsupported("DialogConfigStorage");

    public override void DialogCautionSignIn() => WarnUnsupported("DialogCautionSignIn");

    public override void CreateSurface() => WarnUnsupported("CreateSurface");

    public override void SetSurface() => WarnUnsupported("SetSurface");

    public override void TextureRoll00H() => WarnUnsupported("TextureRoll00H");

    public override void SceneFadeBG() => WarnUnsupported("SceneFadeBG");

    public override void TokutenPatch() => WarnUnsupported("TokutenPatch");

    // Called once after the choice banners are set up; the engine has nothing left to do then.
    public override void Boxframe() { }

    public override ConstantValue FormatString(string format, object[] args)
    {
        var builder = new StringBuilder(format.Length + 16);
        int argIndex = 0;
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c != '%' || i + 1 >= format.Length)
            {
                builder.Append(c);
                continue;
            }
            char next = format[i + 1];
            if (next == '%')
            {
                builder.Append('%');
                i++;
                continue;
            }
            int j = i + 1;
            bool leftAlign = false;
            if (j < format.Length && format[j] == '-')
            {
                leftAlign = true;
                j++;
            }
            int widthStart = j;
            while (j < format.Length && char.IsDigit(format[j])) { j++; }
            int width = j > widthStart && int.TryParse(format.AsSpan(widthStart, j - widthStart), out int w)
                ? w : 0;
            int precision = -1;
            if (j < format.Length && format[j] == '.')
            {
                j++;
                int pStart = j;
                while (j < format.Length && char.IsDigit(format[j])) { j++; }
                if (j > pStart) { _ = int.TryParse(format.AsSpan(pStart, j - pStart), out precision); }
            }
            if (j >= format.Length) { builder.Append(format.AsSpan(i)); break; }
            char spec = format[j];
            if (spec is not ('d' or 'i' or 'u' or 's' or 'f' or 'x' or 'X'))
            {
                builder.Append(c);
                continue;
            }
            object value = argIndex < args.Length ? args[argIndex++] : string.Empty;
            string text;
            bool zeroPad = widthStart < j && format[widthStart] == '0' && !leftAlign;
            switch (spec)
            {
                case 'd':
                case 'i':
                case 'u':
                case 'x':
                case 'X':
                {
                    long number = value switch
                    {
                        int iv => iv,
                        long lv => lv,
                        float fv => (long)fv,
                        double dv => (long)dv,
                        _ => long.TryParse(value.ToString(), out long parsed) ? parsed : 0
                    };
                    text = spec is 'x' or 'X'
                        ? number.ToString(spec == 'x' ? "x" : "X")
                        : number.ToString();
                    break;
                }
                case 'f':
                {
                    double number = value switch
                    {
                        float fv => fv,
                        double dv => dv,
                        int iv => iv,
                        _ => double.TryParse(value.ToString(), out double parsed) ? parsed : 0
                    };
                    text = precision >= 0 ? number.ToString("F" + precision) : number.ToString();
                    break;
                }
                default:
                    text = value.ToString() ?? string.Empty;
                    break;
            }
            if (width > text.Length)
            {
                string pad = new string(zeroPad && spec is not 's' ? '0' : ' ', width - text.Length);
                text = leftAlign ? text + pad : pad + text;
            }
            builder.Append(text);
            i = j;
        }
        return ConstantValue.String(builder.ToString());
    }

    public override void CreateEntity(in EntityPath entityPath)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            _world.AddEntity(new BlankEntity(name, parent));
        }
    }

    public override void LoadImage(in EntityPath entityPath, string source)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            _world.AddEntity(new Image(name, parent, GetSpriteTexture(source)));
        }
    }

    public override void CreateSprite(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, string source)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            _world.AddEntity(new Sprite(name, parent, priority, GetSpriteTexture(source)))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    public override void CreateSpriteEx(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint srcX, uint srcY, uint width, uint height, string source)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            SpriteTexture texture = GetSpriteTexture(source, new DesignRectU(srcX, srcY, width, height));
            _world.AddEntity(new Sprite(name, parent, priority, texture))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    private SpriteTexture GetSpriteTexture(string source, DesignRectU? sourceRect = null)
    {
        // SCREEN and VIDEO mean "what is on screen now"; video frames are part of it.
        if (source.Equals("SCREEN", StringComparison.OrdinalIgnoreCase)
            || source.Equals("VIDEO", StringComparison.OrdinalIgnoreCase))
        {
            return _ctx.RenderContext.CaptureScreen() is { } frame
                ? SpriteTexture.FromCapture(frame, _ctx.RenderContext.DesignResolution)
                    .WithSourceRectangle(sourceRect)
                : SpriteTexture.SolidColor(RgbaFloat.Black, _ctx.RenderContext.DesignResolution);
        }
        return ResolveSpriteTexture(
            _world,
            source,
            sourceRect,
            s => _ctx.Content.RequestTexture(ResolveTexturePath(s)) is { } assetRef
                ? SpriteTexture.FromAsset(assetRef, sourceRect)
                : null,
            WarnMissingTexture);
    }

    internal static SpriteTexture ResolveSpriteTexture(
        World world,
        string source,
        DesignRectU? sourceRect,
        Func<string, SpriteTexture?> resolveAsset,
        Action<string>? warnMissing = null)
    {
        // Prefer an already loaded Image entity. Entity names such as
        // "タイトルイメージ１" are references to LoadImage objects, not VFS paths.
        if (TryResolveImageEntity(world, source, out Image sourceImage))
        {
            return sourceImage.Texture.WithSourceRectangle(sourceRect);
        }

        if (resolveAsset(source) is { } assetTexture)
        {
            return assetTexture;
        }

        warnMissing?.Invoke(source);
        // A missing texture must not paint over the official UI, so the fallback is
        // fully transparent rather than an opaque placeholder colour.
        return SpriteTexture.SolidColor(RgbaFloat.Clear, new DesignSizeU(50, 50));
    }

    internal static bool TryResolveImageEntity(World world, string source, out Image image)
    {
        image = null!;
        if (EntityPath.TryParse(source) is { } sourcePath
            && world.Get(sourcePath) is Image directImage)
        {
            image = directImage;
            return true;
        }
        if (!source.StartsWith('@')
            && EntityPath.TryParse("@" + source) is { } aliasPath
            && world.Get(aliasPath) is Image aliasImage)
        {
            image = aliasImage;
            return true;
        }
        return false;
    }

    private void WarnMissingTexture(string source)
    {
        if (_warnedMissingTextures.Add(source))
        {
            _log.Warn($"Failed to resolve texture '{source}' as image entity or VFS asset.");
        }
    }

    private readonly HashSet<string> _warnedMarkupTags = new(StringComparer.OrdinalIgnoreCase);

    private void WarnUnknownMarkupTag(string tag)
    {
        if (_warnedMarkupTags.Add(tag))
        {
            _log.Warn($"Unknown dialogue markup tag '<{tag}>' ignored; its text is kept.");
        }
    }

    public override void CreateDialogueBox(
        in EntityPath entityPath,
        int priority,
        NsCoordinate x,
        NsCoordinate y,
        uint width,
        uint height,
        bool inheritTransform)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            var box = new DialogueBox(name, parent, priority, width, height)
            {
                InheritTransform = inheritTransform
            };
            _world.AddEntity(box).WithPosition(_ctx.RenderContext, x, y);
        }
    }

    public override void CreateCamera(in EntityPath entityPath, NsCoordinate x, NsCoordinate y, NsNumeric z)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent)) { return; }
        var camera = new Camera(name, parent);
        camera.MoveTo(x, y, z, TimeSpan.Zero, NsEaseFunction.Linear);
        _world.AddEntity(camera);
    }

    public override void MoveCamera(in EntityQuery query, TimeSpan duration, NsCoordinate x, NsCoordinate y, NsNumeric z, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        foreach (Entity entity in Query(query))
        {
            (entity as Camera)?.MoveTo(x, y, z, duration, easeFunction);
        }
        _animated = true;
        WaitOpt(Thread.WaitCondition.MoveCompleted, query, AdjustDuration(waitTimeout));
    }

    public override void CreateTextBlock(
        in EntityPath entityPath,
        int priority,
        NsCoordinate x,
        NsCoordinate y,
        NsTextDimension width,
        NsTextDimension height,
        string markup)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            uint? maxWidth = width.Variant == NsTextDimensionVariant.Value
                ? (uint)Math.Max(0, width.Value ?? 0)
                : null;
            uint? maxHeight = height.Variant == NsTextDimensionVariant.Value
                ? (uint)Math.Max(0, height.Value ?? 0)
                : null;
            var textBlock = new TextBlock(
                name,
                parent,
                priority,
                markup,
                _ctx.RenderContext.Text,
                _ctx.FontSettings,
                maxWidth,
                maxHeight,
                WarnUnknownMarkupTag
            );
            _world.AddEntity(textBlock).WithPosition(_ctx.RenderContext, x, y);
            if (x.Kind == NsCoordinateKind.Inherit && IsChoiceLabel(textBlock))
            {
                // A choice has no position to inherit; its label is centred on the screen.
                textBlock.Transform.Position.X =
                    (_ctx.RenderContext.DesignResolution.Width - textBlock.GetSize(_ctx.RenderContext).Width) / 2;
            }
        }
    }

    internal static bool IsChoiceLabel(Entity entity)
    {
        for (Entity? parent = entity.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is RenderItem) { return false; }
            if (parent is Choice) { return true; }
        }
        return false;
    }

    public override void SetFont(
        string family,
        uint size,
        NsColor color,
        NsColor outlineColor,
        NsFontWeight weight,
        NsOutlineOffset outlineOffset)
    {
        string normalizedFamily = family.TrimStart('@');
        var fontKey = new FontFaceKey(normalizedFamily, FontStyle.Regular);
        // A null colour in the script means "leave the current colour alone".
        Vector4 textColor = color.IsUnspecified
            ? _ctx.FontSettings.DefaultTextColor
            : color.ToRgbaFloat().ToVector4();
        // Without an offset ("null"/NONE) the text has no outline.
        Vector4? outlineColorValue = outlineColor.IsUnspecified || outlineOffset == NsOutlineOffset.Unspecified
            ? null
            : outlineColor.ToRgbaFloat().ToVector4();
        _ctx.FontSettings = _ctx.FontSettings with
        {
            Vertical = family.StartsWith('@'),
            DefaultFont = fontKey,
            DefaultFontSize = new PtFontSize(size),
            DefaultTextColor = textColor,
            DefaultOutlineColor = outlineColorValue
        };
    }

    /// <summary>
    /// Original name: SetTone. A null tone removes the filter.
    /// </summary>
    public override void SetTone(in EntityQuery query, NsTone? tone)
        => ForEachItem(query, item => item.Tone = tone);

    public override void SetColor(in EntityQuery query, NsColor color)
    {
        if (color.IsUnspecified) { return; }
        ForEachItem(query, item =>
        {
            // The alpha belongs to Fade.
            RgbaFloat tint = color.ToRgbaFloat();
            item.Color = new RgbaFloat(tint.R, tint.G, tint.B, item.Color.A);
        });
    }

    /// <summary>
    /// Original name: SetBlur. Routed to the same box-blur pipeline as SetShade;
    /// the duration and wait semantics are not modelled yet.
    /// </summary>
    public override void Blur(
        in EntityQuery query,
        bool enable,
        uint passes,
        TimeSpan duration,
        TimeSpan waitTimeout)
    {
        BoxBlur(query, enable ? passes : 0u);
    }

    public override void ClearScore(bool global) => VM.ClearVariables(flags: global);

    public override void LoadFont(
        in EntityQuery query,
        string family,
        uint size,
        NsColor color,
        NsColor outlineColor,
        NsFontWeight weight,
        NsOutlineOffset outlineOffset,
        string glyphs)
    {
        // The glyph list is a preload hint; glyphs are rasterised on demand.
    }

    public override void CreateChoice(in EntityPath entityPath)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            var choice = new Choice(name, parent);
            _world.AddEntity(choice);
            choice.InitializeParts(_world);
        }
    }

    public override void SetNextFocus(in EntityQuery first, in EntityQuery second, NsFocusDirection focusDirection)
    {
        ChoiceController controller = GetChoiceController();
        controller.SetNextFocus(first, second, focusDirection);
    }

    public override void BeginSelect() => _selectIteration++;

    public override bool HandleInputEvents(in EntityQuery uiElementPath)
    {
        ChoiceController controller = GetChoiceController();
        bool activated = controller.HandleInputEvents(
            uiElementPath,
            GetChoiceInputState(),
            _selectIteration
        );
        if (controller.TakeClickUsed()) { _ctx.InputContext.DiscardPending(); }
        return activated;
    }

    public override void SelectEnd()
    {
        // The loop is over, by a choice or a "break". A tap latched for it (one that closed a
        // dialog by way of #SYSTEM_l_button_down) must not press a button of the next loop.
        _ctx.InputContext.DiscardPending();
        _choiceController?.SelectEnd();
    }

    public override void MoveCursor(int x, int y)
    {
    }

    public override Vector2 GetCursorPosition()
    {
        Vector2 pointer = _ctx.InputContext.PointerPosition;
        return _ctx.RenderContext.ScreenToDesign(pointer);
    }

    public override Vector2 GetPosition(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity is RenderItem item)
            {
                return new Vector2(item.Transform.Position.X, item.Transform.Position.Y);
            }
            foreach (Entity descendant in entity.GetDescendants())
            {
                if (descendant is RenderItem child)
                {
                    return new Vector2(child.Transform.Position.X, child.Transform.Position.Y);
                }
            }
        }
        return Vector2.Zero;
    }

    private ChoiceController GetChoiceController()
        => _choiceController ??= new ChoiceController(_world, _ctx.RenderContext);

    // Sampled once per select iteration, so every case of the iteration sees the same input.
    private ChoiceInputState GetChoiceInputState()
    {
        if (_selectIteration != _choiceInputFrameId)
        {
            _choiceInputFrameId = _selectIteration;
            InputContext input = _ctx.InputContext;
            Vector2? click = input.PendingClick;
            Vector2 pointer = click ?? input.PointerPosition;
            bool moved = input.PointerMoved || pointer != _lastSelectPointer;
            _lastSelectPointer = pointer;
            var keys = input.TakeSelectKeys();
            _choiceInput = new ChoiceInputState(
                pointer,
                input.HasPointer || click is not null,
                click is not null,
                input.PointerDown,
                keys.Confirm,
                keys.Left,
                keys.Right,
                keys.Up,
                keys.Down,
                moved
            );
        }
        return _choiceInput;
    }

    public override int GetWidth(in EntityQuery query)
    {
        return _world.Query(query) is [RenderItem renderItem, ..]
            ? (int)renderItem.GetSize(_ctx.RenderContext).Width
            : 0;
    }

    public override int GetHeight(in EntityQuery query)
    {
        return _world.Query(query) is [RenderItem renderItem, ..]
            ? (int)renderItem.GetSize(_ctx.RenderContext).Height
            : 0;
    }

    public override void CreateThread(in EntityPath entityPath, string target, NsCoordinate x, NsCoordinate y)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            NsScriptThreadState? vmState = VM.CreateThread(CurrentModule.Name, target);
            if (vmState.HasValue)
            {
                _world.AddEntity(new Thread(name, parent, vmState.Value, isMain: false));
            }
        }
    }

    public override void CreateRectangle(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint width, uint height, NsColor color)
    {
        if (ResolveEntityPath(entityPath, out EntityName entityName, out Entity? parent))
        {
            var size = new DesignSize(width, height);
            _world.AddEntity(new SolidColorRect(entityName, parent, priority, color.ToRgbaFloat(), size))
                .WithPosition(_ctx.RenderContext, x, y);
        }
    }

    public override void Move(in EntityQuery query, TimeSpan duration, NsCoordinate dstX, NsCoordinate dstY, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        foreach (Entity entity in Query(query))
        {
            foreach (Entity node in entity.DescendantsAndSelf(selfFirst: false))
            {
                node.Move(_ctx.RenderContext, dstX, dstY, duration, easeFunction);
            }
        }

        _animated = true;
        WaitOpt(Thread.WaitCondition.MoveCompleted, query, waitTimeout);
    }

    public override void Fade(in EntityQuery query, TimeSpan duration, NsRational dstOpacity, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        int mark = IsWildcard(query) ? CurrentThread.State.ChapterMark : 0;
        foreach (Entity entity in Query(query))
        {
            foreach (Entity node in entity.DescendantsAndSelf(selfFirst: false))
            {
                if (mark > 0 && node is RenderItem item && item.CreationId < mark) { continue; }
                node.Fade(dstOpacity, duration, easeFunction);
            }
        }

        _animated = true;
        WaitOpt(Thread.WaitCondition.FadeCompleted, query, waitTimeout);
    }

    public override void Rotate(in EntityQuery query, TimeSpan duration, NsNumeric dstRotationX, NsNumeric dstRotationY, NsNumeric dstRotationZ, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        foreach (Entity entity in Query(query))
        {
            foreach (Entity node in entity.DescendantsAndSelf(selfFirst: false))
            {
                node.Rotate(dstRotationX, dstRotationY, dstRotationZ, duration, easeFunction);
            }
        }

        _animated = true;
        WaitOpt(Thread.WaitCondition.RotateCompleted, query, waitTimeout);
    }

    public override void Zoom(in EntityQuery query, TimeSpan duration, NsRational dstScaleX, NsRational dstScaleY, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        duration = AdjustDuration(duration);
        waitTimeout = AdjustDuration(waitTimeout);
        foreach (Entity entity in Query(query))
        {
            // '@n' operands are relative to the entity's current scale; plain values
            // replace it.
            Vector3 current = entity is RenderItem renderItem
                ? renderItem.Transform.Scale
                : Vector3.One;
            float scaleX = dstScaleX.Rebase(1.0f);
            float scaleY = dstScaleY.Rebase(1.0f);
            if (dstScaleX.IsDelta) { scaleX += current.X; }
            if (dstScaleY.IsDelta) { scaleY += current.Y; }
            entity.Scale(new Vector3(scaleX, scaleY, 1.0f), duration, easeFunction);
        }

        _animated = true;
        WaitOpt(Thread.WaitCondition.ZoomCompleted, query, waitTimeout);
    }

    private void WaitOpt(Thread.WaitCondition condition, in EntityQuery query, TimeSpan timeout)
    {
        if (timeout != TimeSpan.Zero)
        {
            TimeSpan deadline = Clock.Elapsed + timeout;
            CurrentThread.Wait(new Thread.WaitOperation(condition, query, deadline));
        }
    }

    private TimeSpan AdjustDuration(TimeSpan duration)
    {
        return false
            ? TimeSpan.FromSeconds(duration.TotalSeconds / 10.0d)
            : duration;
    }

    public override void SetAlias(in EntityQuery query, in EntityAlias alias)
    {
        if (_world.IsValidAlias(alias))
        {
            foreach (Entity entity in Query(query))
            {
                entity.SetAlias(alias);
            }
        }
    }

    public override void Request(in EntityQuery query, NsEntityAction action)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity.Request(action))
            {
                if (action == NsEntityAction.DestroyWhenIdle) { _disused.Add(entity); }
            }
            else
            {
                string key = $"{action}|{entity.GetAbsolutePath()}";
                if (_warnedRequests.Add(key))
                {
                    _log.Warn(
                        $"Thread {CurrentThread.Name.ToString()} | " +
                        $"Action '{action.ToString()}' not implemented for entity '{entity.GetAbsolutePath()}'"
                    );
                }
            }
        }
    }

    public override void Wait(TimeSpan delay)
    {
        CurrentThread.Wait(Thread.WaitOperation.Suspend(Clock.Elapsed + delay));
    }

#if TYN_ANDROID
    public override void Exit() => _ctx.ShutdownSignal.Cancel();
#endif

    public override void WaitForInput()
    {
        _ctx.InputContext.DiscardPending();
        CurrentThread.Wait(Thread.WaitOperation.UserInput(deadline: null));
    }

    public override void WaitForInput(TimeSpan timeout)
    {
        CurrentThread.Wait(Thread.WaitOperation.UserInput(deadline: Clock.Elapsed + timeout));
    }

    public override void DestroyEntities(in EntityQuery query)
    {
        _world.DestroyEntities(query);
    }
}
