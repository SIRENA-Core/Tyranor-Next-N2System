using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Runtime.InteropServices;
using MessagePack;
using NitroSharp.NsScript.Syntax;
using NitroSharp.NsScript.Primitives;

namespace NitroSharp.NsScript
{
    public enum BuiltInType : byte
    {
        Uninitialized = 0,

        Null,
        Numeric,
        DeltaNumeric,
        Boolean,
        String,
        BuiltInConstant,
        BezierCurve,
        Array,
        Sigil
    }

    [StructLayout(LayoutKind.Explicit)]
    public readonly struct ConstantValue : IEquatable<ConstantValue>
    {
        private const short UnspecifiedSlot = -1;

        [FieldOffset(0)]
        private readonly string? _stringValue;

        [FieldOffset(0)]
        private readonly CompositeBezier _bezierCurve;

        [FieldOffset(8)]
        private readonly int _numericValue;

        [FieldOffset(12)]
        public readonly BuiltInType Type;

        [FieldOffset(13)]
        private readonly BuiltInType _arrayScalarType;

        [FieldOffset(14)]
        private readonly short _slot;

        private float FloatValue
        {
            get
            {
                int val = _numericValue;
                return Unsafe.As<int, float>(ref val);
            }
        }

        public static ConstantValue Null => new(BuiltInType.Null);
        /// <summary>
        /// A variable no script has assigned: zero in arithmetic and comparisons, but
        /// nothing when joined to a string (paths are built from optional parts).
        /// </summary>
        public static ConstantValue Unset => new(0, BuiltInType.Numeric, BuiltInType.Null);
        public bool IsUnset => Type == BuiltInType.Numeric && _arrayScalarType == BuiltInType.Null;
        public static ConstantValue True => new(true);
        public static ConstantValue False => new(false);
        public static ConstantValue EmptyString => new(string.Empty);

        public static ConstantValue Number(float value) => new(value, false);
        public static ConstantValue Delta(float delta) => new(delta, true);
        public static ConstantValue String(string value) => new(value);
        public static ConstantValue Boolean(bool value) => value ? True : False;
        public static ConstantValue BezierCurve(CompositeBezier bezierCurve) => new(bezierCurve);
        public static ConstantValue BuiltInConstant(BuiltInConstant value) => new(value);
        public static ConstantValue Array(int handle) => new(handle, BuiltInType.Array);
        public static ConstantValue Array(int handle, in ConstantValue scalar)
            => new(handle, BuiltInType.Array, scalar);
        public static ConstantValue Sigil(SigilKind sigil) => new((int)sigil, BuiltInType.Sigil);

        public ConstantValue WithSlot(short slot) => new(this, slot);

        public ConstantValue(ref MessagePackReader reader) : this()
        {
            reader.ReadArrayHeader();
            Type = (BuiltInType)reader.ReadInt32();
            switch (Type)
            {
                case BuiltInType.Numeric:
                case BuiltInType.DeltaNumeric:
                case BuiltInType.Boolean:
                case BuiltInType.BuiltInConstant:
                case BuiltInType.Array:
                case BuiltInType.Sigil:
                    _numericValue = reader.ReadInt32();
                    break;
                case BuiltInType.String:
                    _stringValue = reader.ReadString();
                    break;
                case BuiltInType.BezierCurve:
                    _bezierCurve = new CompositeBezier(ref reader);
                    break;
            }
        }

        public void Serialize(ref MessagePackWriter writer)
        {
            BuiltInType type = IsUnset ? BuiltInType.Uninitialized : Type;
            int size = type is BuiltInType.Null or BuiltInType.Uninitialized ? 1 : 2;
            writer.WriteArrayHeader(size);
            writer.Write((int)type);
            switch (type)
            {
                case BuiltInType.Numeric:
                case BuiltInType.DeltaNumeric:
                case BuiltInType.Boolean:
                case BuiltInType.BuiltInConstant:
                case BuiltInType.Array:
                case BuiltInType.Sigil:
                    writer.Write(_numericValue);
                    break;
                case BuiltInType.String:
                    writer.Write(_stringValue);
                    break;
                case BuiltInType.BezierCurve:
                    _bezierCurve.Serialize(ref writer);
                    break;
            }
        }

        private ConstantValue(in ConstantValue value, short slot)
        {
            this = value;
            _slot = slot;
        }

        private ConstantValue(CompositeBezier bezierCurve) : this()
        {
            Type = BuiltInType.BezierCurve;
            _bezierCurve = bezierCurve;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(BuiltInType type) : this()
        {
            Debug.Assert(type == BuiltInType.Null);
            _numericValue = 0;
            _stringValue = null;
            Type = type;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(float value, bool isDelta) : this()
        {
            _numericValue = Unsafe.As<float, int>(ref value);
            _stringValue = null;
            Type = isDelta
                ? BuiltInType.DeltaNumeric
                : BuiltInType.Numeric;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(float value) : this()
        {
            _numericValue = Unsafe.As<float, int>(ref value);
            _stringValue = null;
            Type = BuiltInType.Numeric;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(bool value) : this()
        {
            _numericValue = value ? 1 : 0;
            _stringValue = null;
            Type = BuiltInType.Boolean;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(string value) : this()
        {
            _stringValue = value;
            _numericValue = 0;
            Type = BuiltInType.String;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(BuiltInConstant value) : this()
        {
            _numericValue = (int)value;
            _stringValue = null;
            Type = BuiltInType.BuiltInConstant;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(int rawValue, BuiltInType type, BuiltInType marker) : this(rawValue, type)
        {
            _arrayScalarType = marker;
        }

        private ConstantValue(int rawValue, BuiltInType type) : this()
        {
            _numericValue = rawValue;
            _stringValue = null;
            Type = type;
            _slot = UnspecifiedSlot;
        }

        private ConstantValue(int rawValue, BuiltInType type, in ConstantValue scalar) : this()
        {
            _numericValue = rawValue;
            _stringValue = scalar.ConvertToString();
            _arrayScalarType = scalar.Type;
            Type = type;
            _slot = UnspecifiedSlot;
        }

        public bool IsNull => Type == BuiltInType.Null;
        public bool IsString => Type == BuiltInType.String;
        public bool IsArray => Type == BuiltInType.Array;
        public bool IsZero => Type == BuiltInType.Numeric && FloatValue == 0;
        public bool IsEmptyString => Type == BuiltInType.String && _stringValue!.Length == 0;

        public bool GetSlotInfo(out short slot)
        {
            slot = _slot;
            return slot != UnspecifiedSlot;
        }

        public bool IsAtCharacter => _stringValue is not null && _stringValue == "@";

        public float? AsDeltaNumber()
            => Type == BuiltInType.DeltaNumeric
                ? FloatValue
                : null;

        public float? AsNumber()
        {
            if (TryGetArrayScalar(out ConstantValue scalar))
            {
                return scalar.AsNumber();
            }
            return Type switch
            {
                BuiltInType.Numeric => FloatValue,
                BuiltInType.Boolean or BuiltInType.BuiltInConstant => _numericValue,
                BuiltInType.String => _stringValue == string.Empty ? 0 : null,
                _ => null,
            };
        }

        public bool? AsBool()
        {
            if (TryGetArrayScalar(out ConstantValue scalar))
            {
                return scalar.AsBool();
            }
            return Type switch
            {
                BuiltInType.Boolean => _numericValue > 0,
                BuiltInType.Numeric => FloatValue > 0,
                // "if(!$choice)" asks whether a name has been stored yet.
                BuiltInType.String => _stringValue!.Length > 0
                    && !_stringValue.Equals("false", StringComparison.OrdinalIgnoreCase),
                _ => null
            };
        }

        public string? AsString()
            => Type == BuiltInType.String ? _stringValue : null;

        public BuiltInConstant? AsBuiltInConstant()
            => Type == BuiltInType.BuiltInConstant
                ? (BuiltInConstant)_numericValue
                : null;

        public CompositeBezier? AsBezierCurve()
            => Type == BuiltInType.BezierCurve
                ? _bezierCurve
                : null;

        public int AsArrayHandle()
            => Type == BuiltInType.Array ? _numericValue : 0;

        public bool HasArrayScalar
            => Type == BuiltInType.Array && _arrayScalarType != BuiltInType.Uninitialized;

        public bool TryGetArrayScalar(out ConstantValue scalar)
        {
            if (Type != BuiltInType.Array || _arrayScalarType == BuiltInType.Uninitialized)
            {
                scalar = default;
                return false;
            }

            string text = _stringValue ?? string.Empty;
            scalar = _arrayScalarType switch
            {
                BuiltInType.Numeric => Number(ParseFloat(text)),
                BuiltInType.DeltaNumeric => Delta(ParseFloat(text)),
                BuiltInType.Boolean => Boolean(text.Equals("true", StringComparison.OrdinalIgnoreCase)),
                BuiltInType.BuiltInConstant when Enum.TryParse(text, out BuiltInConstant constant)
                    => BuiltInConstant(constant),
                BuiltInType.Null => Null,
                _ => String(text)
            };
            return true;

            static float ParseFloat(string text)
            {
                if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                {
                    return parsed;
                }
                return float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed)
                    ? parsed
                    : 0;
            }
        }

        public ConstantValue WithArrayScalar(in ConstantValue scalar)
            => Type == BuiltInType.Array
                ? new(_numericValue, BuiltInType.Array, scalar)
                : this;

        /// <summary>
        /// Returns the scalar value carried by an array slot, or the value itself
        /// when it is not an array.
        /// </summary>
        public ConstantValue UnwrapScalar()
            => Type == BuiltInType.Array && TryGetArrayScalar(out ConstantValue scalar)
                ? scalar
                : this;

        /// <summary>
        /// Coerces an array slot into a numeric operand. Pure arrays (no scalar)
        /// and non-numeric scalars degrade to 0 instead of throwing.
        /// </summary>
        public ConstantValue ToNumericOperand()
        {
            // A variable nothing was stored in counts as 0.
            if (Type is BuiltInType.Null or BuiltInType.Uninitialized) { return Number(0); }
            if (Type != BuiltInType.Array) { return this; }
            ConstantValue scalar = TryGetArrayScalar(out ConstantValue found) ? found : Number(0);
            return scalar.AsNumber() is null ? Number(0) : scalar;
        }

        /// <summary>
        /// Coerces an array slot into a boolean operand. Pure arrays degrade to false.
        /// </summary>
        public ConstantValue ToBoolOperand()
        {
            if (Type != BuiltInType.Array) { return this; }
            ConstantValue scalar = TryGetArrayScalar(out ConstantValue found) ? found : False;
            return Boolean(scalar.AsBool() ?? false);
        }

        /// <summary>
        /// Coerces an array slot into a string concatenation operand.
        /// Pure arrays degrade to an empty string.
        /// </summary>
        public ConstantValue ToConcatOperand()
        {
            if (Type != BuiltInType.Array) { return this; }
            return TryGetArrayScalar(out ConstantValue found) ? found : EmptyString;
        }

        public SigilKind? AsSigil()
            => Type == BuiltInType.Sigil ? (SigilKind)_numericValue : null;

        private static bool Equals(ConstantValue left, ConstantValue right)
        {
            if (left.TryGetArrayScalar(out ConstantValue leftScalar))
            {
                left = leftScalar;
            }
            if (right.TryGetArrayScalar(out ConstantValue rightScalar))
            {
                right = rightScalar;
            }

            (float? leftNum, float? rightNum) = (left.AsNumber(), right.AsNumber());
            if (leftNum.HasValue && rightNum.HasValue)
            {
                return leftNum.Value == rightNum.Value;
            }

            if (left.IsString && right.IsString)
            {
                return left._stringValue!.Equals(right._stringValue!);
            }
            // "BLACK" is compiled to the constant in a comparison but stays a string as an argument.
            if ((left.AsBuiltInConstant() ?? right.AsBuiltInConstant()) is { } constant
                && (left.AsString() ?? right.AsString()) is { } name)
            {
                return Compiler.WellKnownSymbols.LookupBuiltInConstant(name) == constant;
            }
            if (left.Type == right.Type && left.Type is BuiltInType.Array or BuiltInType.Sigil)
            {
                return left._numericValue == right._numericValue;
            }
            return left.IsNull && right.IsNull;
        }

        public string ConvertToString() => Type switch
        {
            BuiltInType.String => _stringValue!,
            BuiltInType.Boolean => _numericValue > 0 ? "true" : "false",
            BuiltInType.Numeric => FloatValue.ToString(),
            BuiltInType.DeltaNumeric => "@" + FloatValue.ToString(),
            BuiltInType.BuiltInConstant => ((BuiltInConstant)_numericValue).ToString(),
            BuiltInType.Null => "null",
            BuiltInType.Array => TryGetArrayScalar(out ConstantValue arrayScalar)
                ? arrayScalar.ConvertToString()
                : "<array>",
            BuiltInType.Sigil => (SigilKind)_numericValue == SigilKind.Dollar ? "$" : "#",
            _ => throw ThrowHelper.UnexpectedValueOf<BuiltInType>()
        };

        public static ConstantValue operator ==(in ConstantValue left, in ConstantValue right)
            => Boolean(Equals(left, right));

        public static ConstantValue operator !=(in ConstantValue left, in ConstantValue right)
            => Boolean(!Equals(left, right));

        private bool IsAmount => Type is BuiltInType.Numeric or BuiltInType.DeltaNumeric;

        // '@n' is an amount relative to the current value. Scaling and offsetting it leaves it
        // relative ("$COMIC_X - 9" with $COMIC_X = @-50 is another "@" distance).
        private static ConstantValue Amount(float value, in ConstantValue left, in ConstantValue right)
            => left.Type == BuiltInType.DeltaNumeric || right.Type == BuiltInType.DeltaNumeric
                ? Delta(value)
                : Number(value);

        public static ConstantValue operator +(in ConstantValue left, in ConstantValue right)
        {
            // Array slots contribute their scalar value (never "<array>").
            ConstantValue lhs = left.ToConcatOperand();
            ConstantValue rhs = right.ToConcatOperand();
            if (lhs.IsUnset && rhs.Type == BuiltInType.String) { lhs = EmptyString; }
            else if (rhs.IsUnset && lhs.Type == BuiltInType.String && !lhs.IsAtCharacter) { rhs = EmptyString; }
            if (lhs.IsAmount && rhs.IsAmount) { return Amount(lhs.FloatValue + rhs.FloatValue, lhs, rhs); }
            return (lhs.Type, rhs.Type) switch
            {
                (BuiltInType.Numeric, BuiltInType.String)
                    => integerString(lhs, rhs),
                (BuiltInType.String, BuiltInType.Numeric)
                    => integerString(lhs, rhs),
                // "@" + $x where $x already is relative.
                (BuiltInType.String, BuiltInType.DeltaNumeric) when lhs.IsAtCharacter => rhs,
                _   => String(lhs.ConvertToString() + rhs.ConvertToString())
            };

            static ConstantValue integerString(in ConstantValue lhs, in ConstantValue rhs)
            {
                return lhs.IsAtCharacter
                    ? Delta(rhs.AsNumber()!.Value)
                    : String(lhs.ConvertToString() + rhs.ConvertToString());
            }
        }

        public static ConstantValue operator -(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Amount(lhs.FloatValue - rhs.FloatValue, lhs, rhs)
                : InvalidBinOp("-", lhs.Type, rhs.Type);
        }

        public static ConstantValue operator *(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Amount(lhs.FloatValue * rhs.FloatValue, lhs, rhs)
                : InvalidBinOp("*", lhs.Type, rhs.Type);
        }

        public static ConstantValue operator /(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Amount(lhs.FloatValue / rhs.FloatValue, lhs, rhs)
                : InvalidBinOp("/", lhs.Type, rhs.Type);
        }

        public static ConstantValue operator %(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Amount(lhs.FloatValue % rhs.FloatValue, lhs, rhs)
                : InvalidBinOp("%", lhs.Type, rhs.Type);
        }

        // Ordering looks at the number only: "if($rote > 0)" asks for the direction of "@45".
        public static ConstantValue operator<(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Boolean(lhs.FloatValue < rhs.FloatValue)
                : InvalidBinOp("<", lhs.Type, rhs.Type);
        }

        public static ConstantValue operator <=(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Boolean(lhs.FloatValue <= rhs.FloatValue)
                : InvalidBinOp("<=", lhs.Type, rhs.Type);
        }

        public static ConstantValue operator >(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Boolean(lhs.FloatValue > rhs.FloatValue)
                : InvalidBinOp(">", lhs.Type, rhs.Type);
        }

        public static ConstantValue operator >=(in ConstantValue left, in ConstantValue right)
        {
            ConstantValue lhs = left.ToNumericOperand();
            ConstantValue rhs = right.ToNumericOperand();
            return lhs.IsAmount && rhs.IsAmount
                ? Boolean(lhs.FloatValue >= rhs.FloatValue)
                : InvalidBinOp(">=", lhs.Type, rhs.Type);
        }

        public static ConstantValue operator ++(in ConstantValue value)
        {
            if (value.Type == BuiltInType.Array)
            {
                return Number((value.AsNumber() ?? 0) + 1);
            }
            return value.Type switch
            {
                BuiltInType.Numeric => Number(value.FloatValue + 1),
                BuiltInType.DeltaNumeric => Delta(value.FloatValue + 1),
                _ => InvalidOp("++", value.Type)
            };
        }

        public static ConstantValue operator --(ConstantValue value)
        {
            if (value.Type == BuiltInType.Array)
            {
                return Number((value.AsNumber() ?? 0) - 1);
            }
            return value.Type switch
            {
                BuiltInType.Numeric => Number(value.FloatValue - 1),
                BuiltInType.DeltaNumeric => Delta(value.FloatValue - 1),
                _ => InvalidOp("--", value.Type)
            };
        }

        public static ConstantValue operator &(in ConstantValue left, in ConstantValue right)
        {
            (bool? leftBool, bool? rightBool) = (left.ToBoolOperand().AsBool(), right.ToBoolOperand().AsBool());
            if (leftBool.HasValue && rightBool.HasValue)
            {
                return Boolean(leftBool.Value && rightBool.Value);
            }

            return InvalidBinOp("&&", left.Type, right.Type);
        }

        public static ConstantValue operator |(in ConstantValue left, in ConstantValue right)
        {
            (bool? leftBool, bool? rightBool) = (left.ToBoolOperand().AsBool(), right.ToBoolOperand().AsBool());
            if (leftBool.HasValue && rightBool.HasValue)
            {
                return Boolean(leftBool.Value || rightBool.Value);
            }

            return InvalidBinOp("||", left.Type, right.Type);
        }

        public static bool operator true(in ConstantValue value)
            => value.AsBool() ?? false;

        public static bool operator false(in ConstantValue value)
            => !(value.AsBool() ?? false);

        public override string ToString()
            => !IsString ? ConvertToString() : $"\"{ConvertToString()}\"";

        public bool Equals(ConstantValue other) => Equals(this, other);

        public override bool Equals(object? obj)
            => obj is ConstantValue other && Equals(this, other);

        public override int GetHashCode()
            => Type switch
            {
                BuiltInType.String => HashCode.Combine(_stringValue),
                BuiltInType.Null => 0,
                BuiltInType.Uninitialized => -1,
                BuiltInType.BezierCurve => _bezierCurve.GetHashCode(),
                _ => HashCode.Combine(Type, _numericValue)
            };

        private static ConstantValue InvalidOp(string op, BuiltInType type)
            => throw new InvalidOperationException($"Operator '{op}' cannot be applied to operand of type '{type}'.");

        private static ConstantValue InvalidBinOp(string op, BuiltInType leftType, BuiltInType rightType)
            => throw new InvalidOperationException($"Operator '{op}' cannot be applied to operands of type '{leftType}' and '{rightType}'.");
    }
}
