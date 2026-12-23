using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using NitroSharp.NsScript.Primitives;

namespace NitroSharp.NsScript.VM;

internal sealed class BuiltInFunctionDispatcher
{
    private readonly ConstantValue[] _variables;
    private BuiltInFunctions _impl;
    private ConstantValue? _result;

    public BuiltInFunctionDispatcher(ConstantValue[] variables)
    {
        _variables = variables;
        _impl = null!;
    }

    private void SetResult(in ConstantValue value)
    {
        _result = value;
    }

    /// <summary>
    /// Resets the per-call result so a skipped call never leaks the previous one.
    /// </summary>
    public void BeginCall() => _result = null;

    /// <summary>
    /// Returns and clears the value produced by the last call, if any.
    /// </summary>
    public ConstantValue? TakeResult()
    {
        ConstantValue? result = _result;
        _result = null;
        return result;
    }

    public ConstantValue? Dispatch(
        BuiltInFunctions impl,
        BuiltInFunction function,
        ReadOnlySpan<ConstantValue> arguments)
    {
        _impl = impl;
        var args = new ArgConsumer(arguments);
        switch (function)
        {
            case BuiltInFunction.Position:
                Position(ref args);
                break;
            case BuiltInFunction.CursorPosition:
                CursorPosition(ref args);
                break;

            case BuiltInFunction.MoveCursor:
                MoveCursor(ref args);
                break;

            case BuiltInFunction.CreateBacklog:
                CreateBacklog(ref args);
                break;
            case BuiltInFunction.SetBacklog:
                SetBacklog(ref args);
                break;
            case BuiltInFunction.ClearBacklog:
                ClearBacklog();
                break;
            case BuiltInFunction.EnableBacklog:
                EnableBacklog();
                break;

            case BuiltInFunction.CreateName:
                CreateName(ref args);
                break;
            case BuiltInFunction.SetAlias:
                SetAlias(ref args);
                break;
            case BuiltInFunction.Request:
                Request(ref args);
                break;
            case BuiltInFunction.Delete:
                Delete(ref args);
                break;
            case BuiltInFunction.CreateProcess:
                CreateProcess(ref args);
                break;
            case BuiltInFunction.Wait:
                Wait(ref args);
                break;
            case BuiltInFunction.WaitKey:
                WaitKey(ref args);
                break;
            case BuiltInFunction.Reset:
                Reset();
                break;

            case BuiltInFunction.CreateCube:
                CreateCube(ref args);
                break;
            case BuiltInFunction.CreateChoice:
                CreateChoice(ref args);
                break;
            case BuiltInFunction.SetNextFocus:
                SetNextFocus(ref args);
                break;
            case BuiltInFunction.LoadColor:
                LoadColor(ref args);
                break;
            case BuiltInFunction.LoadImage:
                LoadImage(ref args);
                break;
            case BuiltInFunction.CreateColor:
                CreateColor(ref args);
                break;
            case BuiltInFunction.CreateTexture:
                CreateTexture(ref args);
                break;
            case BuiltInFunction.CreateClipTexture:
                CreateClipTexture(ref args);
                break;
            case BuiltInFunction.DrawTransition:
                DrawTransition(ref args);
                break;
            case BuiltInFunction.CreateMask:
                CreateMask(ref args);
                break;
            case BuiltInFunction.CreateWindow:
                CreateWindow(ref args);
                break;
            case BuiltInFunction.SetShade:
                SetShade(ref args);
                break;
            case BuiltInFunction.SetTone:
                SetTone(ref args);
                break;

            case BuiltInFunction.CreateEffect:
                CreateEffect(ref args);
                break;

            case BuiltInFunction.Fade:
                Fade(ref args);
                break;
            case BuiltInFunction.Move:
                Move(ref args);
                break;
            case BuiltInFunction.Zoom:
                Zoom(ref args);
                break;
            case BuiltInFunction.Rotate:
                Rotate(ref args);
                break;
            case BuiltInFunction.BezierMove:
                BezierMove(ref args);
                break;
            case BuiltInFunction.Shake:
                Shake(ref args);
                break;
            case BuiltInFunction.WaitAction:
                WaitAction(ref args, fadeOnly: false);
                break;
            case BuiltInFunction.WaitMove:
                WaitMove(ref args);
                break;
            case BuiltInFunction.CreateText:
                CreateText(ref args);
                break;
            case BuiltInFunction.LoadText:
                LoadText(ref args);
                break;
            case BuiltInFunction.SetFont:
                SetFont(ref args);
                break;
            case BuiltInFunction.WaitText:
                WaitText(ref args);
                break;
            case BuiltInFunction.Draw:
                Draw();
                break;

            case BuiltInFunction.CreateSound:
                CreateSound(ref args);
                break;
            case BuiltInFunction.CreateMovie:
                CreateMovie(ref args);
                break;
            case BuiltInFunction.SetVolume:
                SetVolume(ref args);
                break;
            case BuiltInFunction.SetLoop:
                SetLoop(ref args);
                break;
            case BuiltInFunction.SetLoopPoint:
                SetLoopPoint(ref args);
                break;
            case BuiltInFunction.WaitPlay:
                WaitPlay(ref args);
                break;

            case BuiltInFunction.DurationTime:
                DurationTime(ref args);
                break;
            case BuiltInFunction.PassageTime:
                PassageTime(ref args);
                break;
            case BuiltInFunction.RemainTime:
                RemainTime(ref args);
                break;
            case BuiltInFunction.ImageHorizon:
                ImageHorizon(ref args);
                break;
            case BuiltInFunction.ImageVertical:
                ImageVertical(ref args);
                break;
            case BuiltInFunction.Random:
                Random(ref args);
                break;
            case BuiltInFunction.SoundAmplitude:
                SoundAmplitude(ref args);
                break;
            case BuiltInFunction.Platform:
                Platform();
                break;
            case BuiltInFunction.ModuleFileName:
                ModuleFileName();
                break;
            case BuiltInFunction.String:
                String(ref args);
                break;
            case BuiltInFunction.Integer:
                Integer(ref args);
                break;
            case BuiltInFunction.Time:
                Time();
                break;
            case BuiltInFunction.DateTime:
                DateTime(ref args);
                break;

            case BuiltInFunction.SetVertex:
                _impl.SetVertex(
                    args.TakeEntityQuery(),
                    args.TakeCoordinate(ConstantValue.BuiltInConstant(BuiltInConstant.Center)),
                    args.TakeCoordinate(ConstantValue.BuiltInConstant(BuiltInConstant.Center)));
                break;
            case BuiltInFunction.SetScrollSpeed:
                _impl.SetScrollSpeed(args.TakeEntityQuery(), args.TakeInt());
                break;
            case BuiltInFunction.CreateCamera:
                _impl.CreateCamera(
                    args.TakeEntityPath(), args.TakeCoordinate(), args.TakeCoordinate(), args.TakeNumeric());
                break;
            case BuiltInFunction.MoveCamera:
                MoveCamera(ref args);
                break;
            case BuiltInFunction.CreateScrollbar:
                CreateScrollbar(ref args);
                break;
            case BuiltInFunction.SetScrollbar:
                SetScrollbar(ref args);
                break;
            case BuiltInFunction.ScrollbarValue:
                ScrollbarValue(ref args);
                break;

            case BuiltInFunction.MountSavedata:
                MountSavedata(ref args);
                break;
            case BuiltInFunction.ExistSave:
                ExistSave(ref args);
                break;
            case BuiltInFunction.Save:
                Save(ref args);
                break;
            case BuiltInFunction.Load:
                Load(ref args);
                break;
            case BuiltInFunction.DeleteSaveFile:
                DeleteSaveFile(ref args);
                break;
            case BuiltInFunction.AvailableFile:
                AvailableFile(ref args);
                break;

            case BuiltInFunction.assert:
                Assert(ref args);
                break;
            case BuiltInFunction.assert_eq:
                AssertEqual(ref args);
                break;

            case BuiltInFunction.XBOX360_LockVideo:
                XBOX360_LockVideo(ref args);
                break;
            case BuiltInFunction.XBOX360_IsSignin:
                XBOX360_IsSignin(ref args);
                break;
            case BuiltInFunction.XBOX360_Presence:
                XBOX360_Presence(ref args);
                break;
            case BuiltInFunction.XBOX360_Achieved:
                XBOX360_Achieved(ref args);
                break;
            case BuiltInFunction.XBOX360_IsAchieved:
                XBOX360_IsAchieved(ref args);
                break;
            case BuiltInFunction.XBOX360_CheckStorage:
                XBOX360_CheckStorage(ref args);
                break;
            case BuiltInFunction.XBOX360_UserIndex:
                XBOX360_UserIndex(ref args);
                break;
            case BuiltInFunction.XBOX360_CurrentStorage:
                XBOX360_CurrentStorage(ref args);
                break;
            case BuiltInFunction.XBOX360_StorageSize:
                XBOX360_StorageSize(ref args);
                break;
            case BuiltInFunction.XBOX360_ExistContent:
                XBOX360_ExistContent(ref args);
                break;
            case BuiltInFunction.XBOX360_PadTrigger:
                XBOX360_PadTrigger(ref args);
                break;
            case BuiltInFunction.XBOX360_SelectStorage:
                XBOX360_SelectStorage(ref args);
                break;
            case BuiltInFunction.XBOX360_InitUser:
                XBOX360_InitUser();
                break;
            case BuiltInFunction.XBOX360_AwardGameIcon:
                XBOX360_AwardGameIcon();
                break;

            case BuiltInFunction.Exit:
                Exit();
                break;

            case BuiltInFunction.SetShortcut:
                _impl.SetShortcut(args.TakeString(), args.TakeString());
                break;
            case BuiltInFunction.ReadFile:
                SetResult(ConstantValue.String(_impl.ReadFile(args.TakeString())));
                break;
            case BuiltInFunction.WriteFile:
            {
                string path = args.TakeString();
                string content = args.TakeString();
                bool append = args.Count > 2 && args.Take().AsBool() == true;
                _impl.WriteFile(path, content, append);
                break;
            }
            case BuiltInFunction.MoviePlay:
                _impl.MoviePlay(args.TakeString(), args.TakeBool());
                break;
            case BuiltInFunction.DrawEffect:
                DrawEffect(ref args);
                break;
            case BuiltInFunction.EnableDirect3DHAL:
                SkipAll(ref args);
                _impl.EnableDirect3DHAL();
                break;
            case BuiltInFunction.System:
                SkipAll(ref args);
                _impl.System(arguments);
                break;
            case BuiltInFunction.Message:
                SkipAll(ref args);
                _impl.Message(arguments);
                break;
            case BuiltInFunction.DialogChangeState:
                SkipAll(ref args);
                _impl.DialogChangeState();
                break;
            case BuiltInFunction.DialogChangeState2:
                SkipAll(ref args);
                _impl.DialogChangeState2();
                break;
            case BuiltInFunction.DialogConfigStorage:
                SkipAll(ref args);
                _impl.DialogConfigStorage();
                break;
            case BuiltInFunction.DialogCautionSignIn:
                SkipAll(ref args);
                _impl.DialogCautionSignIn();
                break;
            case BuiltInFunction.Strstr:
            {
                string haystack = args.TakeString();
                string needle = args.TakeString();
                // 1-based position, 0 when absent: scripts test "== 1" for a prefix and
                // cut names with Substr(name, 0, Strstr(name, ".nss") - 1).
                SetResult(ConstantValue.Number(haystack.IndexOf(needle, StringComparison.Ordinal) + 1));
                break;
            }
            case BuiltInFunction.Substr:
            {
                string text = args.TakeString();
                int start = Math.Clamp(args.TakeInt(), 0, text.Length);
                int length = Math.Clamp(args.TakeInt(), 0, text.Length - start);
                SetResult(ConstantValue.String(text.Substring(start, length)));
                break;
            }
            case BuiltInFunction.Strlen:
                SetResult(ConstantValue.Number(args.TakeString().Length));
                break;
            case BuiltInFunction.WaitFade:
                WaitAction(ref args, fadeOnly: true);
                break;
            case BuiltInFunction.SoundEffect:
                SoundEffect(ref args);
                break;
            case BuiltInFunction.SetColor:
                _impl.SetColor(args.TakeEntityQuery(), args.TakeColor());
                break;
            case BuiltInFunction.EndScene:
                _impl.EndScene();
                break;
            case BuiltInFunction.Conquest:
            {
                string file = args.TakeString();
                ConstantValue name = args.TakeOpt(ConstantValue.Null);
                ConstantValue mark = args.TakeOpt(ConstantValue.Null);
                SetResult(_impl.ConquestValue(
                    file,
                    name.IsNull ? null : name.ConvertToString(),
                    mark.IsNull ? null : mark.AsBool()));
                break;
            }
            case BuiltInFunction.CreateStencil:
                _impl.CreateStencil(
                    args.TakeEntityPath(),
                    priority: args.TakeInt(),
                    x: args.TakeCoordinate(),
                    y: args.TakeCoordinate(),
                    threshold: args.TakeInt(),
                    imagePath: args.TakeString(),
                    inheritTransform: args.TakeBool());
                break;
            case BuiltInFunction.CreateSurface:
                SkipAll(ref args);
                _impl.CreateSurface();
                break;
            case BuiltInFunction.SetSurface:
                SkipAll(ref args);
                _impl.SetSurface();
                break;
            case BuiltInFunction.TextureRoll00H:
                SkipAll(ref args);
                _impl.TextureRoll00H();
                break;
            case BuiltInFunction.SceneFadeBG:
                SkipAll(ref args);
                _impl.SceneFadeBG();
                break;
            case BuiltInFunction.TokutenPatch:
                SkipAll(ref args);
                _impl.TokutenPatch();
                break;
            case BuiltInFunction.Boxframe:
                SkipAll(ref args);
                _impl.Boxframe();
                break;

            // Cases below were declared in BuiltInFunction but never dispatched, so
            // the calls silently did nothing.
            case BuiltInFunction.SetBlur:
                SetBlur(ref args);
                break;
            case BuiltInFunction.SetFrequency:
                SetFrequency(ref args);
                break;
            case BuiltInFunction.SetPan:
                SetPan(ref args);
                break;
            case BuiltInFunction.SetStream:
                SetStream(ref args);
                break;
            case BuiltInFunction.SetFov:
                SetFieldOfView(ref args);
                break;
            case BuiltInFunction.LoadFont:
                LoadFont(ref args);
                break;
            case BuiltInFunction.ClearScore:
                ClearScore(ref args);
                break;
        }

        static void SkipAll(ref ArgConsumer args)
        {
            int count = args.Count;
            for (int i = 0; i < count; i++) { args.Skip(); }
        }

        return TakeResult();
    }

    /// <summary>
    /// SetBlur(entity, ...). The scripts use three shapes:
    /// <code>
    /// SetBlur("絵窓", false)                        // just turn it off
    /// SetBlur("絵ブラー１", 8, true, 400, 200)       // passes, enable, duration, feather
    /// SetBlur("絵背景200", true, 4, 500, 50, false)  // enable, passes, duration, feather, wait
    /// </code>
    /// The operand order after the entity name is therefore decided by type.
    /// </summary>
    private void SetBlur(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        if (args.Count == 0)
        {
            _impl.Blur(query, false, 0, TimeSpan.Zero, TimeSpan.Zero);
            return;
        }

        uint passes = 0;
        bool enable;
        if (args.PeekType() is BuiltInType.Numeric or BuiltInType.Null)
        {
            // 5-operand form: passes first.
            passes = args.TakeUInt();
            enable = args.Remaining > 0 && args.TakeBool();
        }
        else
        {
            // 2- and 6-operand forms: the flag comes first.
            enable = args.TakeBool();
            if (args.Remaining > 0) { passes = args.TakeUInt(); }
        }

        TimeSpan duration = args.Remaining > 0 ? args.TakeTimeSpan() : TimeSpan.Zero;
        if (args.Remaining > 0) { args.Skip(); }          // feather, unused
        bool wait = args.Remaining > 0 && args.TakeBool();
        args.SkipRemaining();

        _impl.Blur(query, enable, passes, duration, wait ? duration : TimeSpan.Zero);
    }

    /// <summary>
    /// SetFrequency(entity, duration, value, ease) - playback rate of an audio entity.
    /// </summary>
    private void SetFrequency(ref ArgConsumer args)
    {
        _impl.SetFrequency(
            args.TakeEntityQuery(),
            duration: args.TakeTimeSpan(),
            value: args.TakeInt(),
            args.TakeOptEaseFunction()
        );
    }

    /// <summary>
    /// SetPan(entity, duration, value, ease) - stereo panning of an audio entity.
    /// </summary>
    /// <summary>SoundEffect(entity, effect name[, up to four numbers]); null takes the effect off.</summary>
    private void SoundEffect(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        ConstantValue name = args.TakeOpt(ConstantValue.Null);
        Span<int> parameters = stackalloc int[4];
        int count = 0;
        while (count < parameters.Length && args.Remaining > 0) { parameters[count++] = args.TakeInt(); }
        _impl.SoundEffect(query, name.IsNull ? null : name.ConvertToString(), parameters[..count]);
    }

    private void SetPan(ref ArgConsumer args)
    {
        _impl.SetPan(
            args.TakeEntityQuery(),
            duration: args.TakeTimeSpan(),
            value: args.TakeInt(),
            args.TakeOptEaseFunction()
        );
    }

    /// <summary>
    /// SetStream(entity, milliseconds) - seek an audio stream.
    /// </summary>
    private void SetStream(ref ArgConsumer args)
    {
        _impl.SetStream(args.TakeEntityQuery(), args.TakeTimeSpan());
    }

    /// <summary>
    /// SetFov(cube, degrees) - only used by function_cockpit.
    /// </summary>
    private void SetFieldOfView(ref ArgConsumer args)
    {
        _impl.SetFieldOfView(args.TakeEntityQuery(), args.TakeNumber());
    }

    /// <summary>
    /// LoadFont(entity, family, size, color, outline, weight, outlineOffset, glyphs).
    /// The glyph list is a preload hint; the host may ignore it.
    /// </summary>
    private void LoadFont(ref ArgConsumer args)
    {
        _impl.LoadFont(
            args.TakeEntityQuery(),
            family: args.TakeString(),
            size: args.TakeUInt(),
            color: args.TakeColor(),
            outlineColor: args.TakeColor(),
            weight: NsFontWeight.From(args.Take()),
            outlineOffset: args.TakeOutlineOffset(),
            glyphs: args.TakeString()
        );
    }

    /// <summary>
    /// ClearScore(scope) - Local or Global.
    /// </summary>
    private void ClearScore(ref ArgConsumer args)
    {
        _impl.ClearScore(args.TakeConstant() == BuiltInConstant.Global);
    }

    private void Draw()
    {
        _impl.Draw();
    }

    private void Shake(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        _impl.Shake(
            query,
            duration,
            startX: args.TakeCoordinate(),
            startY: args.TakeCoordinate(),
            endX: args.TakeCoordinate(),
            endY: args.TakeCoordinate(),
            freq: args.TakeUInt(),
            args.TakeEaseFunction(),
            args.TakeAnimWaitTimeout(duration)
        );
    }

    private void Reset()
    {
        _impl.Reset();
    }

    private void CreateMovie(ref ArgConsumer args)
    {
        _impl.PlayVideo(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            loop: args.TakeBool(),
            alpha: args.TakeBool(),
            source: args.TakeString()
        );
    }

    private void WaitPlay(ref ArgConsumer args)
    {
        _impl.WaitPlay(args.TakeEntityQuery());
    }

    private void Load(ref ArgConsumer args)
    {
        _impl.LoadGame(slot: args.TakeUInt());
    }

    private void AvailableFile(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.FileExists(path: args.TakeString()));
    }

    private void MountSavedata(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.MountSaveData(slot: args.TakeUInt()));
    }

    private void ExistSave(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.SaveExists(slot: args.TakeUInt()));
    }

    private void Save(ref ArgConsumer args)
    {
        _impl.SaveGame(slot: args.TakeUInt());
    }

    private void DeleteSaveFile(ref ArgConsumer args)
    {
        _impl.DeleteSave(slot: args.TakeUInt());
    }

    private void CreateCube(ref ArgConsumer args)
    {
        _impl.CreateCube(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString(),
            args.TakeString()
        );
    }

    private void CursorPosition(ref ArgConsumer args)
    {
        short xSlot = args.TakeRef();
        short ySlot = args.TakeRef();
        Vector2 position = _impl.GetCursorPosition();
        _variables[xSlot] = ConstantValue.Number((int)position.X);
        _variables[ySlot] = ConstantValue.Number((int)position.Y);
    }

    private void Position(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        short xSlot = args.TakeRef();
        short ySlot = args.TakeRef();
        Vector2 position = _impl.GetPosition(query);
        _variables[xSlot] = ConstantValue.Number((int)position.X);
        _variables[ySlot] = ConstantValue.Number((int)position.Y);
    }

    private void SetScrollbar(ref ArgConsumer args)
    {
        _impl.SetScrollbar(scrollbar: args.TakeEntityQuery(), parent: args.TakeEntityQuery());
    }

    private void CreateBacklog(ref ArgConsumer args)
    {
        _impl.CreateBacklog(args.TakeEntityPath(), priority: args.TakeInt());
    }

    private void SetBacklog(ref ArgConsumer args)
    {
        _impl.SetBacklog(args.TakeString());
    }

    private void ClearBacklog()
    {
        _impl.ClearBacklog();
    }

    private void MoveCursor(ref ArgConsumer args)
    {
        _impl.MoveCursor(x: args.TakeInt(), y: args.TakeInt());
    }

    private void XBOX360_IsAchieved(ref ArgConsumer args)
    {
        args.TakeInt();
        _result = ConstantValue.True;
    }

    private void EnableBacklog()
    {
        _result = ConstantValue.True;
    }

    private void Exit()
    {
        _impl.Exit();
    }

    private void SetFont(ref ArgConsumer args)
    {
        _impl.SetFont(
            family: args.TakeString(),
            size: args.TakeUInt(),
            color: args.TakeColor(),
            outlineColor: args.TakeColor(),
            weight: NsFontWeight.From(args.Take()),
            outlineOffset: args.TakeOutlineOffset()
        );
    }

    private void CreateScrollbar(ref ArgConsumer args)
    {
        _impl.CreateScrollbar(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x1: args.TakeInt(),
            y1: args.TakeInt(),
            x2: args.TakeInt(),
            y2: args.TakeInt(),
            initialValue: args.TakeRational(),
            scrollDirection: EnumConversions.ToScrollDirection(args.TakeConstant()),
            knobImage: args.TakeString()
        );
    }

    private void ScrollbarValue(ref ArgConsumer args)
    {
        EntityQuery scrollbarEntity = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetScrollbarValue(scrollbarEntity)));
    }

    private void WaitMove(ref ArgConsumer args)
    {
        _impl.WaitMove(args.TakeEntityQuery());
    }

    private void WaitAction(ref ArgConsumer args, bool fadeOnly)
    {
        EntityQuery query = args.TakeEntityQuery();
        // Anything but a number means no time limit; scripts also contain "nulll".
        float limit = args.TakeOpt(ConstantValue.Null).AsNumber() ?? 0;
        TimeSpan? timeout = limit > 0 ? TimeSpan.FromMilliseconds(limit) : null;
        if (fadeOnly) { _impl.WaitFade(query, timeout); }
        else { _impl.WaitAction(query, timeout); }
    }

    private void CreateName(ref ArgConsumer args)
    {
        _impl.CreateEntity(args.TakeEntityPath());
    }

    private void BezierMove(ref ArgConsumer args)
    {
        _impl.BezierMove(
            args.TakeEntityQuery(),
            duration: args.TakeTimeSpan(),
            args.TakeBezierCurve(),
            args.TakeEaseFunction(),
            wait: args.TakeBool()
        );
    }

    private void CreateMask(ref ArgConsumer args)
    {
        _impl.CreateAlphaMask(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            imagePath: args.TakeString(),
            inheritTransform: args.TakeBool()
        );
    }

    private void CreateEffect(ref ArgConsumer args)
    {
        _impl.CreateEffect(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            effectName: args.TakeString()
        );
    }

    private void SetTone(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        // A null tone cancels the effect (SetTone("@*", null)).
        BuiltInConstant? tone = args.TakeOptConstant();
        if (tone is null)
        {
            _impl.SetTone(query, null);
            return;
        }

        _impl.SetTone(query, EnumConversions.ToTone(tone.Value));
    }

    private void SetShade(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        // SetShade(entity, NOMORE) stops blurring.
        BuiltInConstant? grade = args.TakeOptConstant();
        if (grade is null)
        {
            _impl.BoxBlur(query, 0);
            return;
        }

        _impl.BoxBlur(query, EnumConversions.ToBlurPasses(grade.Value));
    }

    private void CreateText(ref ArgConsumer args)
    {
        _impl.CreateTextBlock(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeDimension(),
            height: args.TakeDimension(),
            markup: args.TakeString()
        );
    }

    private void Integer(ref ArgConsumer args)
    {
        ConstantValue value = args.TakeOpt(ConstantValue.Null);
        switch (value.Type)
        {
            case BuiltInType.Numeric:
                value = ConstantValue.Number((int)value.AsNumber()!.Value);
                break;
            //default:
            //    UnexpectedArgType<ConstantValue>(0, BuiltInType.Integer, value.Type);
            //    break;
        }

        SetResult(value);
    }

    private void CreateWindow(ref ArgConsumer args)
    {
        _impl.CreateDialogueBox(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            inheritTransform: args.TakeBool()
        );
    }

    private void LoadText(ref ArgConsumer args)
    {
        string subroutineName = args.TakeString();
        string boxName = args.TakeString();
        string blockName = args.TakeString().TrimStart('@');
        _impl.LoadText(
            subroutineName,
            EntityPath.Parse(boxName + "/" + blockName),
            blockName,
            maxWidth: args.TakeUInt(),
            maxHeight: args.TakeUInt(),
            letterSpacing: args.TakeInt(),
            lineSpacing: args.TakeInt()
        );
    }

    private void WaitText(ref ArgConsumer args)
    {
        _impl.WaitText(args.TakeEntityQuery(), args.TakeTimeSpan());
    }

    private void SetVolume(ref ArgConsumer args)
    {
        _impl.SetVolume(
            args.TakeEntityQuery(),
            duration: args.TakeTimeSpan(),
            volume: args.TakeRational()
        );
    }

    private void CreateSound(ref ArgConsumer args)
    {
        _impl.LoadAudio(
            args.TakeEntityPath(),
            kind: args.TakeAudioKind(),
            fileName: args.TakeString()
        );
    }

    private void WaitKey(ref ArgConsumer args)
    {
        if (args.Count > 0)
        {
            TimeSpan timeout = args.TakeTimeSpan();
            _impl.WaitForInput(timeout);
        }
        else
        {
            _impl.WaitForInput();
        }
    }

    private void Wait(ref ArgConsumer args)
    {
        _impl.Wait(args.TakeTimeSpan());
    }

    private void SetLoopPoint(ref ArgConsumer args)
    {
        _impl.SetLoopRegion(
            args.TakeEntityQuery(),
            loopStart: args.TakeTimeSpan(),
            loopEnd: args.TakeTimeSpan()
        );
    }

    private void SetLoop(ref ArgConsumer args)
    {
        _impl.ToggleLooping(
            args.TakeEntityQuery(),
            enable: args.TakeBool()
        );
    }

    private void Zoom(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        // The scale operands accept '@n' (relative). The VM keeps that flag so the
        // host can add the value to the entity's current scale.
        NsRational dstScaleX = args.TakeScaleRational();
        NsRational dstScaleY = args.TakeScaleRational();
        _impl.Zoom(
            query,
            duration,
            dstScaleX,
            dstScaleY,
            easeFunction: args.TakeEaseFunction(),
            args.TakeAnimWaitTimeout(duration)
        );
    }

    private void Rotate(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        _impl.Rotate(
            query,
            duration,
            dstRotationX: args.TakeNumeric(),
            dstRotationY: args.TakeNumeric(),
            dstRotationZ: args.TakeNumeric(),
            args.TakeEaseFunction(),
            args.TakeAnimWaitTimeout(duration)
        );
    }

    private void Move(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        NsCoordinate dstX = args.TakeCoordinate();
        NsCoordinate dstY = args.TakeCoordinate();
        (NsEaseFunction easeFunction, TimeSpan waitTimeout) = args.TakeEaseAndWait(duration);
        _impl.Move(
            query,
            duration,
            dstX, dstY,
            easeFunction,
            waitTimeout
        );
    }

    private void MoveCamera(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        NsCoordinate x = args.TakeCoordinate();
        NsCoordinate y = args.TakeCoordinate();
        NsNumeric z = args.TakeNumeric();
        (NsEaseFunction easeFunction, TimeSpan waitTimeout) = args.TakeEaseAndWait(duration);
        _impl.MoveCamera(query, duration, x, y, z, easeFunction, waitTimeout);
    }

    private void DrawEffect(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        string effect = args.TakeString();
        NsRational start = args.TakeRational();
        NsRational end = args.TakeRational();
        (NsEaseFunction easeFunction, TimeSpan waitTimeout) = args.TakeEaseAndWait(duration);
        _impl.DrawEffect(query, duration, effect, start, end, easeFunction, waitTimeout);
    }

    private void Fade(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        if (args.Count == 0)
        {
            _impl.Fade(query, TimeSpan.Zero, new NsRational(0, 1000), NsEaseFunction.Linear, TimeSpan.Zero);
            return;
        }

        TimeSpan duration = args.TakeTimeSpan();
        NsRational dstOpacity = args.TakeRational();
        (NsEaseFunction easeFunction, TimeSpan waitTimeout) = args.TakeEaseAndWait(duration);
        _impl.Fade(
            query,
            duration,
            dstOpacity,
            easeFunction,
            waitTimeout
        );
    }

    private void DrawTransition(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        TimeSpan duration = args.TakeTimeSpan();
        _impl.BeginTransition(
            query,
            duration,
            srcFadeAmount: args.TakeRational(),
            dstFadeAmount: args.TakeRational(),
            feather: args.TakeRational(),
            args.TakeEaseFunction(),
            maskFileName: args.TakeString(),
            waitTimeout: args.TakeAnimWaitTimeout(duration)
        );
    }

    private void SetAlias(ref ArgConsumer args)
    {
        _impl.SetAlias(args.TakeEntityQuery(), alias: args.TakeEntityAlias());
    }

    private void Request(ref ArgConsumer args)
    {
        _impl.Request(args.TakeEntityQuery(), args.TakeEntityAction());
    }

    private void Delete(ref ArgConsumer args)
    {
        _impl.DestroyEntities(args.TakeEntityQuery());
    }

    private void CreateProcess(ref ArgConsumer args)
    {
        EntityPath entityPath = args.TakeEntityPath();
        args.Skip();
        NsCoordinate x = args.TakeCoordinate();
        NsCoordinate y = args.TakeCoordinate();
        string target = args.TakeString();
        _impl.CreateThread(entityPath, target, x, y);
    }

    private void CreateChoice(ref ArgConsumer args)
    {
        _impl.CreateChoice(args.TakeEntityPath());
    }

    private void SetNextFocus(ref ArgConsumer args)
    {
        _impl.SetNextFocus(
            first: args.TakeEntityQuery(),
            second: args.TakeEntityQuery(),
            args.TakeFocusDirection()
        );
    }

    private void LoadColor(ref ArgConsumer args)
    {
        _impl.LoadColor(
            args.TakeEntityPath(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            args.TakeColor()
        );
    }

    private void LoadImage(ref ArgConsumer args)
    {
        _impl.LoadImage(
            args.TakeEntityPath(),
            source: args.TakeString()
        );
    }

    private void CreateColor(ref ArgConsumer args)
    {
        static NsColor takeColor(ref ArgConsumer args)
        {
            // Special case:
            // CreateColor("back05", 100, 0, 0, 1280, 720, null, "Black");
            //                                             ^^^^
            if (args.Count == 8)
            {
                args.Skip();
            }

            return args.TakeColor();
        }

        _impl.CreateRectangle(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            color: takeColor(ref args)
        );
    }

    private void CreateTexture(ref ArgConsumer args)
    {
        EntityPath entityPath = args.TakeEntityPath();
        int priority = args.TakeInt();
        NsCoordinate x = args.TakeCoordinate();
        NsCoordinate y = args.TakeCoordinate();

        ConstantValue arg4 = args.TakeOpt(ConstantValue.Null);
        string fileOrEntityName = arg4.Type switch
        {
            BuiltInType.String => arg4.AsString()!,
            BuiltInType.BuiltInConstant => arg4.ConvertToString(),
            _ => args.UnexpectedType<string>(arg4.Type)
        };

        _impl.CreateSprite(entityPath, priority, x, y, fileOrEntityName);
    }

    private void CreateClipTexture(ref ArgConsumer args)
    {
        _impl.CreateSpriteEx(
            args.TakeEntityPath(),
            priority: args.TakeInt(),
            x: args.TakeCoordinate(),
            y: args.TakeCoordinate(),
            srcX: args.TakeUInt(),
            srcY: args.TakeUInt(),
            width: args.TakeUInt(),
            height: args.TakeUInt(),
            source: args.TakeString()
        );
    }

    private void Time()
    {
        SetResult(ConstantValue.Number(_impl.GetSecondsElapsed()));
    }

    private void DateTime(ref ArgConsumer args)
    {
        short yearSlot = args.TakeRef();
        short monthSlot = args.TakeRef();
        short daySlot = args.TakeRef();
        short hourSlot = args.TakeRef();
        short minuteSlot = args.TakeRef();
        short secondSlot = args.TakeRef();
        DateTime now = _impl.GetDateTime();
        _variables[yearSlot] = ConstantValue.Number(now.Year);
        _variables[monthSlot] = ConstantValue.Number(now.Month);
        _variables[daySlot] = ConstantValue.Number(now.Day);
        _variables[hourSlot] = ConstantValue.Number(now.Hour);
        _variables[minuteSlot] = ConstantValue.Number(now.Minute);
        _variables[secondSlot] = ConstantValue.Number(now.Second);
    }

    private void String(ref ArgConsumer args)
    {
        string format = args.TakeString();
        var list = new List<object>();
        foreach (ref readonly ConstantValue arg in args.AsSpan(1))
        {
            int? num = (int?)arg.AsNumber();
            if (num is not null)
            {
                list.Add(num.Value);
            }
            else
            {
                list.Add(arg.ConvertToString());
            }
        }

        SetResult(_impl.FormatString(format, list.ToArray()));
    }

    private void ModuleFileName()
    {
        SetResult(ConstantValue.String(_impl.GetCurrentModuleName()));
    }

    private void Platform()
    {
        SetResult(ConstantValue.Number(_impl.GetPlatformId()));
    }

    private void SoundAmplitude(ref ArgConsumer args)
    {
        string something = args.TakeString();
        string characterName = args.TakeString();
        SetResult(ConstantValue.Number(_impl.GetSoundAmplitude(characterName)));
    }

    private void Random(ref ArgConsumer args)
    {
        int max = args.TakeInt();
        SetResult(ConstantValue.Number(_impl.GetRandomNumber(max)));
    }

    private void ImageHorizon(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetWidth(query)));
    }

    private void ImageVertical(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetHeight(query)));
    }

    private void RemainTime(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetTimeRemaining(query)));
    }

    private void PassageTime(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetTimeElapsed(query)));
    }

    private void DurationTime(ref ArgConsumer args)
    {
        EntityQuery query = args.TakeEntityQuery();
        SetResult(ConstantValue.Number(_impl.GetMediaDuration(query)));
    }

    private void XBOX360_AwardGameIcon()
    {
    }

    private void XBOX360_InitUser()
    {
    }

    private void XBOX360_SelectStorage(ref ArgConsumer args)
    {
        int storage = args.TakeInt();
        _result = ConstantValue.True;
    }

    private void XBOX360_PadTrigger(ref ArgConsumer args)
    {
        XboxTrigger trigger = args.TakeInt() switch
        {
            0 => XboxTrigger.Left,
            1 => XboxTrigger.Right,
            _ => XboxTrigger.Unknown
        };
        _result = ConstantValue.Number(_impl.X360_GetTriggerAxis(trigger));
    }

    private void XBOX360_ExistContent(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.X360_UserDataExists());
    }

    private void XBOX360_StorageSize(ref ArgConsumer args)
    {
        _result = ConstantValue.Number(int.MaxValue);
    }

    private void XBOX360_CurrentStorage(ref ArgConsumer args)
    {
        _result = ConstantValue.Number(0);
    }

    private void XBOX360_UserIndex(ref ArgConsumer args)
    {
        _result = ConstantValue.Number(0);
    }

    private void XBOX360_CheckStorage(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.X360_CheckStorage());
    }

    private void XBOX360_Achieved(ref ArgConsumer args)
    {
        int unk = args.TakeInt();
    }

    private void XBOX360_Presence(ref ArgConsumer args)
    {
        int unk = args.TakeInt();
    }

    private void XBOX360_IsSignin(ref ArgConsumer args)
    {
        _result = ConstantValue.Boolean(_impl.X360_IsSignedIn());
    }

    private void XBOX360_LockVideo(ref ArgConsumer args)
    {
        bool unk = args.TakeBool();
    }

    private void Fail()
    {
        throw new NotImplementedException();
    }

    private void AssertEqual(ref ArgConsumer args)
    {
        _impl.AssertTrue(args.Take().Equals(args.Take()));
    }

    private void Assert(ref ArgConsumer args)
    {
        _impl.AssertTrue(args.TakeBool());
    }

    private void Log(ref ArgConsumer args)
    {
    }

    private ref struct ArgConsumer
    {
        private readonly ReadOnlySpan<ConstantValue> _args;
        private int _pos;

        public ArgConsumer(ReadOnlySpan<ConstantValue> args)
        {
            _args = args;
            _pos = 0;
        }

        private static TimeSpan Time(float ms) => TimeSpan.FromMilliseconds(ms);

        public int Count => _args.Length;

        /// <summary>Number of operands that have not been consumed yet.</summary>
        public int Remaining => _args.Length - _pos;

        public ReadOnlySpan<ConstantValue> AsSpan(int start) => _args.Slice(start);
        public void Skip()
        {
            if (_pos < _args.Length) { _pos++; }
        }

        public void SkipRemaining() => _pos = _args.Length;

        public ConstantValue Take()
        {
            return _pos < _args.Length
                ? UnwrapArrayScalar(_args[_pos++])
                : throw new NsxArgumentException("Argument not provided.");
        }

        public ConstantValue TakeOpt(scoped in ConstantValue defaultValue)
        {
            return _pos < _args.Length
                ? UnwrapArrayScalar(_args[_pos++])
                : defaultValue;
        }

        private static ConstantValue UnwrapArrayScalar(in ConstantValue value)
        {
            return value.Type == BuiltInType.Array &&
                   value.TryGetArrayScalar(out ConstantValue scalar)
                ? scalar
                : value;
        }

        public EntityPath TakeEntityPath()
            => EntityPath.TryParse(TakeString()) ?? throw new NsxArgumentException("Malformed entity path.");

        public EntityAlias TakeEntityAlias()
            => EntityAlias.TryParse(TakeString().TrimStart('@')) ?? throw new NsxArgumentException("Malformed entity alias.");

        public EntityQuery TakeEntityQuery()
            => EntityQuery.TryParse(TakeString()) ?? throw new NsxArgumentException("Malformed entity query.");

        public string TakeString()
        {
            ConstantValue arg = TakeOpt(ConstantValue.EmptyString);
            return arg.IsString ? arg.AsString()! : arg.ConvertToString();
        }

        public uint TakeUInt()
        {
            int value = TakeInt();
            return value < 0 ? 0u : (uint)value;
        }

        public int TakeInt()
        {
            ConstantValue arg = Take();
            return arg.Type switch
            {
                BuiltInType.Numeric => (int)arg.AsNumber()!.Value,
                BuiltInType.Boolean => (int)arg.AsNumber()!.Value,
                // SetPan(..., @-1000, ...): the "@" is a slip in an absolute value.
                BuiltInType.DeltaNumeric => (int)arg.AsDeltaNumber()!.Value,
                BuiltInType.String when TryParseLeadingInt(arg.AsString()!, out int val) => val,
                BuiltInType.Null => 0,
                _ => UnexpectedType<int>(arg.Type)
            };

            // Typing slips such as 20000i.
            static bool TryParseLeadingInt(string text, out int value)
            {
                int end = text.StartsWith('-') ? 1 : 0;
                while (end < text.Length && char.IsAsciiDigit(text[end])) { end++; }
                return int.TryParse(text.AsSpan(0, end), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            }
        }

        public float TakeNumber()
        {
            ConstantValue arg = Take();
            return arg.AsNumber() ?? UnexpectedType<float>(arg.Type);
        }

        public TimeSpan TakeTimeSpan()
        {
            ConstantValue val = TakeOpt(ConstantValue.Number(0));
            float num = val.Type switch
            {
                BuiltInType.Numeric => val.AsNumber()!.Value,
                BuiltInType.String => int.TryParse(val.AsString(), out int parsed)
                    ? parsed
                    : UnexpectedType<int>(val.Type),
                // A wait flag that ended up in the duration slot.
                BuiltInType.Boolean or BuiltInType.Null => 0,
                _ => UnexpectedType<int>(val.Type)
            };
            return Time(num);
        }

        public bool TakeBool()
        {
            ConstantValue arg = TakeOpt(ConstantValue.False);
            return arg.AsBool() ?? UnexpectedType<bool>(arg.Type);
        }

        public NsColor TakeColor()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type switch
            {
                BuiltInType.String => NsColor.TryFromString(val.AsString()!)
                    ?? UnexpectedType<NsColor>(val.Type),
                BuiltInType.Numeric => NsColor.FromRgb((int)val.AsNumber()!.Value),
                BuiltInType.BuiltInConstant => NsColor.TryFromConstant(val.AsBuiltInConstant()!.Value)
                    ?? UnexpectedType<NsColor>(val.Type),
                BuiltInType.Null => NsColor.Unspecified,
                _ => UnexpectedType<NsColor>(val.Type)
            };
        }

        // Constant names that went through a variable or a script function arrive as strings:
        // the compiler leaves function arguments unresolved.
        private static ConstantValue ResolveConstantName(in ConstantValue value)
        {
            if (value.AsString() is not { } name) { return value; }
            if (Compiler.WellKnownSymbols.LookupBuiltInConstant(name) is { } constant)
            {
                return ConstantValue.BuiltInConstant(constant);
            }
            // Relative amounts written as strings: $x = "@+100", or "@" + "@0".
            return name.StartsWith('@')
                && float.TryParse(name.AsSpan().TrimStart('@'), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out float amount)
                ? ConstantValue.Delta(amount)
                : value;
        }

        public NsCoordinate TakeCoordinate() => TakeCoordinate(ConstantValue.Number(0));

        // Scripts contain typos such as "Cnter"; the original engine tolerates them.
        public NsCoordinate TakeCoordinate(in ConstantValue unrecognized)
        {
            ConstantValue val = ResolveConstantName(TakeOpt(ConstantValue.Number(0)));
            if (val.Type is BuiltInType.String or BuiltInType.Null)
            {
                val = val.IsString && float.TryParse(val.AsString(), CultureInfo.InvariantCulture, out float number)
                    ? ConstantValue.Number(number)
                    : unrecognized;
            }
            return NsCoordinate.FromValue(val);
        }

        public NsTextDimension TakeDimension()
        {
            ConstantValue val = ResolveConstantName(TakeOpt(ConstantValue.Number(0)));
            return val.Type switch
            {
                BuiltInType.Numeric
                    => NsTextDimension.WithValue((int)val.AsNumber()!.Value),
                BuiltInType.BuiltInConstant
                    => NsTextDimension.FromConstant(val.AsBuiltInConstant()!.Value),
                _ => UnexpectedType<NsTextDimension>(val.Type)
            };
        }

        public NsEaseFunction TakeEaseFunction()
        {
            ConstantValue val = ResolveConstantName(TakeOpt(ConstantValue.Null));
            return val.Type switch
            {
                BuiltInType.BuiltInConstant
                    => EnumConversions.ToEaseFunction(val.AsBuiltInConstant()!.Value),
                // Null, but also a plain 0: Rotate("@CPCenter",500,@0,@0,@-4,0,true).
                BuiltInType.Null or BuiltInType.Numeric or BuiltInType.Boolean => NsEaseFunction.Linear,
                _ => UnexpectedType<NsEaseFunction>(val.Type)
            };
        }

        /// <summary>
        /// Takes an ease function, or returns Linear (consuming nothing) when the next
        /// operand is not a built-in constant. Scripts frequently pass null, a
        /// misspelled identifier (which becomes a string) or omit the operand.
        /// </summary>
        public NsEaseFunction TakeOptEaseFunction()
        {
            if (_pos >= _args.Length) { return NsEaseFunction.Linear; }
            ConstantValue peek = ResolveConstantName(UnwrapArrayScalar(_args[_pos]));
            if (peek.Type is BuiltInType.Null)
            {
                _pos++;
                return NsEaseFunction.Linear;
            }

            if (peek.Type is not BuiltInType.BuiltInConstant)
            {
                return NsEaseFunction.Linear;
            }

            return TakeEaseFunction();
        }

        public NsAudioKind TakeAudioKind()
        {
            ConstantValue val = ResolveConstantName(TakeOpt(ConstantValue.Null));
            return val.Type == BuiltInType.BuiltInConstant
                ? EnumConversions.ToAudioKind(val.AsBuiltInConstant()!.Value)
                : UnexpectedType<NsAudioKind>(val.Type);
        }

        public NsEntityAction TakeEntityAction()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type switch
            {
                BuiltInType.BuiltInConstant
                    => EnumConversions.ToEntityAction(val.AsBuiltInConstant()!.Value),
                BuiltInType.String
                    => ParseEntityActionString(val.AsString()!),
                _ => NsEntityAction.Other
            };
        }

        private static NsEntityAction ParseEntityActionString(string value)
        {
            if (Compiler.WellKnownSymbols.LookupBuiltInConstant(value.Trim()) is { } constant)
            {
                return EnumConversions.ToEntityAction(constant);
            }
            return NsEntityAction.Other;
        }

        public NsOutlineOffset TakeOutlineOffset()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type switch
            {
                BuiltInType.BuiltInConstant
                    => EnumConversions.ToOutlineOffset(val.AsBuiltInConstant()!.Value),
                // 'null', a numeric weight or a misspelled identifier in this slot all
                // mean "no outline position specified".
                BuiltInType.Null or BuiltInType.Numeric or BuiltInType.String
                    => NsOutlineOffset.Unspecified,
                _ => UnexpectedType<NsOutlineOffset>(val.Type)
            };
        }

        public NsRational TakeRational(float denominator = 1000.0f)
        {
            return new(TakeInt(), denominator);
        }

        /// <summary>
        /// Takes a scale operand. Unlike TakeRational it keeps the '@n' delta flag so
        /// the host can apply the value relative to the entity's current scale.
        /// </summary>
        public NsRational TakeScaleRational(float denominator = 1000.0f)
        {
            ConstantValue val = Take();
            return val.Type switch
            {
                BuiltInType.Numeric => new NsRational(val.AsNumber()!.Value, denominator),
                BuiltInType.DeltaNumeric
                    => new NsRational(val.AsDeltaNumber()!.Value, denominator, isDelta: true),
                BuiltInType.String when float.TryParse(val.AsString(), out float parsed)
                    => new NsRational(parsed, denominator),
                BuiltInType.Null => new NsRational(0, denominator),
                _ => UnexpectedType<NsRational>(val.Type)
            };
        }

        public NsNumeric TakeNumeric()
        {
            ConstantValue val = Take();
            return val.Type switch
            {
                BuiltInType.Numeric => new NsNumeric(val.AsNumber()!.Value, isDelta: false),
                BuiltInType.DeltaNumeric => new NsNumeric(val.AsDeltaNumber()!.Value, isDelta: true),
                BuiltInType.Null => NsNumeric.Zero,
                _ => UnexpectedType<NsNumeric>(val.Type)
            };
        }

        public TimeSpan TakeAnimWaitTimeout(TimeSpan animDuration)
        {
            ConstantValue val = Take();
            return (val.Type, val.AsNumber()) switch
            {
                (BuiltInType.Numeric or BuiltInType.Boolean, { } timeout) =>
                    (int)timeout == 1 ? animDuration : TimeSpan.FromMilliseconds(timeout),
                (BuiltInType.Null, _) => TimeSpan.FromSeconds(0),
                _ => UnexpectedType<TimeSpan>(val.Type)
            };
        }

        /// <summary>
        /// Takes the animation wait timeout only if the next operand is a boolean,
        /// a number or null. Returns false and consumes nothing otherwise, so the
        /// caller can treat the operand as an ease function instead.
        /// </summary>
        public bool TryTakeAnimWaitTimeout(TimeSpan animDuration, out TimeSpan timeout)
        {
            if (_pos >= _args.Length)
            {
                timeout = TimeSpan.Zero;
                return false;
            }

            ConstantValue peek = UnwrapArrayScalar(_args[_pos]);
            if (peek.Type is BuiltInType.BuiltInConstant or BuiltInType.DeltaNumeric
                or BuiltInType.String or BuiltInType.BezierCurve or BuiltInType.Sigil)
            {
                timeout = TimeSpan.Zero;
                return false;
            }

            timeout = TakeAnimWaitTimeout(animDuration);
            return true;
        }

        /// <summary>
        /// Takes the trailing "ease, wait" operand pair. The scripts are inconsistent:
        /// some put the wait flag in the ease slot, some swap the two operands, and
        /// some pass a misspelled identifier which becomes a string. The rule used
        /// here is: the last boolean/number/null operand is the wait flag, and the
        /// last remaining operand that names an ease function is the ease function.
        /// </summary>
        public (NsEaseFunction Ease, TimeSpan Wait) TakeEaseAndWait(TimeSpan animDuration)
        {
            NsEaseFunction ease = NsEaseFunction.Linear;
            TimeSpan wait = TimeSpan.Zero;
            if (Remaining == 0) { return (ease, wait); }

            int end = _args.Length;
            ConstantValue lastOperand = UnwrapArrayScalar(_args[end - 1]);
            bool lastIsWait = lastOperand.Type is BuiltInType.Boolean or BuiltInType.Numeric
                or BuiltInType.Null;
            int easeSearchEnd = lastIsWait ? end - 1 : end;

            for (int i = easeSearchEnd - 1; i >= _pos; i--)
            {
                ConstantValue candidate = ResolveConstantName(UnwrapArrayScalar(_args[i]));
                if (candidate.Type is BuiltInType.BuiltInConstant
                    && IsEaseConstant(candidate.AsBuiltInConstant()!.Value))
                {
                    ease = EnumConversions.ToEaseFunction(candidate.AsBuiltInConstant()!.Value);
                    break;
                }
            }

            if (lastIsWait)
            {
                float value = lastOperand.AsNumber() ?? 0;
                wait = (int)value == 1
                    ? animDuration
                    : TimeSpan.FromMilliseconds(value);
            }

            SkipRemaining();
            return (ease, wait);
        }

        private static bool IsEaseConstant(BuiltInConstant value)
        {
            return value is BuiltInConstant.Axl1 or BuiltInConstant.Axl2 or BuiltInConstant.Axl3
                or BuiltInConstant.Dxl1 or BuiltInConstant.Dxl2 or BuiltInConstant.Dxl3
                or BuiltInConstant.AxlAuto or BuiltInConstant.DxlAuto
                or BuiltInConstant.AxlDxl or BuiltInConstant.DxlAxl;
        }

        /// <summary>Type of the next unconsumed operand, or Null when none is left.</summary>
        public BuiltInType PeekType()
        {
            return _pos < _args.Length
                ? UnwrapArrayScalar(_args[_pos]).Type
                : BuiltInType.Null;
        }

        public BuiltInConstant TakeConstant()
        {
            ConstantValue val = ResolveConstantName(TakeOpt(ConstantValue.Null));
            return val.Type == BuiltInType.BuiltInConstant
                ? val.AsBuiltInConstant()!.Value
                : UnexpectedType<BuiltInConstant>(val.Type);
        }

        /// <summary>
        /// Like TakeConstant but returns null instead of failing when the operand is
        /// missing or not a built-in constant.
        /// </summary>
        public BuiltInConstant? TakeOptConstant()
        {
            if (_pos >= _args.Length) { return null; }
            ConstantValue val = ResolveConstantName(UnwrapArrayScalar(_args[_pos]));
            if (val.Type is BuiltInType.BuiltInConstant)
            {
                _pos++;
                return val.AsBuiltInConstant()!.Value;
            }

            if (val.Type is BuiltInType.Null) { _pos++; }
            return null;
        }

        public CompositeBezier TakeBezierCurve()
        {
            ConstantValue val = TakeOpt(ConstantValue.Null);
            return val.Type == BuiltInType.BezierCurve
                ? val.AsBezierCurve()!.Value
                : UnexpectedType<CompositeBezier>(val.Type);
        }

        public T UnexpectedType<T>(BuiltInType type)
            => throw new NsxArgumentException(
                $"Unexpected argument type {type} for {typeof(T).Name} at operand {_pos}.");

        public NsFocusDirection TakeFocusDirection()
        {
            ConstantValue val = Take();
            return val.Type == BuiltInType.BuiltInConstant
                ? EnumConversions.ToFocusDirection(val.AsBuiltInConstant()!.Value)
                : UnexpectedType<NsFocusDirection>(val.Type);
        }

        public short TakeRef()
        {
            ConstantValue val = Take();
            return val.GetSlotInfo(out short slot)
                ? slot
                : throw new NsxArgumentException("Operand is not a variable reference.");
        }
    }
}
