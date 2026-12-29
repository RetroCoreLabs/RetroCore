//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Gives a started ND-500 process a REAL data mapping for its own low memory, so it can
    /// read and write its own variables (MON-call argument blocks, 24B/26B write-back targets)
    /// without taking a protect violation.
    /// </summary>
    /// <remarks>
    /// WHY THIS EXISTS (root-caused 2026-07-30).
    ///
    /// The octobus Phase-3 fixtures build a process context and then have the process touch
    /// memory directly, e.g. <c>cpu.WriteVirtualMemory32(0x500, 0xAABBCCDD)</c> for a MON
    /// argument. That was written when ND-500 address translation was effectively off and a
    /// virtual address was its own physical address (the sibling fixture
    /// <c>Nd500CpuM1BridgeTests</c> still says so in its Setup: "MMU off: VA = PA"). Those
    /// fixtures never installed capability tables - <c>PlaceContextBlock</c> even records
    /// "CED/CAD default to 0 for this canary".
    ///
    /// Translation is now always on, and a ZERO capability is a PROTECT VIOLATION decided
    /// before the physical segment table is consulted (CpuND500.MMU.cs, per ND-05.020.01
    /// ch. 11 nanostate 8 CAPT and MMS trap code 1000). That is correct hardware behaviour and
    /// must not be relaxed. The consequence for these tests was indirect and easy to misread:
    ///
    ///   WriteVirtualMemory32(0x500) -> TranslateVirtualAddress -> TriggerProtectionViolation
    ///     -> TrapProtectViolation -> RaiseTrap -> bridge.OnUnhandledTrap
    ///     -> AnswerTrapStop -> AnswerActiveProcessMessage   (CLEARS ActiveProcessMessageAddress)
    ///
    /// The trap is reported to SINTRAN as an answer-in-place, which legitimately CONSUMES the
    /// activation message. The MON call that came next then found no active message, was
    /// declined, and the CPU HALTed instead of parking - surfacing as a baffling
    /// "Expected: WAIT But was: NONE" several asserts later, with nothing pointing at the MMU.
    ///
    /// So the fix belongs in the fixtures, not the CPU: a real process always has capability
    /// tables, and these tests have to supply them.
    /// </remarks>
    internal static class Nd500ProcessMemoryMapping
    {
        /// <summary>
        /// Pages mapped, covering logical 0 .. 0xFFFF. Enough for every process address these
        /// fixtures use: MON argument blocks at 0x500/0x504, the 24B write-back target at
        /// 0x2100, the 26B block-copy destination at 0x2180, and the Threaded/Exec fixtures'
        /// DATA at 0x2000 and CODE at 0x3000.
        /// </summary>
        private const uint PageCount = 32;

        /// <summary>
        /// Spare frame backing logical page 0. Page 0 cannot be identity-mapped because a PTE
        /// is valid only when its page number is NON-ZERO (PageTableEntry.IsValid) - there is
        /// no present bit. Nothing in these fixtures depends on where page 0 physically lands;
        /// they only round-trip values through it.
        /// </summary>
        private const uint Page0Frame = 32;   // physical 0x10000

        /// <summary>
        /// Give the process a writable DATA mapping for segment 0 of <paramref name="domain"/>,
        /// covering logical 0 upwards. Call once from a fixture's SetUp, after the CPU exists.
        /// Safe to call before any context load: it builds the page table and PST/PCB entries,
        /// which a context load does not disturb (that loads registers).
        /// </summary>
        /// <param name="cpu">The functional ND-500 CPU under test.</param>
        /// <param name="domain">
        /// Domain to grant the capability in. The Phase-3 fixtures leave CED/CAD at 0, so the
        /// default of 0 is the domain a started process there actually runs in.
        /// </param>
        /// <summary>PS_ASI - single-level paging (CpuND500.MMU.cs STEP 7).</summary>
        private const byte PS_ASI = 1;

        /// <summary>Page size shift: 2 KB pages (PGSHIFT = 11).</summary>
        private const int PageShift = 11;

        /// <summary>
        /// Physical address of the page table. Placed EXPLICITLY rather than via the CPU's
        /// allocator: the allocator hands out low page frames, and in these fixtures a low
        /// physical address routes straight into the MPM window (RouteToMpm) - i.e. on top of
        /// the very structures the tests assert on. 0x20000 is clear of everything the
        /// fixtures lay out (mailbox header, extension block, ring, message, context block,
        /// ABUFA buffer, DATA at 0x2000 and CODE at 0x3000 - all below 0x4000) and clear of
        /// the identity-mapped pages below 0x10000.
        /// </summary>
        private const uint PageTablePhysical = 0x20000;

        /// <summary>
        /// Give the process a writable DATA mapping for segment 0 of <paramref name="domain"/>,
        /// covering logical 0 upwards. Call once from a fixture's SetUp, after the CPU exists.
        /// </summary>
        /// <param name="cpu">The functional ND-500 CPU under test.</param>
        /// <param name="mpm">The shared MPM RAM the fixture created (the page table is written into it).</param>
        /// <param name="mpmBase">Absolute base address of that RAM.</param>
        /// <param name="domain">
        /// Domain to grant the capability in. The Phase-3 fixtures leave CED/CAD at 0, so the
        /// default of 0 is the domain a started process there actually runs in.
        /// </param>
        public static void GrantLowDataSegment(CpuND500 cpu, RAM mpm, uint mpmBase, uint domain = 0)
        {
            if (cpu == null || mpm == null)
                return;

            // IDENTITY mapping (logical page N -> physical page N), which reproduces the
            // "MMU off: VA = PA" world these fixtures were written for - they place CODE and
            // DATA at fixed MPM offsets and then execute/address them by the SAME number, so
            // any relocating mapping would break those layouts. The difference now is that it
            // goes through REAL capability + PST + page tables instead of translation being off.
            //
            // Build the single-level page table. PTE layout (ReadPageTableEntry): physical page
            // number in bits 29-0, bit 31 = read-only, and validity is simply "PFN non-zero" -
            // there is NO present bit. Written big-endian, the MPM's byte order.
            for (uint p = 0; p < PageCount; p++)
            {
                uint pte = (p == 0) ? Page0Frame : p;   // writable: bit 31 clear
                uint at = mpmBase + PageTablePhysical + p * 4;
                mpm.Write(at + 0, (byte)(pte >> 24));
                mpm.Write(at + 1, (byte)(pte >> 16));
                mpm.Write(at + 2, (byte)(pte >> 8));
                mpm.Write(at + 3, (byte)pte);
            }

            // PST entry must be non-zero or the walk reports a PAGE FAULT (a different trap
            // naming a different structure than the zero-capability PROTECT VIOLATION).
            cpu.SetupPSTEntry(DataPsn, PS_ASI, PageTablePhysical >> PageShift);

            // userAccessible: TranslateVirtualAddress STEP 5 faults every data access when the
            // PCB is not privileged and DC_PAC is clear.
            cpu.SetupDomainCapability(domain, segment: 0, psn: DataPsn, writable: true,
                                      isProgram: false, userAccessible: true);

            // A PROGRAM capability over the same segment: the Threaded / Exec fixtures load
            // real macro code into the MPM and actually FETCH it, which walks the program
            // capability table, not the data one.
            cpu.SetupDomainCapability(domain, segment: 0, psn: DataPsn, writable: false,
                                      isProgram: true, userAccessible: true);
        }

        /// <summary>Physical segment number for the process data segment (any non-zero value).</summary>
        private const uint DataPsn = 1;
    }
}
