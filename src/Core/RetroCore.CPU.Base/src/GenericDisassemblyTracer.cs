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
    /// cached. Per-instruction formatting then reads each value through a cached
    /// <see cref="PropertyInfo"/> with no dictionary or metadata allocation, so there is
    /// no per-CPU tracer code and no duplicated reflection on the trace path.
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

        private readonly PropertyInfo[] _traceGetters;
        private readonly string[] _traceNames;
        private readonly int[] _traceDigits;
        private readonly object? _registers;
        private readonly int _addressDigits;
        private readonly string _header;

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

            _traceGetters = new PropertyInfo[columns.Count];
            _traceNames = new string[columns.Count];
            _traceDigits = new int[columns.Count];
            StringBuilder header = new StringBuilder(96);
            for (int i = 0; i < _addressDigits; i++) header.Append('_');
            header.Append(" INSTRUCTION");
            for (int i = "INSTRUCTION".Length; i < DisassemblyColumn; i++) header.Append(' ');
            header.Append("| ");
            for (int i = 0; i < columns.Count; i++)
            {
                _traceGetters[i] = columns[i].Getter;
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

            PropertyInfo[] getters = _traceGetters;
            for (int i = 0; i < getters.Length; i++)
            {
                object? value = getters[i].GetValue(_registers);
                output.Append(_traceNames[i]);
                output.Append('=');
                if (value is string text)
                {
                    output.Append(text);
                }
                else
                {
                    AppendHex(output, ToUInt64(value), _traceDigits[i]);
                }
                output.Append(' ');
            }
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
