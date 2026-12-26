//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.MC68K;

namespace RetroCore.Machines.MacIIci.BootPatches
{
    /// <summary>
    /// Machine-level boot patches that compensate for unimplemented hardware
    /// (ADB modem shift-register protocol) and ROM quirks (24-bit handle masking).
    /// Ported verbatim from <c>Emulated.Machines/Apple/MacII/MachineMacIIci.cs:258-407</c>.
    ///
    /// The Mac IIci ROM requires nine workarounds during POST and boot:
    ///
    /// BP0 (ROM+0x43DCE) — The DiagMon interactive poll loop.  During POST,
    ///   DiagMon runs hardware self-tests then enters a poll loop waiting for
    ///   D7 bit16 to be set by the VIA1 timer interrupt.  Without hardware
    ///   interrupts firing correctly, the loop never exits.  We redirect to
    ///   0x408000B8 (boot continuation past POST) — identical to WP25 in the
    ///   diagnostic test.  May fire up to MaxBP0Fires times during normal boot.
    ///
    /// BP1 (ROM+0x01224) — ADB modem shift-register protocol is not yet
    ///   implemented.  The ROM calls a CUDA init routine that drives VIA1 SR
    ///   via CB1/CB2; without the PIC1654S responding, the SR never completes
    ///   and the ROM hangs.  We skip the JSR and fake success (D0=0), then set
    ///   MemSysLock bit 0 = 1 so the Memory Manager uses 32-bit address mode.
    ///
    /// BP2 (ROM+0x0DBAC) — When MemSysLock=0 (24-bit mode), the handle
    ///   validator masks master pointers with Lo3Bytes before dereferencing.
    ///   ROM resource handles (e.g. 0x4086C3E0) are masked to 0x0086C3E0,
    ///   pointing beyond 8 MB → bus error.  We restore the full 32-bit address,
    ///   set A0 to the correct block header, and redirect to the zone validator.
    ///
    /// BP3 (ROM+0x44690) — ROM integrity checksum routine entry.  The JSR at
    ///   ROM+0x435AA calls this routine which runs 0x3FFFE iterations (~5M cycles).
    ///   At emulated speed this delays POST by ~500 frames (10K cycles/frame).
    ///   We intercept at the routine entry, force D6=0 (PASS), and simulate RTS
    ///   so boot continues without the multi-million-cycle delay.
    ///
    /// BP4 (ROM+0x70D6) — Display/RBV timing calibration entry.  Called via a
    ///   computed JMP from ROM+0x435D6 (no return address on stack; the routine
    ///   jumps back to ROM+0x435DA).  Spins in a hardware-timing loop for millions
    ///   of cycles.  We redirect directly to the return point ROM+0x435DA; the
    ///   ROM sets D6=0 and D7w=0x11 there.
    ///
    /// BP5 (ROM+0x449C0) — RAM XOR walk test (test5).  Called via JMP from
    ///   ROM+0x43728 with A6 = return address ROM+0x4372C.  Walks all 8 MB of
    ///   RAM (~20-50M cycles).  We redirect to A6 with D6=0 (PASS).
    ///
    /// BP6 (ROM+0x446BC) — NuBus slot RAM fill.  Called from the slot scan at
    ///   ROM+0x436BA via JMP with A6 = return addr 0x436C2.  Each of the 3 NuBus
    ///   slots (9, A, B) triggers one call that tries to fill the entire NuBus
    ///   address space (0xF0000000+) — billions of cycles each.  We redirect to
    ///   A6 with D6=0 (PASS) for every call, up to MaxBP6Fires times.
    ///
    /// BP7 (ROM+0x44D5A) — Interrupt timeout loop. D6=1 set at 0x44D56
    ///   (moveq 0x1,D6), D1=-1, D0=0x50000 count-down. SR=0x2100 (IRQs enabled).
    ///   Loop waits for VIA1/RBV interrupt to clear D1. Without the interrupt,
    ///   counts 0x50000 iterations (~65 frames) then falls through to 0x44D96
    ///   with D6=1 (timeout). We redirect there immediately; D6 is already correct.
    ///
    /// BP8 (ROM+0x44E8C) — VBL-counting test loop. D3=0, D4=0, D5=0 set before
    ///   loop entry (0x44E6E-0x44E72). D0=0xF0000 count-down (~190 frames)
    ///   waiting for VBL interrupt to count D3 up to 0x0A. Without VBL, exits
    ///   at 0x44EA0 with D6=1 (timeout). We redirect to 0x40844EA0; D3w=0 so
    ///   beq at 0x44EA8 takes timeout path.
    ///
    /// BP9 (ROM+0x008E0) — POST_RouteResult, the bottom of the Phase 3 hot loop.
    ///   When POST_RunTestDispatch (0x02F18) loads the failing-test descriptor it
    ///   leaves D2 = 0xDC000505. POST_RouteResult then computes
    ///   D3 = (D2.w >> 8) + 3 = 8 and tests bit 8 of POST_BootFlags (0x3900) —
    ///   which is SET → branches to DiagMonitor_Entry. DiagMonitor then spins
    ///   in its serial-port poll loop forever (the symptom: hot loop at
    ///   ROM+0x2F00-0x3140). Forcing D2 = 0 here gives D3 = 3, bit 3 of
    ///   0x3900 is CLEAR → branches to HW_Init_Phase2 (normal boot). Per
    ///   <c>DOCS/MacIIci_BIOS_POST_Analysis.md</c> §"Why POST Fails (Root
    ///   Cause)" and §"Fix Required for Normal Boot". Fires once.
    ///
    /// BP10 — RESERVED (was a POST-bypass patch, removed 2026-05-17 because
    ///   it left A5 / descriptor-stack uninitialized for the slot enumerator
    ///   downstream → infinite loop in MemTest_FindWriteableLong_Down at
    ///   ROM+0x43244). Per `feedback_no_rom_bypass_hacks` the correct fix is
    ///   to make our VIA / chip emulation behave so the actual POST tests
    ///   pass, not to skip POST. Slot kept reserved so it can be re-used for
    ///   the eventual chip-level fix's regression patch if needed.
    /// </summary>
    public sealed class MacIIciBootPatches
    {
        #region Constants

        /// <summary>BP0 may fire up to this many times during normal boot.</summary>
        public const int MaxBP0Fires = 20;

        /// <summary>BP2 may fire up to this many times during normal boot.</summary>
        public const int MaxBP2Fires = 10;

        /// <summary>BP6 fires once per NuBus slot (3 slots) — bounded above.</summary>
        public const int MaxBP6Fires = 5;

        // ROM trigger offsets relative to 0x40000000.
        internal const uint Bp0TriggerOffset = 0x43DCEu;
        internal const uint Bp1TriggerOffset = 0x01224u;
        internal const uint Bp2TriggerOffset = 0x0DBACu;
        internal const uint Bp3TriggerOffset = 0x44690u;
        internal const uint Bp4TriggerOffset = 0x70D6u;
        internal const uint Bp5TriggerOffset = 0x449C0u;
        internal const uint Bp6TriggerOffset = 0x446BCu;
        internal const uint Bp7TriggerOffset = 0x44D5Au;
        internal const uint Bp8TriggerOffset = 0x44E8Cu;
        internal const uint Bp9TriggerOffset = 0x008E0u;
        // Bp10TriggerOffset reserved — see BP10 doc above for the removed
        // POST-bypass patch and why chip-level fixes are required instead.

        #endregion Constants

        #region Fields

        readonly ISystemBus _bus;
        readonly byte[] _ram;

        bool _bootPatchesActive = true;
        int _bp0FireCount;          // BP0 fires at most MaxBP0Fires times
        bool _bp1Applied;           // BP1 fires once
        int _bp2FireCount;          // BP2 fires at most MaxBP2Fires times
        bool _bp3Applied;           // BP3 fires once
        bool _bp4Applied;           // BP4 fires once
        bool _bp5Applied;           // BP5 fires once
        int _bp6FireCount;          // BP6 fires up to MaxBP6Fires times (once per NuBus slot)
        bool _bp7Applied;           // BP7 fires once
        bool _bp8Applied;           // BP8 fires once
        bool _bp9Applied;           // BP9 fires once
        uint _prevPc;               // PC seen at the end of the previous clock tick

        #endregion Fields

        #region Constructor

        /// <summary>
        /// Create a boot-patch applicator bound to the given system bus + RAM array.
        /// </summary>
        /// <param name="bus">System bus used for reading the supervisor stack (BP3).</param>
        /// <param name="ram">Raw RAM byte array — BP1 / BP2 write MemSysLock bit 0.</param>
        public MacIIciBootPatches(ISystemBus bus, byte[] ram)
        {
            _bus = bus;
            _ram = ram;
        }

        #endregion Constructor

        #region Properties

        /// <summary>True while one or more patches are still eligible to fire.</summary>
        public bool BootPatchesActive => _bootPatchesActive;

        /// <summary>Number of times BP0 has fired.</summary>
        public int Bp0FireCount => _bp0FireCount;

        /// <summary>True once BP1 has fired.</summary>
        public bool Bp1Applied => _bp1Applied;

        /// <summary>Number of times BP2 has fired.</summary>
        public int Bp2FireCount => _bp2FireCount;

        /// <summary>True once BP3 has fired.</summary>
        public bool Bp3Applied => _bp3Applied;

        /// <summary>True once BP4 has fired.</summary>
        public bool Bp4Applied => _bp4Applied;

        /// <summary>True once BP5 has fired.</summary>
        public bool Bp5Applied => _bp5Applied;

        /// <summary>Number of times BP6 has fired.</summary>
        public int Bp6FireCount => _bp6FireCount;

        /// <summary>True once BP7 has fired.</summary>
        public bool Bp7Applied => _bp7Applied;

        /// <summary>True once BP8 has fired.</summary>
        public bool Bp8Applied => _bp8Applied;

        /// <summary>True once BP9 has fired.</summary>
        public bool Bp9Applied => _bp9Applied;

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Reset all patch counters / flags back to their initial state.
        /// </summary>
        public void Reset()
        {
            _bootPatchesActive = true;
            _bp0FireCount = 0;
            _bp1Applied = false;
            _bp2FireCount = 0;
            _bp3Applied = false;
            _bp4Applied = false;
            _bp5Applied = false;
            _bp6FireCount = 0;
            _bp7Applied = false;
            _bp8Applied = false;
            _bp9Applied = false;
            _prevPc = 0;
        }

        /// <summary>
        /// Apply the boot patches to the CPU based on the current and previous PC.
        /// Should be called after every CPU step while <see cref="BootPatchesActive"/> is true.
        /// </summary>
        /// <param name="cpu">The MC68030 CPU to patch.</param>
        public void Apply(MC68KCpu cpu)
        {
            uint currentPc = cpu.State.PC;

            // ROM offset of the instruction that JUST executed (= _prevPc before execution)
            uint prevRomOff = (_prevPc - 0x40000000u) & 0x7FFFFu;
            // ROM offset of the instruction about to execute (= currentPc)
            uint currentRomOff = (currentPc - 0x40000000u) & 0x7FFFFu;

            // ── BP0: Escape DiagMon interactive poll loop at ROM+0x43DCE ──────
            // During POST, DiagMon enters this loop waiting for D7 bit16 (set by
            // the VIA1 timer interrupt).  Without the interrupt firing, the loop
            // spins forever.  Redirect to 0x408000B8 — the boot continuation
            // just past POST — same target as WP25 in MacIIciBootDiagnostic.
            if (_bp0FireCount < MaxBP0Fires && currentRomOff == Bp0TriggerOffset)
            {
                _bp0FireCount++;
                cpu.State.PC = 0x408000B8u;
                currentPc = 0x408000B8u;
            }

            // ── BP1: Skip ADB CUDA init JSR at ROM+0x01224 ────────────────────
            // After executing jsr 0x40005DE0 at 0x40801224, currentPc = 0x40805DE0.
            // We redirect to 0x40801232 (the rts of the success path).  The jsr
            // pushed 0x40801228 (the beq.b), so execution goes:
            //   redirect → rts at 0x40801232 → returns to 0x40801228 → beq (D0=0) → rts
            if (!_bp1Applied && prevRomOff == Bp1TriggerOffset)
            {
                _bp1Applied = true;
                cpu.State.PC = 0x40801232u; // skip into success path
                cpu.State.D0 = 0u;          // D0=0 → Z flag set → beq taken
                // MemSysLock bit 0 = 1 → Memory Manager uses 32-bit address mode.
                // CUDA normally sets this from PRAM; we set it here as the bypass.
                if (0x1EFC < _ram.Length) _ram[0x1EFC] |= 0x01;
                if (0x51EFC < _ram.Length) _ram[0x51EFC] |= 0x01;
            }

            // ── BP3: Skip ROM integrity checksum at ROM+0x44690 ──────────────
            // The checksum routine runs 0x3FFFE iterations (~5M cycles).  At 10K
            // cycles/frame that is ~500 frames — far beyond the test's 200-frame
            // ScrnBase capture window.  Intercept at the routine entry, force D6=0
            // (PASS), and simulate RTS so execution returns to the call site.
            if (!_bp3Applied && currentRomOff == Bp3TriggerOffset)
            {
                _bp3Applied = true;
                cpu.State.D6 = 0u;        // D6=0 → checksum PASS
                uint ssp = cpu.State.SSP;
                uint retAddr = ReadMem32(ssp);
                cpu.State.SSP = ssp + 4;
                cpu.State.PC = retAddr;
                currentPc = retAddr;
            }

            // ── BP4: Skip display/RBV timing calibration at ROM+0x70D6 ────────
            // Computed JMP from ROM+0x435D6 (no stack return addr).  The routine
            // jumps back to ROM+0x435DA when done.  Redirect there immediately.
            // ROM sets D6=0 and D7w=0x11 at 0x435DA itself — nothing to patch here.
            if (!_bp4Applied && currentRomOff == Bp4TriggerOffset)
            {
                _bp4Applied = true;
                cpu.State.PC = 0x408435DAu;
                currentPc = 0x408435DAu;
            }

            // ── BP5: Skip RAM XOR walk test (test5) at ROM+0x449C0 ────────────
            // Called via JMP from ROM+0x43728 with A6 = return addr ROM+0x4372C.
            // Sets D6=0 (PASS) and redirects to A6.
            if (!_bp5Applied && currentRomOff == Bp5TriggerOffset)
            {
                _bp5Applied = true;
                cpu.State.D6 = 0u;
                uint retA6 = cpu.State.A6;
                cpu.State.PC = retA6;
                currentPc = retA6;
            }

            // ── BP6: Skip NuBus slot RAM fill at ROM+0x446BC ──────────────────
            // Called from slot scan at ROM+0x436BA via JMP with A6 = return addr
            // 0x400436C2.  Fires once per NuBus slot (9, A, B — 3 times max).
            // Each call attempts to fill the full NuBus address space (0xF0000000+)
            // which is unmapped → billions of cycles per slot.  Return immediately
            // with D6=0 (PASS).
            if (_bp6FireCount < MaxBP6Fires && currentRomOff == Bp6TriggerOffset)
            {
                _bp6FireCount++;
                cpu.State.D6 = 0u;
                uint retA6bp6 = cpu.State.A6;
                cpu.State.PC = retA6bp6;
                currentPc = retA6bp6;
            }

            // ── BP8: Skip VBL-counting test loop at ROM+0x44E8C ──────────────
            // D3=0, D4=0, D5=0 set before loop entry (0x44E6E-0x44E72).
            // D0=0xF0000 count-down (~190 frames) waiting for VBL interrupt to count
            // D3 up to 0x0A.  Without VBL, exits at 0x44EA0 with D6=1 (timeout).
            // We redirect to 0x40844EA0; D3w=0 so beq at 0x44EA8 takes timeout path.
            if (!_bp8Applied && currentRomOff == Bp8TriggerOffset)
            {
                _bp8Applied = true;
                cpu.State.PC = 0x40844EA0u;
                currentPc = 0x40844EA0u;
            }

            // ── BP10 REMOVED 2026-05-17 ─────────────────────────────────────
            // Earlier BP10 redirected POST_Main's JMP to RunTestDispatch
            // (ROM+0x02E26) to POST_RouteResult's normal-boot branch
            // (0x408008FA). This was the WRONG layer: it bypasses POST
            // entirely instead of fixing the hardware POST tests. The
            // downstream consequence was that A5 (the descriptor-stack
            // pointer set up inside POST_RunTestDispatch via
            // `movea.l SP, A5` at ROM+0x2F1C) was never initialized, so
            // the slot-enumeration loop at ROM+0x431EC reads
            // uninitialized values from `(A5)+` and calls
            // MemTest_FindWriteableLong_Down (ROM+0x43244) with garbage
            // args (A0=0, A1=0xFFFFFFFC, D0=0xFFFFFA44) — infinite loop
            // in the second walk through NuBus super-slot E unmapped space.
            //
            // Correct fix is to fix the actual VIA register walking-1 test
            // (handler at ROM+0x03122) so the POST tests pass naturally and
            // the dispatcher exits POST cleanly. Slot is BP10 reserved.
            // See DOCS/MacIIci_BIOS_POST_Analysis.md + Ghidra annotations
            // on MemTest_FindWriteableLong_Down for the full audit trail.

            // ── BP9: Force normal-boot path at POST_RouteResult (ROM+0x008E0) ─
            // POST_RunTestDispatch leaves D2 = 0xDC000505 when a hardware test
            // fails (PRAM / ADB / etc. stubbed to 0 in our chip graph). The
            // routing logic at 0x400008E0 computes D3 = (D2.w >> 8) + 3 = 8
            // and tests bit 8 of POST_BootFlags (0x3900), which is SET →
            // DiagMonitor_Entry → infinite poll loop at ROM+0x2F00-0x3140.
            // Forcing D2 = 0 here yields D3 = 3, bit 3 of 0x3900 = CLEAR →
            // normal boot through HW_Init_Phase2. See
            // DOCS/MacIIci_BIOS_POST_Analysis.md §"Why POST Fails" + §"Fix
            // Required for Normal Boot".
            if (!_bp9Applied && currentRomOff == Bp9TriggerOffset)
            {
                _bp9Applied = true;
                cpu.State.D2 = 0u;
            }

            // ── BP7: Skip interrupt timeout loop at ROM+0x44D5A ───────────────
            // D6=1 set at 0x44D56 (moveq 0x1,D6), D1=-1, D0=0x50000 count-down.
            // SR=0x2100 (IRQs enabled). Loop waits for VIA1/RBV interrupt to clear D1.
            // Without the interrupt, counts 0x50000 iterations (~65 frames) then falls
            // through to 0x44D96 with D6=1 (timeout). We redirect there immediately;
            // D6 is already correct (set before we intercept).
            if (!_bp7Applied && currentRomOff == Bp7TriggerOffset)
            {
                _bp7Applied = true;
                cpu.State.PC = 0x40844D96u;
                currentPc = 0x40844D96u;
            }

            // ── BP2: Fix ROM handle validator at ROM+0x0DBAC ──────────────────
            // subq.l #8,A0 just ran.  A0 = Lo3Bytes-masked ROM addr − 8.
            // Next instruction (tst.b (A0)) would bus-error.
            // Restore full 32-bit ROM address, set A0 = block header,
            // set A6 = TheZone, and redirect to the zone validator.
            if (_bp2FireCount < MaxBP2Fires && prevRomOff == Bp2TriggerOffset)
            {
                uint a0 = cpu.State.A0;
                if (a0 >= 0x800000u && a0 < 0x880000u) // Lo3Bytes-masked ROM range
                {
                    _bp2FireCount++;
                    uint fullRomAddr = a0 | 0x40000000u;   // restore high byte
                    uint blockHeader = fullRomAddr - 12u;   // 32-bit block header
                    uint fixZone = ReadMem32(0x0118);       // TheZone LowMem global
                    if (fixZone < 0x1000u || fixZone >= 0x800000u) fixZone = 0x2000u;
                    if (0x1EFC < _ram.Length) _ram[0x1EFC] |= 0x01;
                    if (0x51EFC < _ram.Length) _ram[0x51EFC] |= 0x01;
                    cpu.State.A0 = blockHeader;
                    cpu.State.A6 = fixZone;
                    cpu.State.PC = 0x4080DBECu; // bsr zone_validator
                }
            }

            _prevPc = currentPc;

            // Once all patches are exhausted, stop checking on every clock.
            if (_bp0FireCount >= MaxBP0Fires && _bp1Applied && _bp2FireCount >= MaxBP2Fires
                && _bp3Applied && _bp4Applied && _bp5Applied && _bp6FireCount >= MaxBP6Fires
                && _bp7Applied && _bp8Applied && _bp9Applied)
                _bootPatchesActive = false;
        }

        #endregion Public methods

        #region Private methods

        /// <summary>Read a big-endian 32-bit word from the system bus.</summary>
        private uint ReadMem32(uint address)
        {
            return ((uint)_bus.ReadMemory(address) << 24)
                 | ((uint)_bus.ReadMemory(address + 1) << 16)
                 | ((uint)_bus.ReadMemory(address + 2) << 8)
                 | _bus.ReadMemory(address + 3);
        }

        #endregion Private methods
    }
}
