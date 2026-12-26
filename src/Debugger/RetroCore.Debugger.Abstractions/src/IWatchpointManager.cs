//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Data-breakpoint (watchpoint) manager. Unlike code breakpoints — which intercept
    /// by PC at the CPU layer via <c>RetroCore.CPU.Base.IDebuggerHost</c> —
    /// watchpoints match <b>memory access addresses</b>. Two address spaces matter:
    ///
    /// <list type="bullet">
    ///   <item><description>
    ///     <b>Physical watchpoints</b> (CPUs without MMUs: 8080, 6502, Z80;
    ///     and post-translation accesses on CPUs with MMUs): subscribe to the
    ///     system bus's <c>MemoryAccessed</c> event via
    ///     <see cref="OnPhysicalMemoryAccessed"/>. Implementation of the manager
    ///     compares against physical-address watchpoints set with
    ///     <c>AddPhysical</c> / <c>AddPhysicalRange</c>.
    ///   </description></item>
    ///   <item><description>
    ///     <b>Virtual watchpoints</b> (CPUs with MMUs: MC68020+/68030, PowerPC,
    ///     SPARC, ND-100/500, etc.): subscribe to the MMU's pre-translation event
    ///     via <see cref="OnVirtualMemoryAccessed"/>. A programmer-facing debugger
    ///     almost always wants this flavour — the addresses the user types match
    ///     source-code symbols and stack frames, not bus-level physical addresses
    ///     that shift with each page map change.
    ///   </description></item>
    /// </list>
    ///
    /// Wiring lives on the machine in <c>Machine.AttachDebugger(IDebuggerHost)</c>.
    /// A pure-physical machine (no MMU) wires only <c>Bus.MemoryAccessed</c> to
    /// <see cref="OnPhysicalMemoryAccessed"/>. An MMU-equipped machine wires the
    /// MMU's pre-translation event to <see cref="OnVirtualMemoryAccessed"/> in
    /// addition. The manager tolerates unused hooks — machines that never add
    /// virtual watchpoints simply never fire the virtual event.
    ///
    /// Note: <c>IMmu</c> / MMU pre-translation events are not yet defined in
    /// <c>RetroCore.Abstractions</c> — they'll land when the first
    /// MMU-equipped CPU (MC68020, PowerPC, SPARC, ND-100) migrates to the NuGet
    /// layout. Until then, <see cref="OnVirtualMemoryAccessed"/> is defined but
    /// unused; <c>AddVirtual</c> / <c>AddVirtualRange</c> still work
    /// for debugger tests.
    /// </summary>
    public interface IWatchpointManager
    {
        // ── Physical watchpoints (bus-level) ─────────────────────────────

        /// <summary>Register a watchpoint at a physical address matching <paramref name="accessType"/>. Implicit space = <see cref="WatchpointSpace.Any"/>.</summary>
        /// <returns>Unique watchpoint id used by <see cref="Remove"/>.</returns>
        int AddPhysical(uint physicalAddress, MemoryAccessType accessType);

        /// <summary>Register a watchpoint at a physical address in a specific memory space.</summary>
        /// <param name="physicalAddress">Bus-level (post-MMU) address.</param>
        /// <param name="space">Memory-space id from the machine's space registry, or <see cref="WatchpointSpace.Any"/>.</param>
        /// <param name="accessType">Nature of the access to match.</param>
        int AddPhysical(uint physicalAddress, int space, MemoryAccessType accessType);

        /// <summary>Register a watchpoint covering an inclusive physical-address range. Implicit space = <see cref="WatchpointSpace.Any"/>.</summary>
        int AddPhysicalRange(uint startAddress, uint endAddress, MemoryAccessType accessType);

        /// <summary>Register a watchpoint covering an inclusive physical-address range in a specific memory space.</summary>
        int AddPhysicalRange(uint startAddress, uint endAddress, int space, MemoryAccessType accessType);

        /// <summary>
        /// Bus event handler. Machines subscribe this to <c>ISystemBus.MemoryAccessed</c>
        /// via <c>Bus.MemoryAccessed += wm.OnPhysicalMemoryAccessed;</c>.
        /// Implementations MUST be fast — the bus fires this on every memory access.
        /// </summary>
        /// <param name="physicalAddress">Bus-level (post-MMU) address.</param>
        /// <param name="space">Bus memory-space discriminator; <c>0</c> on flat machines.</param>
        /// <param name="value">Byte that was read or written.</param>
        /// <param name="isWrite">True for a write, false for a read.</param>
        /// <param name="deviceName">Friendly name of the device that owns the address.</param>
        /// <param name="accessType">Nature of the access (data read/write, instruction fetch, DMA, etc.).</param>
        void OnPhysicalMemoryAccessed(uint physicalAddress, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType);

        // ── Virtual watchpoints (MMU-level, pre-translation) ─────────────

        /// <summary>
        /// Register a watchpoint at a virtual (pre-MMU) address. Only useful on
        /// CPUs with an MMU that fires a pre-translation event subscribed to
        /// <see cref="OnVirtualMemoryAccessed"/>. Implicit space = <see cref="WatchpointSpace.Any"/>.
        /// </summary>
        int AddVirtual(uint virtualAddress, MemoryAccessType accessType);

        /// <summary>Register a watchpoint at a virtual (pre-MMU) address in a specific space (e.g. ND-100 I-space vs D-space).</summary>
        int AddVirtual(uint virtualAddress, int space, MemoryAccessType accessType);

        /// <summary>Register a watchpoint covering an inclusive virtual-address range. Implicit space = <see cref="WatchpointSpace.Any"/>.</summary>
        int AddVirtualRange(uint startAddress, uint endAddress, MemoryAccessType accessType);

        /// <summary>Register a watchpoint covering an inclusive virtual-address range in a specific space.</summary>
        int AddVirtualRange(uint startAddress, uint endAddress, int space, MemoryAccessType accessType);

        /// <summary>
        /// MMU pre-translation event handler. An MMU-equipped machine wires its
        /// MMU's virtual-access event into this handler <i>before</i> translation
        /// — so virtual-address watchpoints fire regardless of current page mappings.
        /// </summary>
        /// <param name="virtualAddress">Pre-MMU virtual address as the program would see it.</param>
        /// <param name="space">Virtual-space discriminator (ND-100 I-space=Inst, D-space=Data); 0 elsewhere.</param>
        /// <param name="value">Byte that was read or written.</param>
        /// <param name="isWrite">True for a write, false for a read.</param>
        /// <param name="accessType">Nature of the access.</param>
        void OnVirtualMemoryAccessed(uint virtualAddress, int space, byte value, bool isWrite, MemoryAccessType accessType);

        // ── Capability flags ──────────────────────────────────────────────

        /// <summary>
        /// True when this manager filters watchpoints by PIL (or equivalent
        /// per-machine context). The base manager returns <c>false</c>; only
        /// machine-specific subclasses such as <c>Nd100WatchpointManager</c>
        /// override to <c>true</c>. The DAP server uses this to validate
        /// requests with an <c>@PIL</c> suffix before adding them.
        /// </summary>
        bool SupportsPilFiltering => false;

        /// <summary>
        /// True when the manager subscribes to the bus's <c>MemoryAccessed</c> event itself, and
        /// only while it holds a physical watchpoint, so <c>Machine.AttachDebugger</c> must not
        /// subscribe it. The default, <c>false</c>, keeps the machine's wiring: subscribed for as
        /// long as the debugger is attached.
        /// </summary>
        /// <remarks>
        /// A bus with a subscriber reports every byte of every access and cannot hand RAM to a CPU
        /// directly, so an attached debugger with no watchpoints still slowed every access. The
        /// RetroCore app attaches its DAP session to every machine it starts: measured 2026-10-30,
        /// the RISC-V hart spent about a quarter of a desktop boot in byte-by-byte bus reads and
        /// writes that only existed to feed a watchpoint table that was empty.
        /// </remarks>
        bool WatchesTheBusItself => false;

        // ── Common ────────────────────────────────────────────────────────

        /// <summary>Remove a previously-registered watchpoint. Returns true when the id was found.</summary>
        bool Remove(int watchpointId);

        /// <summary>Remove every watchpoint — typically called on <c>Reset</c>.</summary>
        void Clear();
    }

    /// <summary>
    /// Sentinel constants for the <c>space</c> parameter on <see cref="IWatchpointManager"/>
    /// <c>Add*</c> methods. Real space ids are machine-specific (cast from a
    /// vendor enum such as <c>Sun3MemorySpace</c> or <c>Nd100Space</c>).
    /// </summary>
    public static class WatchpointSpace
    {
        /// <summary>Default space — single-space (flat) machines use this.</summary>
        public const int Default = 0;

        /// <summary>Wildcard — watchpoint fires for any space at the matching address.</summary>
        public const int Any = -1;
    }
}
