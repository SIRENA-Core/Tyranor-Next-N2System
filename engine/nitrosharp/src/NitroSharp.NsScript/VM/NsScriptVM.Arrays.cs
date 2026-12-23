using System;
using System.Collections.Generic;
using System.Globalization;
using NitroSharp.NsScript.Syntax;
using NitroSharp.NsScript.Utilities;

namespace NitroSharp.NsScript.VM;

internal sealed class NsContainer
{
    public readonly List<ConstantValue> Items = new();
    public readonly Dictionary<string, int> Keys = new(StringComparer.Ordinal);
}

public sealed partial class NsScriptVM
{
    private readonly Dictionary<int, NsContainer> _containers = new();
    private int _nextContainerHandle = 1;
    private readonly Dictionary<string, ConstantValue> _dynamicVariables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConstantValue> _dynamicFlags = new(StringComparer.Ordinal);

    private static ConstantValue DefaultValue => ConstantValue.Number(0);

    private static bool TryGetStringKey(in ConstantValue index, out string key)
    {
        if (index.Type == BuiltInType.Array &&
            index.TryGetArrayScalar(out ConstantValue scalar))
        {
            return TryGetStringKey(scalar, out key);
        }
        if (index.Type == BuiltInType.String)
        {
            key = index.AsString()!;
            return true;
        }
        if (index.Type == BuiltInType.BuiltInConstant)
        {
            key = index.ConvertToString();
            return true;
        }
        key = string.Empty;
        return false;
    }

    private static ConstantValue? GetChildScalarValue(in ConstantValue existing, in ConstantValue index)
    {
        if (existing.Type == BuiltInType.Array)
        {
            return existing.TryGetArrayScalar(out ConstantValue scalar) ? scalar : null;
        }
        if (existing.Type is BuiltInType.Null or BuiltInType.Uninitialized || existing.IsUnset)
        {
            return TryGetStringKey(index, out string key) ? ConstantValue.String(key) : null;
        }
        if (existing.Type == BuiltInType.Numeric &&
            existing.AsNumber() == 0 &&
            TryGetStringKey(index, out string keyName))
        {
            return ConstantValue.String(keyName);
        }
        return existing;
    }

    private static ConstantValue? GetAssocCellScalarValue(in ConstantValue cell, in ConstantValue? index)
    {
        if (cell.Type == BuiltInType.Array)
        {
            return cell.TryGetArrayScalar(out ConstantValue scalar) ? scalar : null;
        }
        if (cell.Type is BuiltInType.Null or BuiltInType.Uninitialized || cell.IsUnset)
        {
            return index is { } idx && TryGetStringKey(idx, out string key)
                ? ConstantValue.String(key)
                : null;
        }
        if (cell.Type == BuiltInType.Numeric && cell.AsNumber() == 0)
        {
            if (index is { } idx && TryGetStringKey(idx, out string keyName))
            {
                return ConstantValue.String(keyName);
            }
            return index is null ? null : cell;
        }
        return cell;
    }

    /// <summary>
    /// Merges a whole-slot store into the current cell. When a slot already
    /// holds an array container, a scalar store updates the slot scalar and
    /// keeps the container attached (N2 keeps both at once, e.g.
    /// "#CgCount = Count(#Cg)" alongside "#CgCount[$i] = ...").
    /// </summary>
    internal ConstantValue MergeWholeSlotStore(in ConstantValue existing, in ConstantValue value)
    {
        if (existing.Type == BuiltInType.Array &&
            value.Type != BuiltInType.Array &&
            TryGetContainer(existing, out _))
        {
            return existing.WithArrayScalar(value);
        }
        return value;
    }

    private static ConstantValue MakeChildArray(int handle, ConstantValue? scalar)
        => scalar is { } value
            ? ConstantValue.Array(handle, value)
            : ConstantValue.Array(handle);

    internal int AllocateContainer(NsContainer container)
    {
        int handle = _nextContainerHandle++;
        _containers.Add(handle, container);
        return handle;
    }

    internal bool TryGetContainer(in ConstantValue value, out NsContainer container)
    {
        if (value.Type == BuiltInType.Array &&
            _containers.TryGetValue(value.AsArrayHandle(), out NsContainer? found))
        {
            container = found;
            return true;
        }
        container = null!;
        return false;
    }

    private ConstantValue GetIndexValue(NsContainer container, in ConstantValue index, bool create)
    {
        if (TryGetStringKey(index, out string key))
        {
            if (container.Keys.TryGetValue(key, out int mapped))
            {
                return mapped < container.Items.Count ? container.Items[mapped] : DefaultValue;
            }
            if (!create)
            {
                return DefaultValue;
            }
            int newIndex = container.Items.Count;
            container.Keys[key] = newIndex;
            container.Items.Add(DefaultValue);
            return DefaultValue;
        }

        if (TryGetNumericIndex(index, out int intIndex))
        {
            if (intIndex < 0)
            {
                return DefaultValue;
            }
            if (intIndex < container.Items.Count)
            {
                return container.Items[intIndex];
            }
            if (!create)
            {
                return DefaultValue;
            }
            while (container.Items.Count <= intIndex)
            {
                container.Items.Add(DefaultValue);
            }
            return DefaultValue;
        }

        return DefaultValue;
    }

    private static void SetIndexValue(NsContainer container, in ConstantValue index, in ConstantValue value)
    {
        if (TryGetStringKey(index, out string key))
        {
            if (container.Keys.TryGetValue(key, out int mapped))
            {
                EnsureSize(container, mapped);
                container.Items[mapped] = PreserveCellScalarLabel(container.Items[mapped], value, index);
                return;
            }
            int newIndex = container.Items.Count;
            container.Keys[key] = newIndex;
            container.Items.Add(value);
            return;
        }

        if (TryGetNumericIndex(index, out int intIndex) && intIndex >= 0)
        {
            EnsureSize(container, intIndex);
            container.Items[intIndex] = PreserveCellScalarLabel(container.Items[intIndex], value, index);
        }
    }

    private static ConstantValue PreserveCellScalarLabel(
        in ConstantValue existing,
        in ConstantValue value,
        in ConstantValue index)
    {
        if (value.Type == BuiltInType.Array && !value.HasArrayScalar)
        {
            if (GetChildScalarValue(existing, index) is { } scalar)
            {
                return value.WithArrayScalar(scalar);
            }
            return value;
        }

        // A scalar store into an array slot (e.g. "$nums[key] += 5") updates
        // the slot scalar and keeps the container attached, mirroring
        // MergeWholeSlotStore for whole-slot stores.
        if (value.Type != BuiltInType.Array &&
            existing.Type == BuiltInType.Array &&
            existing.HasArrayScalar)
        {
            return existing.WithArrayScalar(value);
        }
        return value;
    }

    private static void EnsureSize(NsContainer container, int index)
    {
        while (container.Items.Count <= index)
        {
            container.Items.Add(DefaultValue);
        }
    }

    private static bool TryGetNumericIndex(in ConstantValue index, out int value)
    {
        if (index.Type == BuiltInType.Array &&
            index.TryGetArrayScalar(out ConstantValue scalarIndex))
        {
            return TryGetNumericIndex(scalarIndex, out value);
        }
        if (index.Type is BuiltInType.Numeric or BuiltInType.Boolean)
        {
            value = (int)(index.AsNumber() ?? 0);
            return true;
        }
        if (index.Type == BuiltInType.String &&
            int.TryParse(index.AsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }
        value = 0;
        return false;
    }

    private ConstantValue ReadPath(ConstantValue root, ReadOnlySpan<ConstantValue> indices)
    {
        ConstantValue current = root;
        for (int i = 0; i < indices.Length; i++)
        {
            if (!TryGetContainer(current, out NsContainer? container))
            {
                return DefaultValue;
            }
            current = GetIndexValue(container, indices[i], create: false);
        }
        return current;
    }

    private void WritePath(ref ConstantValue root, ReadOnlySpan<ConstantValue> indices, in ConstantValue value)
    {
        if (indices.Length == 0)
        {
            root = value;
            return;
        }

        if (!TryGetContainer(root, out NsContainer? container))
        {
            // A scalar root (e.g. "#CgCount = Count(#Cg)" followed later by
            // "#CgCount[$i] = ...") keeps its scalar value; the container is
            // attached to the same slot instead of replacing the scalar.
            container = new NsContainer();
            ConstantValue? rootScalar = root.Type is BuiltInType.Null or BuiltInType.Uninitialized || root.IsUnset
                ? null
                : root;
            root = MakeChildArray(AllocateContainer(container), rootScalar);
        }

        for (int i = 0; i < indices.Length - 1; i++)
        {
            ConstantValue child = GetIndexValue(container, indices[i], create: true);
            if (!TryGetContainer(child, out NsContainer? next))
            {
                next = new NsContainer();
                child = MakeChildArray(
                    AllocateContainer(next),
                    GetChildScalarValue(child, indices[i]));
                SetIndexValue(container, indices[i], child);
            }
            container = next;
        }

        SetIndexValue(container, indices[^1], value);
    }

    private void ApplyAssocToCell(
        ref ConstantValue cell,
        ConstantValue[] keys,
        in ConstantValue? index = null)
    {
        bool existed = TryGetContainer(cell, out NsContainer? container);
        if (!existed)
        {
            container = new NsContainer();
            cell = MakeChildArray(
                AllocateContainer(container),
                GetAssocCellScalarValue(cell, index));
        }

        for (int i = 0; i < keys.Length; i++)
        {
            string key = keys[i].Type == BuiltInType.String
                ? keys[i].AsString()!
                : keys[i].ConvertToString();
            if (i < container!.Items.Count)
            {
                if (!existed)
                {
                    container.Items[i] = keys[i];
                }
            }
            else
            {
                container.Items.Add(keys[i]);
            }
            container.Keys[key] = i;
        }
    }

    private void ApplyAssocAtPath(
        ref ConstantValue root,
        ReadOnlySpan<ConstantValue> indices,
        ConstantValue[] keys)
    {
        if (indices.Length == 0)
        {
            ApplyAssocToCell(ref root, keys);
            return;
        }

        if (!TryGetContainer(root, out NsContainer? container))
        {
            // A scalar root (e.g. "#CgCount = Count(#Cg)" followed later by
            // "#CgCount[$i] = ...") keeps its scalar value; the container is
            // attached to the same slot instead of replacing the scalar.
            container = new NsContainer();
            ConstantValue? rootScalar = root.Type is BuiltInType.Null or BuiltInType.Uninitialized || root.IsUnset
                ? null
                : root;
            root = MakeChildArray(AllocateContainer(container), rootScalar);
        }

        for (int i = 0; i < indices.Length - 1; i++)
        {
            ConstantValue child = GetIndexValue(container, indices[i], create: true);
            if (!TryGetContainer(child, out NsContainer? next))
            {
                next = new NsContainer();
                child = MakeChildArray(
                    AllocateContainer(next),
                    GetChildScalarValue(child, indices[i]));
                SetIndexValue(container, indices[i], child);
            }
            container = next;
        }

        ConstantValue leaf = GetIndexValue(container, indices[^1], create: true);
        ApplyAssocToCell(ref leaf, keys, indices[^1]);
        SetIndexValue(container, indices[^1], leaf);
    }

    private static ConstantValue[] PopValues(ref ValueStack<ConstantValue> stack, int count)
    {
        if (count <= 0)
        {
            return [];
        }
        ConstantValue[] values = stack.AsSpan(stack.Count - count, count).ToArray();
        stack.Pop(count);
        return values;
    }

    internal void ExecuteMakeArray(ref ValueStack<ConstantValue> stack, int count)
    {
        ConstantValue[] values = PopValues(ref stack, count);
        var container = new NsContainer();
        container.Items.AddRange(values);
        stack.Push(ConstantValue.Array(AllocateContainer(container)));
    }

    internal void ExecuteLoadIndexed(ref ValueStack<ConstantValue> stack, bool isFlag, ushort token, int count)
    {
        ConstantValue[] indices = PopValues(ref stack, count);
        ConstantValue root = isFlag ? GetFlag(token) : GetVariable(token);
        stack.Push(ReadPath(root, indices));
    }

    internal void ExecuteStoreIndexed(ref ValueStack<ConstantValue> stack, bool isFlag, ushort token, int count)
    {
        ConstantValue[] indices = PopValues(ref stack, count);
        ConstantValue value = stack.Pop();
        if (isFlag)
        {
            ref ConstantValue cell = ref GetFlag(token);
            WritePath(ref cell, indices, value);
        }
        else
        {
            ref ConstantValue cell = ref GetVariable(token);
            WritePath(ref cell, indices, value);
        }
    }

    internal void ExecuteAssoc(ref ValueStack<ConstantValue> stack, bool isFlag, ushort token, int keyCount)
    {
        ConstantValue[] keys = PopValues(ref stack, keyCount);
        if (isFlag)
        {
            ref ConstantValue cell = ref GetFlag(token);
            ApplyAssocToCell(ref cell, keys);
        }
        else
        {
            ref ConstantValue cell = ref GetVariable(token);
            ApplyAssocToCell(ref cell, keys);
        }
    }

    internal void ExecuteAssocIndexed(
        ref ValueStack<ConstantValue> stack,
        bool isFlag,
        ushort token,
        int indexCount,
        int keyCount)
    {
        ConstantValue[] keys = PopValues(ref stack, keyCount);
        ConstantValue[] indices = PopValues(ref stack, indexCount);
        if (isFlag)
        {
            ref ConstantValue cell = ref GetFlag(token);
            ApplyAssocAtPath(ref cell, indices, keys);
        }
        else
        {
            ref ConstantValue cell = ref GetVariable(token);
            ApplyAssocAtPath(ref cell, indices, keys);
        }
    }

    internal ConstantValue ExecuteCount(in ConstantValue value)
    {
        return TryGetContainer(value, out NsContainer? container)
            ? ConstantValue.Number(container.Items.Count)
            : ConstantValue.Number(0);
    }

    private ConstantValue GetNamedCell(bool isFlag, string name)
    {
        if (isFlag)
        {
            if (GlobalsLookup.Flags.TryGetValue(name, out int index))
            {
                return GetFlag(index);
            }
            return _dynamicFlags.TryGetValue(name, out ConstantValue value) ? value : DefaultValue;
        }

        if (GlobalsLookup.Variables.TryGetValue(name, out int varIndex))
        {
            return GetVariable(varIndex);
        }
        return _dynamicVariables.TryGetValue(name, out ConstantValue varValue) ? varValue : DefaultValue;
    }

    private void SetNamedCell(bool isFlag, string name, in ConstantValue value)
    {
        if (isFlag)
        {
            if (GlobalsLookup.Flags.TryGetValue(name, out int index))
            {
                _flags[index] = value;
            }
            else
            {
                _dynamicFlags[name] = value;
            }
            return;
        }

        if (GlobalsLookup.Variables.TryGetValue(name, out int varIndex))
        {
            _variables[varIndex] = value;
        }
        else
        {
            _dynamicVariables[name] = value;
        }
    }

    private static void ParseVariablePath(
        string rawName,
        out string baseName,
        out ConstantValue[] indices)
    {
        var parsed = new List<ConstantValue>();
        string name = rawName;
        while (name.Length > 0 && name[^1] == ']')
        {
            int open = name.LastIndexOf('[');
            if (open < 0)
            {
                break;
            }
            string inner = name[(open + 1)..^1];
            if (inner.Length >= 2 && inner[0] == '"' && inner[^1] == '"')
            {
                inner = inner[1..^1];
            }
            parsed.Add(int.TryParse(inner, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                ? ConstantValue.Number(n)
                : ConstantValue.String(inner));
            name = name[..open];
        }
        parsed.Reverse();
        baseName = name;
        indices = parsed.ToArray();
    }

    public ConstantValue ExecuteVariableValue(ReadOnlySpan<ConstantValue> args)
    {
        if (args.Length < 2)
        {
            return ConstantValue.Null;
        }

        bool isFlag = args[0].AsSigil() == SigilKind.Hash;
        string rawName = args[1].Type == BuiltInType.String
            ? args[1].AsString()!
            : args[1].ConvertToString();
        ParseVariablePath(rawName, out string baseName, out ConstantValue[] indices);

        if (args.Length >= 3)
        {
            if (indices.Length == 0)
            {
                SetNamedCell(isFlag, baseName, args[2]);
            }
            else
            {
                ConstantValue root = GetNamedCell(isFlag, baseName);
                WritePath(ref root, indices, args[2]);
                SetNamedCell(isFlag, baseName, root);
            }
            return args[2];
        }

        ConstantValue cell = GetNamedCell(isFlag, baseName);
        return indices.Length == 0 ? cell : ReadPath(cell, indices);
    }
}
