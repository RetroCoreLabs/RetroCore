//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// CPU-agnostic execution tracer used by every concrete CPU.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each retired instruction is formatted as the fetch PC, the disassembled
    /// instruction from the CPU's <see cref="CpuBase.DebuggerDisassembler"/>, and the
    /// register columns the CPU opted into via
    /// <see cref="RegisterAttribute.ShowInTrace"/>, ordered by
    /// <see cref="RegisterAttribute.TraceOrder"/>.
    /// </para>
    /// <para>
    /// The set of traced registers — their names, widths, and value getters — is
    /// reflected from the <c>[Register]</c> surface <b>once</b> in the constructor and
    /// cached. Per-instruction formatting then calls each getter through a delegate of
    /// the register's own type, without reflection and without boxing the value, so there
    /// is no per-CPU tracer code and no reflection on the trace path.
    /// </para>
    /// <para>
    /// This is a cold path: an instance exists only while the user has tracing enabled
    /// (the debugger host binds it on enable and clears <see cref="CpuBase.Tracer"/> on
    /// disable), so the execute loop pays nothing when tracing is off.
    /// </para>
    /// </remarks>
    public sealed class GenericDisassemblyTracer : DisassemblyTracer
    {
        private const int DisassemblyColumn = 28;

        private readonly ColumnReader[] _traceReaders;
        private readonly string[] _traceNames;
        private readonly int[] _traceDigits;
        private readonly object? _registers;
        private readonly int _addressDigits;
        private readonly string _header;

        private delegate T RegisterGetter<T>();

        /// <summary>
        /// Create a tracer bound to <paramref name="cpu"/>, snapshotting which registers
        /// to trace, in what order, and how to read them.
        /// </summary>
        /// <param name="cpu">
        /// The CPU whose registers and disassembler each trace line draws from.
        /// </param>
        public GenericDisassemblyTracer(CpuBase cpu) : base(cpu)
        {
            _addressDigits = HexDigits(cpu.AddressMask);
            _registers = cpu.CpuRegisters;

            // Reflect the [Register] surface once: collect the properties marked
            // ShowInTrace, ordered by TraceOrder, and cache the getter + display name +
            // hex width so the per-instruction path never re-scans or allocates metadata.
            List<TraceColumn> columns = new List<TraceColumn>();
            if (_registers != null)
            {
                PropertyInfo[] props = _registers.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
                for (int i = 0; i < props.Length; i++)
                {
                    RegisterAttribute? attr = props[i].GetCustomAttribute<RegisterAttribute>();
                    if (attr == null || !attr.ShowInTrace) continue;
                    string name = attr.Name ?? props[i].Name;
                    columns.Add(new TraceColumn(props[i], name, attr.TraceOrder, HexDigitsForType(props[i].PropertyType, attr.BitWidth)));
                }
                columns.Sort(CompareTraceOrder);
            }

            _traceReaders = new ColumnReader[columns.Count];
            _traceNames = new string[columns.Count];
            _traceDigits = new int[columns.Count];
            StringBuilder header = new StringBuilder(96);
            for (int i = 0; i < _addressDigits; i++) header.Append('_');
            header.Append(" INSTRUCTION");
            for (int i = "INSTRUCTION".Length; i < DisassemblyColumn; i++) header.Append(' ');
            header.Append("| ");
            for (int i = 0; i < columns.Count; i++)
            {
                _traceReaders[i] = CreateReader(columns[i].Getter, _registers!);
                _traceNames[i] = columns[i].Name;
                _traceDigits[i] = columns[i].Digits;
                header.Append(columns[i].Name);
                header.Append(' ');
            }
            _header = header.ToString();
        }

        /// <summary>
        /// Column-layout header describing the line produced by
        /// <see cref="FormatAfter"/>, built from this CPU's traced register set.
        /// </summary>
        public string HeaderLine => _header;

        /// <inheritdoc/>
        protected override void FormatAfter(in CpuTraceEvent evt, StringBuilder output)
        {
            AppendSourceLinePrefix(output, evt.Pc);

            AppendHex(output, evt.Pc, _addressDigits);
            output.Append(": ");
            AppendDisassembly(output, in evt, DisassemblyColumn);
            output.Append("| ");

            ColumnReader[] readers = _traceReaders;
            for (int i = 0; i < readers.Length; i++)
            {
                string? text = readers[i].Read(out ulong value);
                output.Append(_traceNames[i]);
                output.Append('=');
                if (text != null)
                {
                    output.Append(text);
                }
                else
                {
                    AppendHex(output, value, _traceDigits[i]);
                }
                output.Append(' ');
            }
        }

        // A reader that calls the property's getter straight, by the property's type. An enum or a type not
        // named here is read through reflection: the CPUs have few of those, if any.
        private static ColumnReader CreateReader(PropertyInfo property, object registers)
        {
            MethodInfo? getter = property.GetGetMethod();
            if (getter == null || getter.IsStatic) return new ReflectionReader(property, registers);

            Type type = property.PropertyType;
            if (type == typeof(bool)) return new BoolReader(getter.CreateDelegate<RegisterGetter<bool>>(registers));
            if (type == typeof(byte)) return new ByteReader(getter.CreateDelegate<RegisterGetter<byte>>(registers));
            if (type == typeof(ushort)) return new UInt16Reader(getter.CreateDelegate<RegisterGetter<ushort>>(registers));
            if (type == typeof(uint)) return new UInt32Reader(getter.CreateDelegate<RegisterGetter<uint>>(registers));
            if (type == typeof(ulong)) return new UInt64Reader(getter.CreateDelegate<RegisterGetter<ulong>>(registers));
            if (type == typeof(sbyte)) return new SByteReader(getter.CreateDelegate<RegisterGetter<sbyte>>(registers));
            if (type == typeof(short)) return new Int16Reader(getter.CreateDelegate<RegisterGetter<short>>(registers));
            if (type == typeof(int)) return new Int32Reader(getter.CreateDelegate<RegisterGetter<int>>(registers));
            if (type == typeof(long)) return new Int64Reader(getter.CreateDelegate<RegisterGetter<long>>(registers));
            if (type == typeof(string)) return new TextReader(getter.CreateDelegate<RegisterGetter<string?>>(registers));
            return new ReflectionReader(property, registers);
        }

        /// <summary>Coerce a boxed register value to a 64-bit unsigned integer for hex display.</summary>
        private static ulong ToUInt64(object? value)
        {
            switch (value)
            {
                case null: return 0;
                case bool b: return b ? 1UL : 0UL;
                case byte x: return x;
                case ushort x: return x;
                case uint x: return x;
                case ulong x: return x;
                case sbyte x: return unchecked((ulong)x);
                case short x: return unchecked((ulong)x);
                case int x: return unchecked((uint)x);
                case long x: return unchecked((ulong)x);
                case Enum e: return Convert.ToUInt64(e);
                default: return 0;
            }
        }

        /// <summary>Hex digit count for a register's CLR type, falling back to the attribute's declared bit width.</summary>
        private static int HexDigitsForType(Type type, int bitWidth)
        {
            if (type == typeof(byte) || type == typeof(sbyte)) return 2;
            if (type == typeof(ushort) || type == typeof(short)) return 4;
            if (type == typeof(uint) || type == typeof(int)) return 8;
            if (type == typeof(ulong) || type == typeof(long)) return 16;
            if (type == typeof(bool)) return 1;
            if (type.IsEnum) return HexDigitsForType(Enum.GetUnderlyingType(type), bitWidth);
            int digits = bitWidth > 0 ? (bitWidth + 3) / 4 : 8;
            return digits < 1 ? 1 : digits;
        }

        /// <summary>Order trace columns ascending by <see cref="RegisterAttribute.TraceOrder"/>.</summary>
        private static int CompareTraceOrder(TraceColumn a, TraceColumn b)
        {
            return a.TraceOrder.CompareTo(b.TraceOrder);
        }

        /// <summary>Return how many hex digits are needed to print <paramref name="mask"/>.</summary>
        private static int HexDigits(uint mask)
        {
            int digits = 0;
            while (mask != 0)
            {
                digits++;
                mask >>= 4;
            }
            return digits < 1 ? 1 : digits;
        }

        // Reads one traced register: a text, or null and the value to print in hex.
        private abstract class ColumnReader
        {
            public abstract string? Read(out ulong value);
        }

        private sealed class BoolReader : ColumnReader
        {
            private readonly RegisterGetter<bool> _get;

            public BoolReader(RegisterGetter<bool> get) => _get = get;

            public override string? Read(out ulong value)
            {
                bool v = _get();
                value = v ? 1UL : 0UL;
                return null;
            }
        }

        private sealed class ByteReader : ColumnReader
        {
            private readonly RegisterGetter<byte> _get;

            public ByteReader(RegisterGetter<byte> get) => _get = get;

            public override string? Read(out ulong value)
            {
                byte v = _get();
                value = v;
                return null;
            }
        }

        private sealed class UInt16Reader : ColumnReader
        {
            private readonly RegisterGetter<ushort> _get;

            public UInt16Reader(RegisterGetter<ushort> get) => _get = get;

            public override string? Read(out ulong value)
            {
                ushort v = _get();
                value = v;
                return null;
            }
        }

        private sealed class UInt32Reader : ColumnReader
        {
            private readonly RegisterGetter<uint> _get;

            public UInt32Reader(RegisterGetter<uint> get) => _get = get;

            public override string? Read(out ulong value)
            {
                uint v = _get();
                value = v;
                return null;
            }
        }

        private sealed class UInt64Reader : ColumnReader
        {
            private readonly RegisterGetter<ulong> _get;

            public UInt64Reader(RegisterGetter<ulong> get) => _get = get;

            public override string? Read(out ulong value)
            {
                ulong v = _get();
                value = v;
                return null;
            }
        }

        private sealed class SByteReader : ColumnReader
        {
            private readonly RegisterGetter<sbyte> _get;

            public SByteReader(RegisterGetter<sbyte> get) => _get = get;

            public override string? Read(out ulong value)
            {
                sbyte v = _get();
                value = unchecked((ulong)v);
                return null;
            }
        }

        private sealed class Int16Reader : ColumnReader
        {
            private readonly RegisterGetter<short> _get;

            public Int16Reader(RegisterGetter<short> get) => _get = get;

            public override string? Read(out ulong value)
            {
                short v = _get();
                value = unchecked((ulong)v);
                return null;
            }
        }

        private sealed class Int32Reader : ColumnReader
        {
            private readonly RegisterGetter<int> _get;

            public Int32Reader(RegisterGetter<int> get) => _get = get;

            public override string? Read(out ulong value)
            {
                int v = _get();
                value = unchecked((uint)v);
                return null;
            }
        }

        private sealed class Int64Reader : ColumnReader
        {
            private readonly RegisterGetter<long> _get;

            public Int64Reader(RegisterGetter<long> get) => _get = get;

            public override string? Read(out ulong value)
            {
                long v = _get();
                value = unchecked((ulong)v);
                return null;
            }
        }

        private sealed class TextReader : ColumnReader
        {
            private readonly RegisterGetter<string?> _get;

            public TextReader(RegisterGetter<string?> get) => _get = get;

            public override string? Read(out ulong value)
            {
                value = 0;
                return _get();
            }
        }

        private sealed class ReflectionReader : ColumnReader
        {
            private readonly PropertyInfo _property;
            private readonly object _registers;

            public ReflectionReader(PropertyInfo property, object registers)
            {
                _property = property;
                _registers = registers;
            }

            public override string? Read(out ulong value)
            {
                object? boxed = _property.GetValue(_registers);
                value = ToUInt64(boxed);
                return boxed as string;
            }
        }

        /// <summary>One reflected trace column: cached getter, display name, sort key, hex width.</summary>
        private readonly struct TraceColumn
        {
            public readonly PropertyInfo Getter;
            public readonly string Name;
            public readonly int TraceOrder;
            public readonly int Digits;

            public TraceColumn(PropertyInfo getter, string name, int traceOrder, int digits)
            {
                Getter = getter;
                Name = name;
                TraceOrder = traceOrder;
                Digits = digits;
            }
        }
    }
}
