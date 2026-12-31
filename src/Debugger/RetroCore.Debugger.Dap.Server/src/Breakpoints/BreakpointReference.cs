//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Dap.Protocol.Enums;

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// The parts of an address as a client writes it: <c>[processor/][space:]address[@level][#program]</c>.
    /// </summary>
    /// <remarks>
    /// The middle part is the memory reference of the C debugger library; the processor in front and the program
    /// at the end are additions of these machines.
    /// </remarks>
    internal struct BreakpointReference
    {
        private const char ProcessorEnd = '/';
        private const char ProgramStart = '#';
        private const char SpaceEnd = ':';

        /// <summary>The name of the processor, or null.</summary>
        public string? Processor;

        /// <summary>The address space, or null when none is written.</summary>
        public DapDataAddressSpace? Space;

        /// <summary>The address, or the first one of a range.</summary>
        public uint Address;

        /// <summary>The last address of a range, else the same as <see cref="Address"/>.</summary>
        public uint Last;

        /// <summary>The program level, or -1.</summary>
        public sbyte Level;

        /// <summary>The program as written, or null.</summary>
        public string? Program;

        /// <summary>
        /// Takes the name of the processor off the front of a text.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="rest">
        /// Receives what comes after the name; the whole text when there is none.
        /// </param>
        /// <returns>
        /// The name, or null.
        /// </returns>
        public static string? TakeProcessor(string? text, out string rest)
        {
            rest = text ?? string.Empty;
            int slash = rest.IndexOf(ProcessorEnd);
            if (slash <= 0) return null;
            string name = rest.Substring(0, slash).Trim();
            rest = rest.Substring(slash + 1);
            return name;
        }

        /// <summary>
        /// Reads a reference.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="allowRange">
        /// Whether <c>first..last</c> is allowed.
        /// </param>
        /// <param name="reference">
        /// Receives the parts.
        /// </param>
        /// <returns>
        /// False when it cannot be read.
        /// </returns>
        public static bool TryParse(string? text, bool allowRange, out BreakpointReference reference)
        {
            reference = default;
            reference.Level = -1;
            reference.Processor = TakeProcessor(text, out string rest);
            int mark = rest.LastIndexOf(ProgramStart);
            if (mark >= 0)
            {
                reference.Program = rest.Substring(mark + 1).Trim();
                rest = rest.Substring(0, mark);
                if (reference.Program.Length == 0) return false;
            }
            rest = rest.Trim();

            DapDataAddressSpace space;
            bool read;
            if (allowRange)
            {
                read = DapDebugSession.TryParseDataRange(rest, out reference.Address, out reference.Last, out space, out reference.Level);
            }
            else
            {
                read = DapDebugSession.TryParseMemoryReference(rest, out reference.Address, out space, out reference.Level);
                reference.Last = reference.Address;
            }
            if (rest.Contains(SpaceEnd)) reference.Space = space;
            return read;
        }
    }
}
