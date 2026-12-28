//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server
{
    // The "Memory" view: one line, "Memory" = "Size: N bytes".
    //
    // N is counted the way the old debugger counted it: the highest address any memory region
    // on the bus ends at, plus one - so it is the length of the address range that has memory
    // in it, holes included, not the sum of the RAM chips. Regions inside a named memory space
    // (a machine with an MMU) are not counted; the "Memory Spaces" view shows those.
    public sealed partial class DapDebugSession
    {
        // The size as described above. False when the bus itself holds no memory region.
        // A 64-bit number, because a region that ends at 0xFFFFFFFF gives 4 294 967 296.
        private static bool TryGetBusMemorySize(ISystemBus bus, out long size)
        {
            size = 0;
            bool any = false;
            IReadOnlyList<MemoryRegionInfo> regions = bus.GetMemoryRegions();
            for (int i = 0; i < regions.Count; i++)
            {
                MemoryRegionInfo region = regions[i];
                if (region.SpaceName != null) continue;
                any = true;
                long end = (long)region.EndAddress + 1;
                if (end > size) size = end;
            }
            return any;
        }

        private static void EmitMemorySizeVariable(List<Protocol.Types.Variable> vars, MachineBase machine)
        {
            if (!TryGetBusMemorySize(machine.Bus, out long size)) return;
            vars.Add(new Protocol.Types.Variable
            {
                Name = "Memory",
                Value = "Size: " + size.ToString(CultureInfo.InvariantCulture) + " bytes",
                Type = "memory",
                VariablesReference = 0,
            });
        }
    }
}
