using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Saving;
using NitroSharp.Text;
using Veldrid;

// Accessors the snapshot needs, kept out of the entity sources.

namespace NitroSharp
{
    internal abstract partial class Entity
    {
        internal void SaveFlags(BinaryWriter writer)
        {
            // An entity spawned this frame has not received its initial state yet.
            bool enabled = _hasExplicitEnabledState ? IsEnabled : EnabledOnSpawn;
            int bits = (enabled ? 1 : 0) | (_hasExplicitEnabledState ? 2 : 0) | (EnabledOnSpawn ? 4 : 0)
                | (IsLocked ? 8 : 0) | (IsHideable ? 16 : 0) | (IsClickable ? 32 : 0) | (IsPassive ? 64 : 0)
                | (DestroyWhenIdle ? 128 : 0);
            writer.Write((byte)bits);
        }

        internal void LoadFlags(BinaryReader reader)
        {
            int bits = reader.ReadByte();
            IsEnabled = (bits & 1) != 0;
            _hasExplicitEnabledState = (bits & 2) != 0;
            EnabledOnSpawn = (bits & 4) != 0;
            IsLocked = (bits & 8) != 0;
            IsHideable = (bits & 16) != 0;
            IsClickable = (bits & 32) != 0;
            IsPassive = (bits & 64) != 0;
            DestroyWhenIdle = (bits & 128) != 0;
        }
    }

    internal sealed partial class Thread
    {
        /// <summary>Launched by a shortcut (system menu). Its subtree is never saved.</summary>
        public bool IsSystem { get; init; }

        public bool IsActiveSystemThread => IsSystem && _isRunning && !_vmState.IsFinished;

        internal void SaveState(BinaryWriter writer, VmStateWriter vm, TimeSpan now)
        {
            writer.Write(_isRunning);
            writer.Write(_isPaused);
            writer.Write(_waitOperation is not null);
            if (_waitOperation is { } wait)
            {
                writer.Write((byte)wait.Condition);
                writer.Write(wait.EntityQuery?.ToString() ?? string.Empty);
                writer.Write(wait.Deadline is not null);
                if (wait.Deadline is { } deadline) { writer.Write((deadline - now).Ticks); }
            }
            vm.WriteThread(_vmState);
        }

        internal static Thread LoadState(
            EntityName name, Entity parent, bool isMain, BinaryReader reader, VmStateReader vm, TimeSpan now)
        {
            bool running = reader.ReadBoolean();
            bool paused = reader.ReadBoolean();
            WaitOperation? wait = null;
            if (reader.ReadBoolean())
            {
                var condition = (WaitCondition)reader.ReadByte();
                EntityQuery? query = NsScript.EntityQuery.TryParse(reader.ReadString());
                TimeSpan? deadline = reader.ReadBoolean() ? now + TimeSpan.FromTicks(reader.ReadInt64()) : null;
                wait = new WaitOperation(condition, query, deadline);
            }
            return new Thread(name, parent, vm.ReadThread(), isMain)
            {
                _isRunning = running,
                _isPaused = paused,
                _waitOperation = wait
            };
        }
    }

    internal sealed partial class Choice
    {
        internal void SaveState(BinaryWriter writer)
        {
            writer.Write(_initialized);
            writer.Write(IsHighlighted);
            writer.Write(IsPressed);
        }

        // The parts are ordinary children and come back with the tree.
        internal void LoadState(BinaryReader reader)
        {
            _initialized = reader.ReadBoolean();
            IsHighlighted = reader.ReadBoolean();
            IsPressed = reader.ReadBoolean();
        }
    }

    internal sealed partial class ChoiceController
    {
        internal IEnumerable<KeyValuePair<(Choice Source, NsFocusDirection Direction), Choice>> NextFocus => _nextFocus;

        internal void AddNextFocus(Choice source, NsFocusDirection direction, Choice target)
            => _nextFocus[(source, direction)] = target;
    }

    internal sealed partial class AliasMap
    {
        internal IEnumerable<KeyValuePair<EntityAlias, Entity>> Entries => _aliases;
    }

    internal sealed partial class World
    {
        public bool HasActiveSystemThread
        {
            get
            {
                foreach (Entity entity in MainProcess.GetDescendants())
                {
                    if (entity is Thread { IsActiveSystemThread: true }) { return true; }
                }
                return false;
            }
        }

        /// <summary>Replaces the whole world with an already built tree.</summary>
        internal void Reset(Process process)
        {
            foreach (Entity entity in _deletedEntities) { CommitDestroyEntity(entity); }
            foreach (Process old in _processes.ToArray()) { CommitDestroyEntity(old); }
            _processes.Clear();
            _newEntities.Clear();
            _deletedEntities.Clear();

            _processes.Add(process);
            MainProcess = CurrentProcess = process;
            process.World = this;
            foreach (Entity entity in process.GetDescendants()) { entity.World = this; }
            StartupThread = process.MainThread;
        }
    }

    internal abstract partial class Animation
    {
        internal void SaveProgress(BinaryWriter writer)
        {
            writer.Write((int)EaseFunction);
            writer.Write(_elapsed);
            writer.Write(_initialized);
        }

        internal void LoadProgress(float elapsed, bool initialized)
            => (_elapsed, _initialized) = (elapsed, initialized);
    }

    internal abstract partial class AnimationWithDuration
    {
        internal TimeSpan Duration => _duration;
    }

    internal sealed partial class OpacityAnimation
    {
        internal (float, float) Range => (_startOpacity, _endOpacity);
    }

    internal abstract partial class Vector3Animation<TEntity>
    {
        internal (Vector3, Vector3) Range => (_startValue, _endValue);
    }
}

namespace NitroSharp.Graphics
{
    internal abstract partial class RenderItem
    {
        internal int Sequence => _key.Id;

        /// <summary>Gives the item a fresh place in the creation order (ties of equal priority).</summary>
        internal void Resequence() => _key = new RenderItemKey(Priority, s_lastId++);

        internal void SaveAnimations(BinaryWriter writer)
        {
            writer.Write(_fadeAnimation is not null);
            if (_fadeAnimation is { } fade)
            {
                (float start, float end) = fade.Range;
                writer.Write(start);
                writer.Write(end);
                Save(writer, fade);
            }
            Save3(writer, _moveAnimation);
            Save3(writer, _scaleAnimation);
            Save3(writer, _rotateAnimation);

            static void Save(BinaryWriter writer, AnimationWithDuration animation)
            {
                writer.Write(animation.Duration.Ticks);
                animation.SaveProgress(writer);
            }

            static void Save3<T>(BinaryWriter writer, Vector3Animation<T>? animation) where T : Entity
            {
                writer.Write(animation is not null);
                if (animation is null) { return; }
                (Vector3 start, Vector3 end) = animation.Range;
                writer.Write(start);
                writer.Write(end);
                Save(writer, animation);
            }
        }

        internal void LoadAnimations(BinaryReader reader)
        {
            if (reader.ReadBoolean())
            {
                float start = reader.ReadSingle(), end = reader.ReadSingle();
                (TimeSpan duration, NsEaseFunction ease, float elapsed, bool initialized) = Timing(reader);
                _fadeAnimation = new OpacityAnimation(this, start, end, duration, ease);
                _fadeAnimation.LoadProgress(elapsed, initialized);
            }
            _moveAnimation = Load3(reader, (a, b, d, e) => new MoveAnimation(this, a, b, d, e));
            _scaleAnimation = Load3(reader, (a, b, d, e) => new ScaleAnimation(this, a, b, d, e));
            _rotateAnimation = Load3(reader, (a, b, d, e) => new RotationAnimation(this, a, b, d, e));

            static (TimeSpan, NsEaseFunction, float, bool) Timing(BinaryReader reader)
            {
                var duration = TimeSpan.FromTicks(reader.ReadInt64());
                return (duration, (NsEaseFunction)reader.ReadInt32(), reader.ReadSingle(), reader.ReadBoolean());
            }

            static T? Load3<T>(BinaryReader reader, Func<Vector3, Vector3, TimeSpan, NsEaseFunction, T> create)
                where T : Animation
            {
                if (!reader.ReadBoolean()) { return null; }
                Vector3 start = reader.ReadVector3(), end = reader.ReadVector3();
                (TimeSpan duration, NsEaseFunction ease, float elapsed, bool initialized) = Timing(reader);
                T animation = create(start, end, duration, ease);
                animation.LoadProgress(elapsed, initialized);
                return animation;
            }
        }
    }

    internal sealed partial class TextBlock
    {
        internal (string Markup, FontSettings Font, uint? MaxWidth, uint? MaxHeight) Content
            => (_markup, _fontSettings, _maxWidth, _maxHeight);
    }

    internal readonly partial struct SpriteTexture
    {
        internal string? AssetPath => _assetRef?.Path;
    }
}

namespace NitroSharp.Input
{
    internal sealed partial class InputContext
    {
        /// <summary>Drops triggers latched while the game was not listening.</summary>
        internal void ClearTriggers()
        {
            Array.Clear(_actionTriggered);
            _confirmTriggered = false;
            _pendingShortcut = null;
            ClearScriptVariables();
        }
    }
}

namespace NitroSharp.Saving
{
    internal static class BinaryExtensions
    {
        public static void Write(this BinaryWriter writer, in Vector3 v)
        {
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
        }

        public static Vector3 ReadVector3(this BinaryReader reader)
            => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        public static void Write(this BinaryWriter writer, in Vector4 v)
        {
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
            writer.Write(v.W);
        }

        public static Vector4 ReadVector4(this BinaryReader reader)
            => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        public static int ReadCount(this BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > reader.BaseStream.Length - reader.BaseStream.Position)
            {
                throw new InvalidDataException("Bad element count.");
            }
            return count;
        }

        public static byte[] ReadBlob(this BinaryReader reader) => reader.ReadBytes(reader.ReadCount());

        public static void WriteBlob(this BinaryWriter writer, ReadOnlySpan<byte> blob)
        {
            writer.Write(blob.Length);
            writer.Write(blob);
        }
    }
}
