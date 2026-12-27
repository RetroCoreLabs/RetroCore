//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    // DIAGNOSTIC (2026-09-10, CONVERT-DOM psn12 PTE store/read paradox).
    //
    // The physical-write watch proved SINTRAN/monitor writes psn12's PS_ASI PTEs correctly
    // (0x007FB02E := 0x0FDC etc., real frames, right addresses, no Port-B re-zero) yet the MMU
    // faults on those pages reading PFN=0. There is exactly one CpuND500 instance and one shared
    // MPM RAM (SetMpmMemory(_deviceRam)), so writer and reader share _mpmMemory. These read-back
    // helpers let the test dump, at end of run, the ACTUAL cell contents by the SAME routing the
    // MMU uses, plus the memory-instance identity, to decide between:
    //   raw == written value  -> never cleared -> the fault read 0 BEFORE the write = timing/order.
    //   raw == 0              -> cleared after the write -> a Port-A (ND-100) clear our Port-B
    //                            write-watch cannot see.
    // Read-only; touches nothing on the execution path.
    public partial class CpuND500
    {
        /// <summary>Value at <paramref name="physicalAddress"/> read through the SAME routing the
        /// MMU's ReadPageTableEntry uses (RouteToMpm -> ReadMpmByte pair). Big-endian halfword.</summary>
        public ushort PteProbeReadPhys16(uint physicalAddress) => ReadPhysical16(physicalAddress);

        /// <summary>Raw MPM cell at <paramref name="physicalAddress"/>, read directly from
        /// _mpmMemory at the routed offset (bypasses any read-side caching/tracing wrapper).
        /// Returns false when the address does not route to MPM.</summary>
        public bool PteProbeMpmRaw16(uint physicalAddress, out ushort value, out uint mpmOffset)
        {
            value = 0;
            if (!RouteToMpm(physicalAddress, out mpmOffset) || _mpmMemory == null) return false;
            byte hi = _mpmMemory.Read(_mpmStartAddress + mpmOffset);
            byte lo = _mpmMemory.Read(_mpmStartAddress + mpmOffset + 1);
            value = (ushort)((hi << 8) | lo);
            return true;
        }

        /// <summary>Identity of the shared MPM RAM object this CPU reads/writes. Same value at write
        /// time and read time proves one instance; a difference would prove an unshared-memory split.</summary>
        public int PteProbeMpmHash()
            => _mpmMemory == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_mpmMemory);

        /// <summary>The MPM start address the routing adds to every offset (address-view check).</summary>
        public uint PteProbeMpmStart() => _mpmStartAddress;

        /// <summary>The shared MPM RAM object, so a test can arm its RAM-level (all-source) write
        /// watch - the only hook that sees Port A (ND-100), Port B (ND-500) and direct C# writes.
        /// Null until SetMpmMemory has run (i.e. after AttachRealCpu).</summary>
        public RetroCore.SystemBus.Memory.RAM PteProbeMpmRam() => _mpmMemory;
    }
}
