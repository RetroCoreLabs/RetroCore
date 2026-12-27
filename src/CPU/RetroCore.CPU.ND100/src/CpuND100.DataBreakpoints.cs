//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Answers whether an ND-100 break point of one kind is set on an address or interrupt level.
    /// </summary>
    /// <param name="address">Virtual word address, or the interrupt level for a level-shift break point.</param>
    /// <param name="type">The kind of break point asked about.</param>
    /// <returns><see langword="true"/> when the CPU is to stop.</returns>
    /// <param name="pageTable">The page table of an access by virtual address; the standard one for a level-shift break point.</param>
    public delegate bool Nd100BreakpointCheck(uint address, BreakpointType type, CpuND100.PageTable pageTable);

    // Written new for the move from the old repository (docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md).
    //
    // The old CPU base class had a break point list of its own, and the ND-100 CPU asked it on
    // every virtual memory read, fetch and write and on every change of interrupt level
    // (IsBreakpoint). On a hit it set a flag on the old debugger object, and the old machine's
    // run loop stopped after that instruction. The CPU base class of this repository keeps no
    // such list: break points on execution are asked from the attached debugger, and break
    // points on data are the debugger's own business. So the ND-100 CPU asks whoever is attached
    // here, and on a hit pauses the CPU, which is what the run loops of this repository look at.
    public partial class CpuND100
    {
        /// <summary>
        /// The one that knows the ND-100 break points on virtual memory and on interrupt level;
        /// <see langword="null"/> when nobody keeps any, which costs one test per memory access.
        /// </summary>
        public Nd100BreakpointCheck? BreakpointCheck;

        /// <summary>
        /// Helper logic to evaluate if a given address is a breakpoint
        /// </summary>
        /// <param name="addr"></param>
        /// <param name="type"></param>
        /// <returns></returns>
        public bool IsBreakpoint(uint addr, BreakpointType type)
        {
            return IsBreakpoint(addr, type, PageTable.StandardPageTable);
        }

        /// <summary>
        /// The same question for an access by virtual address, with the page table it goes through.
        /// </summary>
        /// <param name="addr">Virtual word address.</param>
        /// <param name="type">The kind of break point asked about.</param>
        /// <param name="pt">Standard or alternative page table.</param>
        /// <returns><see langword="true"/> when the CPU is to stop.</returns>
        public bool IsBreakpoint(uint addr, BreakpointType type, PageTable pt)
        {
            Nd100BreakpointCheck? check = BreakpointCheck;
            return check != null && check(addr, type, pt);
        }
    }
}
