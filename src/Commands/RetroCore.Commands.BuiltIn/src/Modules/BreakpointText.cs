//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Common;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// The address of a break point as it is typed at the prompt, <c>[processor/][space:]address[@level][#program]</c>,
    /// and as the debugger writes it. Typed numbers follow the <c>radix</c> command; the debugger's do not.
    /// </summary>
    internal struct BreakpointText
    {
        internal const string PhysicalSpace = "phys:";
        internal const string PortSpace = "io:";

        private static readonly string[] s_typedSpaces = { PhysicalSpace, "P:", "virt:", "V:", "ispace:", "I:", "dspace:", "D:", PortSpace };
        private static readonly string[] s_sentSpaces = { PhysicalSpace, PhysicalSpace, "virt:", "virt:", "ispace:", "ispace:", "dspace:", "dspace:", PortSpace };
        private static readonly char[] s_endOfAddress = { '@', '#' };

        private string _programKind;

        /// <summary>
        /// Gets the name of the processor; empty for the one the commands are for now.
        /// </summary>
        public string Processor { get; private set; }

        /// <summary>
        /// Gets the address space with its colon; empty when none is given.
        /// </summary>
        public string Space { get; private set; }

        /// <summary>
        /// Gets the address or the port.
        /// </summary>
        public uint Address { get; private set; }

        /// <summary>
        /// Gets the program level, or -1.
        /// </summary>
        public int Level { get; private set; }

        /// <summary>
        /// Gets the number of the program, or null.
        /// </summary>
        public ulong? Program { get; private set; }

        /// <summary>
        /// Reads what was typed.
        /// </summary>
        /// <param name="text">
        /// The address with whatever stands around it.
        /// </param>
        /// <param name="processor">
        /// The option <c>--processor</c>, or empty.
        /// </param>
        /// <param name="program">
        /// The option <c>--program</c>, or empty.
        /// </param>
        /// <param name="read">
        /// Receives the parts.
        /// </param>
        /// <param name="problem">
        /// Receives what is wrong.
        /// </param>
        /// <returns>
        /// False when it cannot be read.
        /// </returns>
        public static bool TryRead(string text, string? processor, string? program, out BreakpointText read, out string problem)
        {
            if (!TryRead(text, typed: true, out read))
            {
                problem = "Cannot parse address: " + text;
                return false;
            }
            problem = string.Empty;
            if (!string.IsNullOrWhiteSpace(processor))
            {
                if (read.Processor.Length != 0 && !SameName(read.Processor, processor)) problem = "The address and --processor name different processors.";
                read.Processor = processor.Trim();
            }
            if (!string.IsNullOrWhiteSpace(program))
            {
                BreakpointText other = read;
                if (!other.TryReadProgram(program, typed: true)) problem = "Cannot read the program: " + program;
                else if (read.Program.HasValue && !read.SameProgram(in other)) problem = "The address and --program name different programs.";
                else read = other;
            }
            return problem.Length == 0;
        }

        /// <summary>
        /// Reads a line of the debugger's list of break points on data.
        /// </summary>
        /// <param name="sent">
        /// The break point as it was sent.
        /// </param>
        /// <param name="read">
        /// Receives the parts.
        /// </param>
        /// <returns>
        /// False for one that has no address: on a register, or a range.
        /// </returns>
        public static bool TryRead(DataBreakpoint sent, out BreakpointText read)
        {
            if (!TryRead(sent.DataId ?? string.Empty, typed: false, out read)) return false;
            if (read.Space.Length == 0 && sent.AddressSpace == DapDataAddressSpace.Physical) read.Space = PhysicalSpace;
            else if (read.Space.Length == 0 && sent.AddressSpace == DapDataAddressSpace.DSpace) read.Space = "dspace:";
            if (read.Level < 0) read.Level = sent.Pil;
            if (read.Processor.Length == 0) read.Processor = sent.Processor ?? string.Empty;
            return read.Program.HasValue || string.IsNullOrEmpty(sent.Program) || read.TryReadProgram(sent.Program, typed: false);
        }

        /// <summary>
        /// Reads an address the debugger wrote.
        /// </summary>
        /// <param name="reference">
        /// The text.
        /// </param>
        /// <param name="read">
        /// Receives the parts.
        /// </param>
        /// <returns>
        /// False when it is no address.
        /// </returns>
        public static bool TryRead(string? reference, out BreakpointText read) => TryRead(reference ?? string.Empty, typed: false, out read);

        /// <summary>
        /// Writes the address as the debugger takes it.
        /// </summary>
        /// <returns>
        /// For example <c>z80/phys:0x1000</c>.
        /// </returns>
        public readonly string ToReference() => Write("0x" + Address.ToString("X", CultureInfo.InvariantCulture));

        /// <summary>
        /// Writes the address for a person, in the number base of the <c>radix</c> command.
        /// </summary>
        /// <returns>
        /// The same parts as <see cref="ToReference"/>.
        /// </returns>
        public readonly string Show() => Write(Numeric.Num2Str(Address, 4, false));

        /// <summary>
        /// Whether a break point is one that was asked for: each part that was typed is the same. A processor
        /// that was not typed is the one the commands are for now.
        /// </summary>
        /// <param name="there">
        /// The break point.
        /// </param>
        /// <param name="thereProcessor">
        /// The name of its processor, when the list says it.
        /// </param>
        /// <returns>
        /// True when it is meant.
        /// </returns>
        public readonly bool Means(in BreakpointText there, string? thereProcessor)
        {
            if (Address != there.Address || (Space == PortSpace) != (there.Space == PortSpace)) return false;
            if (Space.Length != 0 && SpaceOrVirtual(Space) != SpaceOrVirtual(there.Space)) return false;
            if (Level >= 0 && Level != there.Level) return false;
            if (Program.HasValue && !SameProgram(in there)) return false;
            return IsProcessor(there.Processor, thereProcessor);
        }

        /// <summary>
        /// Whether a break point is at exactly this place.
        /// </summary>
        /// <param name="there">
        /// The break point.
        /// </param>
        /// <param name="thereProcessor">
        /// The name of its processor, when the list says it.
        /// </param>
        /// <returns>
        /// True when nothing differs.
        /// </returns>
        public readonly bool IsAt(in BreakpointText there, string? thereProcessor)
        {
            return Address == there.Address && SpaceOrVirtual(Space) == SpaceOrVirtual(there.Space) && Level == there.Level
                && SameProgram(in there) && IsProcessor(there.Processor, thereProcessor);
        }

        private static string SpaceOrVirtual(string space) => space.Length == 0 ? "virt:" : space;

        private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        private static bool TryReadNumber(string text, bool typed, out ulong value)
        {
            return typed ? NumberText.TryParseTyped(text, out value) : NumberText.TryParse(text, out value);
        }

        private static bool TryRead(string text, bool typed, out BreakpointText read)
        {
            read = default;
            read.Level = -1;
            read._programKind = string.Empty;
            read.Space = string.Empty;
            int slash = text.IndexOf('/');
            read.Processor = slash > 0 ? text.Substring(0, slash).Trim() : string.Empty;
            string rest = (slash > 0 ? text.Substring(slash + 1) : text).Trim();
            for (int i = 0; i < s_typedSpaces.Length; i++)
            {
                if (!rest.StartsWith(s_typedSpaces[i], StringComparison.OrdinalIgnoreCase)) continue;
                read.Space = s_sentSpaces[i];
                rest = rest.Substring(s_typedSpaces[i].Length);
                break;
            }

            int program = rest.IndexOf('#');
            if (program >= 0)
            {
                if (!read.TryReadProgram(rest.Substring(program + 1), typed)) return false;
                rest = rest.Substring(0, program);
            }
            int level = rest.IndexOf('@');
            if (level >= 0)
            {
                if (!int.TryParse(rest.AsSpan(level + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return false;
                read.Level = number;
                rest = rest.Substring(0, level);
            }
            if (!TryReadNumber(rest, typed, out ulong address) || address > uint.MaxValue) return false;
            read.Address = (uint)address;
            return true;
        }

        private bool TryReadProgram(string text, bool typed)
        {
            int colon = text.IndexOf(':');
            _programKind = colon < 0 ? string.Empty : text.Substring(0, colon).Trim();
            if (!TryReadNumber(text.Substring(colon + 1).Trim(), typed, out ulong number)) return false;
            Program = number;
            return true;
        }

        // A number without its kind means the usual kind of the processor, which only the debugger knows.
        private readonly bool SameProgram(in BreakpointText other)
        {
            return Program == other.Program
                && (_programKind.Length == 0 || other._programKind.Length == 0 || SameName(_programKind, other._programKind));
        }

        private readonly bool IsProcessor(string written, string? listed)
        {
            return SameName(Processor, written) || (Processor.Length != 0 && listed != null && SameName(Processor, listed));
        }

        private readonly string Write(string address)
        {
            string text = (Processor.Length == 0 ? string.Empty : Processor + "/") + Space + address;
            if (Level >= 0) text += "@" + Level.ToString(CultureInfo.InvariantCulture);
            if (!Program.HasValue) return text;
            return text + "#" + (_programKind.Length == 0 ? string.Empty : _programKind + ":") + "0x" + Program.Value.ToString("X", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Finds where the address itself stands in a text of the debugger.
        /// </summary>
        /// <param name="reference">
        /// The text.
        /// </param>
        /// <param name="start">
        /// Receives where the address starts.
        /// </param>
        /// <param name="end">
        /// Receives where it ends.
        /// </param>
        public static void FindAddress(string reference, out int start, out int end)
        {
            end = reference.IndexOfAny(s_endOfAddress);
            if (end < 0) end = reference.Length;
            start = end == 0 ? 0 : Math.Max(reference.LastIndexOf(':', end - 1), reference.LastIndexOf('/', end - 1)) + 1;
        }
    }
}
