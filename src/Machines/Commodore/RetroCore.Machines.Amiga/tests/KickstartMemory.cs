//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Reads what Kickstart found in the machine.
    /// </summary>
    internal static class KickstartMemory
    {
        /// <summary>
        /// What Kickstart takes the processor for: 1 a 68010 or better, 2 a 68020 or better, 4 a 68030, 8 a 68040, 16 a
        /// 68881 or better, 32 a 68882.
        /// </summary>
        /// <remarks>
        /// exec/execbase.h: AttnFlags is a word 296 bytes into ExecBase. The higher bits are not the same thing in every
        /// Kickstart and are left out.
        /// </remarks>
        public static int ProcessorFlags(AmigaMachineBase machine) => machine.Bus.ReadMemory16(machine.Bus.ReadMemory32(4) + 296) & 0x3F;

        /// <summary>
        /// Adds up the fast memory in the list, and writes every entry to the test's output.
        /// </summary>
        /// <remarks>
        /// exec/execbase.h: MemList is 322 bytes into ExecBase. exec/memory.h, struct MemHeader: next node 0, priority 9,
        /// attributes 14 (MEMF_FAST is 4), lower and upper bound 20 and 24. The entry itself lies in front of
        /// the lower bound.
        /// </remarks>
        public static uint FastBytes(AmigaMachineBase machine, out uint lowest)
        {
            lowest = uint.MaxValue;
            uint found = 0;
            uint node = machine.Bus.ReadMemory32(machine.Bus.ReadMemory32(4) + 322);
            for (int i = 0; i < 16 && machine.Bus.ReadMemory32(node) != 0; i++)
            {
                uint lower = machine.Bus.ReadMemory32(node + 20);
                uint upper = machine.Bus.ReadMemory32(node + 24);
                int attributes = machine.Bus.ReadMemory16(node + 14);
                TestContext.Out.WriteLine($"Memory {lower:X8}-{upper:X8}, attributes {attributes:X4}, priority {(sbyte)machine.Bus.ReadMemory(node + 9)}");
                if ((attributes & 4) != 0)
                {
                    lowest = Math.Min(lowest, lower & 0xFFFF0000);
                    found += upper - (lower & 0xFFFF0000);
                }
                node = machine.Bus.ReadMemory32(node);
            }
            return found;
        }

        /// <summary>
        /// Tells whether Kickstart found a genlock. It then hides every screen mode with lines of another length.
        /// </summary>
        /// <remarks>
        /// graphics/gfxbase.h: DisplayFlags is 206 bytes into the base of graphics.library, and GENLOC is 2. The list
        /// of libraries is 378 bytes into ExecBase (exec/execbase.h); the name of a node is at 10 (exec/nodes.h).
        /// </remarks>
        public static bool FoundGenlock(AmigaMachineBase machine)
        {
            uint node = machine.Bus.ReadMemory32(machine.Bus.ReadMemory32(4) + 378);
            for (int i = 0; i < 64 && machine.Bus.ReadMemory32(node) != 0; i++)
            {
                if (NameIs(machine, machine.Bus.ReadMemory32(node + 10), "graphics.library")) return (machine.Bus.ReadMemory16(node + 206) & 2) != 0;
                node = machine.Bus.ReadMemory32(node);
            }
            throw new InvalidOperationException("graphics.library is not in the list.");
        }

        private static bool NameIs(AmigaMachineBase machine, uint address, string name)
        {
            for (int i = 0; i < name.Length; i++)
            {
                if (machine.Bus.ReadMemory(address + (uint)i) != name[i]) return false;
            }
            return true;
        }
    }
}
