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
    /// Reads Kickstart's list of free memory.
    /// </summary>
    internal static class KickstartMemory
    {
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
    }
}
