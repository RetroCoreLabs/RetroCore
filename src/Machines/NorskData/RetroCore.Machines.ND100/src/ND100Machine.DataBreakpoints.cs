//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.Machines.ND100
{
    // Written new for the move from the old repository (docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md,
    // section 7.11, part 4).
    //
    // The ND-100 CPU asks "is there a break point here" before every read, fetch and write by
    // virtual address and at every change of interrupt level (CpuND100.BreakpointCheck). In the
    // old repository the CPU base class kept the list. Here the debugger keeps the break points
    // on memory, so this machine passes the CPU's question on to the attached debugger, and
    // keeps the break points on a change of level itself.
    //
    // Units. The ND-100 counts memory in 16-bit words. A break point address is a word address,
    // the same as in the debugger's memory read. The CPU asks with virtual word addresses. The
    // bus reports physical accesses byte by byte, word N as the bytes 2N and 2N+1
    // (CpuND100.ReadPhysicalMemory: "Underlying memory object uses bytes").
    public partial class ND100Machine : IMachineDataBreakpoints
    {
        /// <summary>The address space number of an access through the standard page table (the instruction side).</summary>
        public const int StandardPageTableSpace = 0;

        /// <summary>The address space number of an access through the alternative page table (the data side).</summary>
        public const int AlternativePageTableSpace = 1;

        // The attached debugger, when it keeps break points on virtual addresses.
        private IVirtualAccessCheck? _virtualAccessCheck;

        // One bit per interrupt level that has a break point on a change to or from it.
        private ushort _levelChangeBreakpoints;

        /// <inheritdoc/>
        public int CurrentDebugLevel => NDcpu.regs.PIL;

        /// <inheritdoc/>
        public override void AttachDebugger(IDebuggerHost host)
        {
            base.AttachDebugger(host);
            _virtualAccessCheck = host as IVirtualAccessCheck;
            NDcpu.BreakpointCheck = CheckDebuggerBreakpoint;
        }

        /// <inheritdoc/>
        public override void DetachDebugger()
        {
            // With nobody attached the CPU asks nobody. The level break points stay as they were
            // set: the machine base detaches and attaches again when the CPU is replaced.
            NDcpu.BreakpointCheck = null;
            _virtualAccessCheck = null;
            base.DetachDebugger();
        }

        /// <inheritdoc/>
        public bool TryMapDataBreakpoint(DebugMemoryReference reference, out DebugWatchRange range, out string? refusal)
        {
            range = default;
            refusal = null;

            if (reference.Space == DebugAddressSpace.Physical)
            {
                if (reference.Address > 0xFFFFFFu)
                {
                    refusal = "An ND-100 physical address is 24 bits (word address)";
                    return false;
                }
                range.IsVirtual = false;
                range.Start = reference.Address << 1;
                range.End = (reference.Address << 1) + 1;
                range.Space = WatchpointSpace.Any;
                return true;
            }

            if (reference.Address > 0xFFFFu)
            {
                refusal = "An ND-100 virtual address is 16 bits (word address)";
                return false;
            }
            range.IsVirtual = true;
            range.Start = reference.Address;
            range.End = reference.Address;
            switch (reference.Space)
            {
                case DebugAddressSpace.ISpace: range.Space = StandardPageTableSpace; break;
                case DebugAddressSpace.DSpace: range.Space = AlternativePageTableSpace; break;
                default: range.Space = WatchpointSpace.Any; break;
            }
            return true;
        }

        /// <inheritdoc/>
        public void ClearLevelChangeBreakpoints()
        {
            _levelChangeBreakpoints = 0;
        }

        /// <inheritdoc/>
        public bool TryAddLevelChangeBreakpoint(int level, out string? refusal)
        {
            refusal = null;
            if (level < 0 || level > 15)
            {
                refusal = "The ND-100 has the interrupt levels 0 to 15";
                return false;
            }
            _levelChangeBreakpoints |= (ushort)(1 << level);
            return true;
        }

        // The CPU's question. For a change of level the answer is this machine's own, and the CPU
        // pauses itself on "yes". For an access by virtual address the debugger is asked; on a
        // hit it has paused the CPU and told its client already, so the answer to the CPU is "no".
        private bool CheckDebuggerBreakpoint(uint address, BreakpointType type, CpuND100.PageTable pageTable, int value)
        {
            if ((type & BreakpointType.LevelShift) != 0)
            {
                return address < 16 && (_levelChangeBreakpoints & (1 << (int)address)) != 0;
            }

            IVirtualAccessCheck? check = _virtualAccessCheck;
            if (check == null) return false;

            if ((type & (BreakpointType.VirtualMemoryRead | BreakpointType.VirtualMemoryWrite)) != 0)
            {
                int space = pageTable == CpuND100.PageTable.AlternativePageTable ? AlternativePageTableSpace : StandardPageTableSpace;
                bool isWrite = (type & BreakpointType.VirtualMemoryWrite) != 0;
                if (value >= 0)
                {
                    // The CPU knows the word a write leaves at the address: 16 bits.
                    check.CheckVirtualAccess(address, space, NDcpu.regs.PIL, isWrite, (ulong)value, 16);
                }
                else
                {
                    check.CheckVirtualAccess(address, space, NDcpu.regs.PIL, isWrite);
                }
            }
            return false;
        }
    }
}
