using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using MessagePack;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.Syntax;
using NitroSharp.NsScript.Utilities;

namespace NitroSharp.NsScript.VM;

public static class Crc32
{
    private static readonly uint[] s_table = CreateTable();

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) { c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; }
            table[i] = c;
        }
        return table;
    }

    public static uint Compute(ReadOnlySpan<byte> data, uint seed = 0)
    {
        uint c = ~seed;
        foreach (byte b in data) { c = s_table[(byte)(c ^ b)] ^ (c >> 8); }
        return ~c;
    }
}

/// <summary>Variables or flags decoded from a save, not yet applied to the VM.</summary>
public sealed class VmGlobals
{
    private readonly NsScriptVM _vm;
    private readonly bool _flags;
    private readonly List<(string, ConstantValue)> _values;

    internal VmGlobals(NsScriptVM vm, bool flags, List<(string, ConstantValue)> values)
        => (_vm, _flags, _values) = (vm, flags, values);

    public void Apply() => _vm.ApplyGlobals(_flags, _values);
}

public sealed partial class NsScriptVM
{
    /// <summary>
    /// ClearScore: forgets the "$" variables of the scripts (or their "#" flags). The engine's own
    /// "SYSTEM_" ones stay.
    /// </summary>
    public void ClearVariables(bool flags)
    {
        ConstantValue[] table = flags ? _flags : _variables;
        foreach ((string name, int index) in flags ? GlobalsLookup.Flags : GlobalsLookup.Variables)
        {
            if (!IsSystemName(name)) { table[index] = default; }
        }
        Dictionary<string, ConstantValue> dynamic = flags ? _dynamicFlags : _dynamicVariables;
        foreach (string name in dynamic.Keys.Where(static x => !IsSystemName(x)).ToArray()) { dynamic.Remove(name); }

        static bool IsSystemName(string name) => name.StartsWith("SYSTEM_", StringComparison.Ordinal);
    }

    /// <summary>Snapshot of the scalar variables whose names start with <paramref name="prefix"/>.</summary>
    public Dictionary<string, ConstantValue> CaptureVariables(string prefix)
    {
        var result = new Dictionary<string, ConstantValue>(StringComparer.Ordinal);
        foreach ((string name, int index) in GlobalsLookup.Variables)
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal) && _variables[index].Type != BuiltInType.Uninitialized
                && !_variables[index].IsUnset)
            {
                result[name] = _variables[index];
            }
        }
        return result;
    }

    internal List<(string, ConstantValue)> EnumerateGlobals(
        bool flags, string? overridePrefix, IReadOnlyDictionary<string, ConstantValue>? overrides)
    {
        ConstantValue[] table = flags ? _flags : _variables;
        var lookup = flags ? GlobalsLookup.Flags : GlobalsLookup.Variables;
        var result = new List<(string, ConstantValue)>();
        foreach ((string name, int index) in lookup)
        {
            ConstantValue value = table[index];
            if (overridePrefix is not null && overrides is not null
                && name.StartsWith(overridePrefix, StringComparison.Ordinal))
            {
                if (!overrides.TryGetValue(name, out value)) { continue; }
            }
            if (value.Type != BuiltInType.Uninitialized && !value.IsUnset) { result.Add((name, value)); }
        }
        foreach ((string name, ConstantValue value) in flags ? _dynamicFlags : _dynamicVariables)
        {
            result.Add((name, value));
        }
        return result;
    }

    internal string VariableName(int index)
    {
        foreach ((string name, int i) in GlobalsLookup.Variables)
        {
            if (i == index) { return name; }
        }
        return string.Empty;
    }

    internal void ApplyGlobals(bool flags, List<(string, ConstantValue)> values)
    {
        ConstantValue[] table = flags ? _flags : _variables;
        Array.Clear(table);
        (flags ? _dynamicFlags : _dynamicVariables).Clear();
        foreach ((string name, ConstantValue value) in values)
        {
            SetNamedCell(flags, name, value);
        }
    }
}

/// <summary>
/// Binary encoding of VM values. One instance must be used for a whole snapshot so that
/// containers shared between values keep being shared after loading.
/// </summary>
public sealed class VmStateWriter
{
    private const int MaxDepth = 64;
    private readonly NsScriptVM _vm;
    private readonly BinaryWriter _writer;
    private readonly Dictionary<int, int> _containerIds = new();

    public VmStateWriter(NsScriptVM vm, BinaryWriter writer) => (_vm, _writer) = (vm, writer);

    /// <param name="overridePrefix">Variables with this prefix are taken from <paramref name="overrides"/>.</param>
    public void WriteGlobals(
        bool flags,
        string? overridePrefix = null,
        IReadOnlyDictionary<string, ConstantValue>? overrides = null)
    {
        List<(string, ConstantValue)> values = _vm.EnumerateGlobals(flags, overridePrefix, overrides);
        _writer.Write(values.Count);
        foreach ((string name, ConstantValue value) in values)
        {
            _writer.Write(name);
            WriteValue(value, 0);
        }
    }

    public void WriteDialogueBlock(in DialogueBlockRef block)
    {
        _writer.Write(block.Module.Name);
        _writer.Write(block.Module.LayoutHash);
        _writer.Write(block.SubroutineIndex);
        _writer.Write(block.BlockIndex);
    }

    public void WriteThread(in NsScriptThreadState thread)
    {
        NsScriptThreadState state = thread;
        int depth = state.CallFrameStack.Count;
        _writer.Write(depth);
        for (int i = 0; i < depth; i++)
        {
            ref CallFrame frame = ref state.CallFrameStack[i];
            _writer.Write(frame.Module.Name);
            _writer.Write(frame.Module.LayoutHash);
            _writer.Write(frame.SubroutineIndex);
            _writer.Write(frame.ProgramCounter);
        }
        ReadOnlySpan<ConstantValue> eval = state.EvalStack.Count > 0 ? state.EvalStack.AsSpan() : default;
        _writer.Write(eval.Length);
        foreach (ConstantValue value in eval)
        {
            WriteValue(value, 0);
            // Slot numbers differ between runs; a pending reference is stored by name.
            _writer.Write(value.GetSlotInfo(out short slot) ? _vm.VariableName(slot) : string.Empty);
        }
        _writer.Write(state.Yielded);
        _writer.Write(state.SelectResult);
    }

    private void WriteValue(in ConstantValue value, int depth)
    {
        if (depth > MaxDepth) { throw new InvalidDataException("Array nesting is too deep."); }
        _writer.Write((byte)value.Type);
        switch (value.Type)
        {
            case BuiltInType.Numeric:
                _writer.Write(value.AsNumber()!.Value);
                break;
            case BuiltInType.DeltaNumeric:
                _writer.Write(value.AsDeltaNumber()!.Value);
                break;
            case BuiltInType.Boolean:
                _writer.Write(value.AsBool()!.Value);
                break;
            case BuiltInType.BuiltInConstant:
                _writer.Write((int)value.AsBuiltInConstant()!.Value);
                break;
            case BuiltInType.Sigil:
                _writer.Write((int)value.AsSigil()!.Value);
                break;
            case BuiltInType.String:
                _writer.Write(value.AsString()!);
                break;
            case BuiltInType.BezierCurve:
                var buffer = new ArrayBufferWriter<byte>();
                var packer = new MessagePackWriter(buffer);
                value.Serialize(ref packer);
                packer.Flush();
                _writer.Write(buffer.WrittenCount);
                _writer.Write(buffer.WrittenSpan);
                break;
            case BuiltInType.Array:
                WriteArray(value, depth);
                break;
        }
    }

    private void WriteArray(in ConstantValue value, int depth)
    {
        bool hasScalar = value.TryGetArrayScalar(out ConstantValue scalar);
        _writer.Write(hasScalar);
        if (hasScalar) { WriteValue(scalar, depth + 1); }

        int handle = value.AsArrayHandle();
        if (!_vm.TryGetContainer(value, out NsContainer container))
        {
            _writer.Write(-1);
            return;
        }
        if (_containerIds.TryGetValue(handle, out int id))
        {
            _writer.Write(id);
            return;
        }
        id = _containerIds.Count;
        _containerIds.Add(handle, id);
        _writer.Write(id);
        _writer.Write(container.Items.Count);
        foreach (ConstantValue item in container.Items) { WriteValue(item, depth + 1); }
        _writer.Write(container.Keys.Count);
        foreach ((string key, int index) in container.Keys)
        {
            _writer.Write(key);
            _writer.Write(index);
        }
    }
}

/// <summary>Counterpart of <see cref="VmStateWriter"/>. Throws <see cref="InvalidDataException"/> on bad input.</summary>
public sealed class VmStateReader
{
    private const int MaxDepth = 64;
    private readonly NsScriptVM _vm;
    private readonly BinaryReader _reader;
    private readonly List<int> _containers = new();

    public VmStateReader(NsScriptVM vm, BinaryReader reader) => (_vm, _reader) = (vm, reader);

    public VmGlobals ReadGlobals(bool flags)
    {
        int count = ReadCount();
        var values = new List<(string, ConstantValue)>(count);
        for (int i = 0; i < count; i++)
        {
            string name = _reader.ReadString();
            values.Add((name, ReadValue(0)));
        }
        return new VmGlobals(_vm, flags, values);
    }

    public DialogueBlockRef ReadDialogueBlock()
    {
        (NsxModule module, ushort subroutine) = ReadSubroutine();
        int block = _reader.ReadInt32();
        ImmutableArray<CompiledDialogueBlock> blocks = module.GetSubroutine(subroutine).DialogueBlocks;
        return (uint)block < (uint)blocks.Length
            ? new DialogueBlockRef(module, subroutine, block, blocks[block])
            : throw new InvalidDataException("Dialogue block is out of range.");
    }

    private (NsxModule Module, ushort Subroutine) ReadSubroutine()
    {
        string moduleName = _reader.ReadString();
        uint fingerprint = _reader.ReadUInt32();
        ushort subroutine = _reader.ReadUInt16();
        if (moduleName.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(moduleName))
        {
            throw new InvalidDataException($"Bad module name '{moduleName}'.");
        }
        NsxModule module = _vm.GetModule(moduleName);
        return module.LayoutHash == fingerprint
            ? (module, subroutine)
            : throw new InvalidDataException($"Script '{moduleName}' has changed since the game was saved.");
    }

    public NsScriptThreadState ReadThread()
    {
        int depth = ReadCount();
        var state = new NsScriptThreadState
        {
            CallFrameStack = new ValueStack<CallFrame>(Math.Max(depth, 4)),
            EvalStack = new ValueStack<ConstantValue>(4)
        };
        for (int i = 0; i < depth; i++)
        {
            (NsxModule module, ushort subroutine) = ReadSubroutine();
            int pc = _reader.ReadInt32();
            if ((uint)pc >= (uint)module.Code.Length)
            {
                throw new InvalidDataException("Program counter is out of range.");
            }
            state.CallFrameStack.Push(new CallFrame(module, subroutine, pc));
        }
        int evalCount = ReadCount();
        for (int i = 0; i < evalCount; i++)
        {
            ConstantValue value = ReadValue(0);
            string name = _reader.ReadString();
            state.EvalStack.Push(name.Length > 0 && _vm.GlobalsLookup.Variables.TryGetValue(name, out int index)
                ? value.WithSlot((short)index)
                : value);
        }
        state.Yielded = _reader.ReadBoolean();
        state.SelectResult = _reader.ReadBoolean();
        return state;
    }

    // Every counted element takes at least one byte, which bounds hostile lengths.
    private int ReadCount()
    {
        int count = _reader.ReadInt32();
        if (count < 0 || count > _reader.BaseStream.Length - _reader.BaseStream.Position)
        {
            throw new InvalidDataException("Bad element count.");
        }
        return count;
    }

    private ConstantValue ReadValue(int depth)
    {
        if (depth > MaxDepth) { throw new InvalidDataException("Array nesting is too deep."); }
        var type = (BuiltInType)_reader.ReadByte();
        return type switch
        {
            BuiltInType.Uninitialized => default,
            BuiltInType.Null => ConstantValue.Null,
            BuiltInType.Numeric => ConstantValue.Number(_reader.ReadSingle()),
            BuiltInType.DeltaNumeric => ConstantValue.Delta(_reader.ReadSingle()),
            BuiltInType.Boolean => ConstantValue.Boolean(_reader.ReadBoolean()),
            BuiltInType.BuiltInConstant => ConstantValue.BuiltInConstant((BuiltInConstant)_reader.ReadInt32()),
            BuiltInType.Sigil => ConstantValue.Sigil((SigilKind)_reader.ReadInt32()),
            BuiltInType.String => ConstantValue.String(_reader.ReadString()),
            BuiltInType.BezierCurve => ReadBezier(),
            BuiltInType.Array => ReadArray(depth),
            _ => throw new InvalidDataException($"Unknown value type {(byte)type}.")
        };
    }

    private ConstantValue ReadBezier()
    {
        byte[] bytes = _reader.ReadBytes(ReadCount());
        var packer = new MessagePackReader(bytes);
        return new ConstantValue(ref packer);
    }

    private ConstantValue ReadArray(int depth)
    {
        ConstantValue? scalar = _reader.ReadBoolean() ? ReadValue(depth + 1) : null;
        int id = _reader.ReadInt32();
        int handle = 0;
        if (id == _containers.Count)
        {
            var container = new NsContainer();
            handle = _vm.AllocateContainer(container);
            _containers.Add(handle);
            int items = ReadCount();
            for (int i = 0; i < items; i++) { container.Items.Add(ReadValue(depth + 1)); }
            int keys = ReadCount();
            for (int i = 0; i < keys; i++)
            {
                string key = _reader.ReadString();
                container.Keys[key] = _reader.ReadInt32();
            }
        }
        else if (id >= 0 && id < _containers.Count)
        {
            handle = _containers[id];
        }
        else if (id != -1)
        {
            throw new InvalidDataException("Bad array reference.");
        }
        return scalar is { } s ? ConstantValue.Array(handle, s) : ConstantValue.Array(handle);
    }
}
