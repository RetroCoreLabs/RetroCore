//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /*
        SuperSPARC (TI TMS390Z50, "Viking") MMU control, as far as it differs from the SPARC
        Reference MMU that Srmmu models.

        Source: "The Viking Microprocessor (T.I. TMS390Z50) User Documentation", Sun part
        800-4510-02, Revision 2.00 of November 1, 1990 (bitsavers pdf/sun/sparc). Page numbers
        below are the manual's own page numbers.

        What is built:
          - The MMU control register MCNTL (4.11.11.1, pages 96-98): the writable bits, the
            read-only Impl / Ver (both 0) and MB (the CCRDY_ pin), and its value after a hardware
            reset (Table 4-1, page 53: BT = 1, every other control bit 0).
          - Boot mode (4.3.4 page 55, BT on page 97, Table on page 94): with BT = 1 an instruction
            fetch goes to PA[35:28] = 0xFF, PA[27:0] = VA[27:0]. Data accesses do not see BT.
          - MMU disabled (page 94, page 98): PA[35:32] = 0, PA[31:0] = VA[31:0].
          - MMU enabled: the table walk of the SPARC Reference MMU, done by the Srmmu this class
            is given (the Viking walk is the reference walk, page 81).
          - The breakpoint registers of ASI 0x38 (4.14.4.1, pages 124-127): values and masks are
            kept, enable and status bits cleared at reset.
          - The ACTION register of ASI 0x4C (4.14.4.5, page 129): bits 12:0 kept, 0 after reset
            (Table 4-1, page 53, and page 129). What its bits do:
              MIX (12) lets the chip issue more than one instruction per cycle. That changes only
                how fast the chip runs; this emulator has no SuperSPARC timing model and runs one
                instruction per step whatever MIX is.
              BCIPL (11:8), STEN (7:4) and IEN (3:0) say what a breakpoint or counter event does.
                No event can happen here: a breakpoint that is switched on throws (below), and the
                event counters (ASIs 0x49 to 0x4B) are not built.

        What is NOT built, and throws when used:
          - The registers at ASI 4 index 0x13, 0x14 and 0x15 (Table 4-9, page 96).
          - A breakpoint that is switched on (any of CBKEN, DBREN, DBWEN in MDIAG_BKC).
          - The Viking context table pointer layout (Figure 4-7, page 98) for context numbers of
            more than 10 bits: the Srmmu walk adds context * 4 to the pointer, which is the same
            address for context numbers below 1024 only.
    */

    /// <summary>
    /// SuperSPARC (TMS390Z50) MMU: the MCNTL control register, boot mode, and the ASI 0x38
    /// breakpoint registers, over a <see cref="Srmmu"/> that does the table walk.
    /// </summary>
    /// <remarks>
    /// Viking User Documentation (Sun 800-4510-02, rev 2.00), sections 4.3.4, 4.11.9, 4.11.11
    /// and 4.14.4. See the file comment for what is built and what throws.
    /// </remarks>
    public sealed partial class SuperSparcMmu : IAddressTranslator
    {
        // ── MCNTL bits (page 96) ────────────────────────────────────────
        private const uint McntlEnable = 1u << 0;            // EN
        private const uint McntlNoFault = 1u << 1;           // NF
        private const uint McntlBootMode = 1u << 13;         // BT
        private const uint McntlMbusMode = 1u << 11;         // MB, read-only, the CCRDY_ pin
        private const uint McntlStoreBuffer = 1u << 10;      // SB
        private const uint McntlInstructionCache = 1u << 9;  // IE
        private const uint McntlDataCache = 1u << 8;         // DE
        private const uint McntlAlternateCacheable = 1u << 15; // AC
        private const uint McntlSnoopEnable = 1u << 14;      // SE

        // Bits a store can change (page 96): PF 18, TC 16, AC 15, SE 14, BT 13, PE 12, SB 10,
        // IE 9, DE 8, PSO 7, NF 1, EN 0. Impl and Ver (31:24) read 0 ("Viking fixes MCNTL.Impl
        // = 0x0", "MCNTL.Ver = 0x0"), MB is the pin, reserved bits are "ignored and read-only".
        private const uint McntlWritable =
            (1u << 18) | (1u << 16) | (1u << 15) | (1u << 14) | (1u << 13) | (1u << 12)
            | (1u << 10) | (1u << 9) | (1u << 8) | (1u << 7) | McntlNoFault | McntlEnable;

        // Boot mode instruction fetch: PA[35:28] = 0xFF (page 94), so PA[35:32] = 0xF and
        // PA[31:28] = 0xF.
        private const int BootModeSpace = 0xF;
        private const uint BootModeHighNibble = 0xF000_0000u;
        private const uint BootModeOffsetMask = 0x0FFF_FFFFu;
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstruction = 0x09;

        // ── ASI 4 register index, VA[12:8] (Table 4-9, page 96) ─────────
        private const int RegControl = 0x00;
        private const int RegContextTablePointer = 0x01;
        private const int RegContext = 0x02;
        private const int RegFaultStatus = 0x03;
        // MFSR.TO, "a time-out error occurred for a external bus transaction" (pages 102, 103).
        private const uint MfsrTimeout = 1u << 11;
        private const int RegFaultAddress = 0x04;

        // ── ASI 0x38 breakpoint registers, Addr[9:8] (Table 4-17, page 125) ──
        private const int BreakpointValue = 0;
        private const int BreakpointMask = 1;
        private const int BreakpointControl = 2;
        private const int BreakpointStatus = 3;
        private const uint BreakpointAddressHighMask = 0xFu;   // BKV / BKM bits 35:32
        private const uint BreakpointControlMask = 0x7Fu;      // BKC bits 6:0 (page 126)
        private const uint BreakpointEnables = (1u << 3) | (1u << 1) | (1u << 0);   // CBKEN, DBREN, DBWEN

        // ── ASI 0x4C ACTION register (4.14.4.5, page 129) ───────────────
        private const uint ActionMask = 0x1FFFu;               // MIX 12, BCIPL 11:8, STEN 7:4, IEN 3:0

        private readonly Srmmu _walker;
        private readonly bool _mbusMode;
        private uint _control;
        private uint _action;

        // MDIAG registers as two 32-bit halves each: [2n] = bits 63:32, [2n + 1] = bits 31:0.
        private readonly uint[] _breakpoint = new uint[8];

        /// <inheritdoc/>
        public event MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add => _walker.VirtualMemoryAccessed += value;
            remove => _walker.VirtualMemoryAccessed -= value;
        }

        /// <summary>
        /// Creates the MMU over <paramref name="walker"/>, in the reset state.
        /// </summary>
        /// <param name="walker">
        /// The reference MMU that walks the page tables when the MMU is on. This class keeps its
        /// control register's EN and NF bits equal to MCNTL's.
        /// </param>
        /// <param name="mbusMode">
        /// The level of the CCRDY_ pin, which MCNTL.MB shows (page 97): <c>true</c> for a module
        /// with no external cache controller (MBus mode), <c>false</c> for one with an MXCC
        /// (CC mode).
        /// </param>
        public SuperSparcMmu(Srmmu walker, bool mbusMode)
        {
            _walker = walker ?? throw new ArgumentNullException(nameof(walker));
            _mbusMode = mbusMode;
            Reset();
        }

        /// <summary>
        /// The MCNTL register as a load from ASI 4 address 0 returns it.
        /// </summary>
        public uint Control => _control | (_mbusMode ? McntlMbusMode : 0u);

        /// <summary>
        /// <c>true</c> while MCNTL.BT is set: instruction fetches use the boot mode address.
        /// </summary>
        public bool BootMode => (_control & McntlBootMode) != 0;

        /// <summary>
        /// MCNTL.IE (bit 9, page 96): the instruction cache is on.
        /// </summary>
        public bool InstructionCacheEnabled => (_control & McntlInstructionCache) != 0;

        /// <summary>
        /// MCNTL.DE (bit 8, page 96): the data cache is on.
        /// </summary>
        public bool DataCacheEnabled => (_control & McntlDataCache) != 0;

        /// <summary>
        /// MCNTL.SB (bit 10, page 96): the store buffer is on.
        /// </summary>
        public bool StoreBufferEnabled => (_control & McntlStoreBuffer) != 0;

        /// <summary>
        /// MCNTL.AC (bit 15, pages 96-97): an access whose physical address does not come from a
        /// PTE (the MMU off, or the bypass ASIs 0x20 to 0x2F) is cacheable.
        /// </summary>
        public bool AlternateCacheable => (_control & McntlAlternateCacheable) != 0;

        /// <summary>
        /// MCNTL.SE (bit 14, page 97): the caches snoop the bus.
        /// </summary>
        public bool SnoopEnabled => (_control & McntlSnoopEnable) != 0;

        /// <summary>
        /// MCNTL.MB (bit 11, page 97): <c>true</c> in MBus mode, where the data cache copies back
        /// and allocates on a write miss (4.8.1, page 74).
        /// </summary>
        public bool MbusMode => _mbusMode;

        /// <summary>
        /// The reference MMU that does the table walk.
        /// </summary>
        public Srmmu Walker => _walker;

        /// <inheritdoc/>
        /// <remarks>
        /// Table 4-1 (page 53): BT = 1, EN, NF, DE, IE, SB, PE, SE, PSO, PF, AC and TC = 0.
        /// The breakpoint enable and status bits are cleared; values and masks are kept
        /// (page 124: "All breakpoint enable and status bits are cleared at reset. All values
        /// and masks are unchanged through reset").
        /// </remarks>
        public void Reset()
        {
            _walker.Reset();
            _control = McntlBootMode;
            _walker.ControlRegister = 0;
            _breakpoint[(BreakpointControl * 2) + 1] = 0;
            _breakpoint[(BreakpointStatus * 2) + 1] = 0;
            // Table 4-1: ACTION.MIX = 0; page 129: BCIPL, STEN and IEN are cleared at reset.
            _action = 0;
        }

        /// <summary>
        /// A word load from ASI 0x4C: the ACTION register (4.14.4.5, page 129).
        /// </summary>
        /// <returns>
        /// MIX, BCIPL, STEN and IEN in bits 12:0; the reserved bits read 0.
        /// </returns>
        public uint ReadActionRegister()
        {
            return _action;
        }

        /// <summary>
        /// A word store to ASI 0x4C: the ACTION register (4.14.4.5, page 129).
        /// </summary>
        /// <param name="value">
        /// The value stored; bits 31:13 are reserved and not kept.
        /// </param>
        /// <remarks>
        /// See the file comment for what MIX, BCIPL, STEN and IEN do and do not do here.
        /// </remarks>
        public void WriteActionRegister(uint value)
        {
            _action = value & ActionMask;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The translation modes of page 94: an instruction fetch in boot mode, or a load or store
        /// with ASI 8 or 9 (page 55), goes to PA[35:28] = 0xFF, PA[27:0] = VA[27:0]; everything
        /// else follows EN, through the walker.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (UsesBootAddress(kind, sideChannel))
            {
                physicalAddr = BootModeHighNibble | (virtualAddr & BootModeOffsetMask);
                space = BootModeSpace;
                fault = TranslationFault.None;
                return true;
            }
            return _walker.Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);
        }

        /// <summary>
        /// The translation of <see cref="Translate"/>, with the cacheability of Table 4-6
        /// (instruction fetches, page 69) or Table 4-7 (loads and stores, page 75).
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="kind">
        /// Read, write or instruction fetch.
        /// </param>
        /// <param name="asi">
        /// The ASI of the access (0x08 to 0x0B).
        /// </param>
        /// <param name="physicalAddr">
        /// PA bits 31:0.
        /// </param>
        /// <param name="space">
        /// PA bits 35:32.
        /// </param>
        /// <param name="cacheable">
        /// <c>true</c> when the tables make the access cacheable. IE and DE are not looked at
        /// here; a disabled cache is the caller's check.
        /// </param>
        /// <param name="fault">
        /// Why the translation failed, or <see cref="TranslationFault.None"/>.
        /// </param>
        /// <returns>
        /// <c>false</c> when the translation faulted.
        /// </returns>
        /// <remarks>
        /// Table 4-6: a fetch in boot mode is never cached; with the MMU off AC decides; with it on,
        /// the PTE's C bit. Table 4-7: boot mode does not matter to a load or store; with the MMU
        /// off AC decides, with it on the C bit. A load or store with ASI 8 or 9 in boot mode
        /// takes the boot address (page 55), which no PTE gives, so AC decides (page 97: AC
        /// covers "accesses ... for which the physical address is not obtained through a PTE").
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TranslateCacheable(
            uint virtualAddr, AccessKind kind, int asi,
            out uint physicalAddr, out int space, out bool cacheable, out TranslationFault fault)
        {
            if (UsesBootAddress(kind, asi))
            {
                physicalAddr = BootModeHighNibble | (virtualAddr & BootModeOffsetMask);
                space = BootModeSpace;
                cacheable = kind != AccessKind.InstructionFetch && (_control & McntlAlternateCacheable) != 0;
                fault = TranslationFault.None;
                return true;
            }
            if ((_control & McntlEnable) == 0)
            {
                bool ok = _walker.Translate(virtualAddr, kind, asi, out physicalAddr, out space, out fault);
                cacheable = (_control & McntlAlternateCacheable) != 0;
                return ok;
            }
            return _walker.TranslateCacheable(virtualAddr, kind, asi, out physicalAddr, out space, out cacheable, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (UsesBootAddress(kind, sideChannel))
            {
                physicalAddr = BootModeHighNibble | (virtualAddr & BootModeOffsetMask);
                space = BootModeSpace;
                fault = TranslationFault.None;
                return true;
            }
            return _walker.TranslateAtContext(virtualAddr, kind, sideChannel, contextOverride, out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (UsesBootAddress(kind, sideChannel))
            {
                physicalAddr = BootModeHighNibble | (virtualAddr & BootModeOffsetMask);
                space = BootModeSpace;
                fault = TranslationFault.None;
                return true;
            }
            return _walker.TestAddress(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            _walker.Flush(scope, context, virtualAddr);
        }

        /// <summary>
        /// A 32-bit load from ASI 4 (4.11.11, Table 4-9).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address; VA[12:8] selects the register.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// Index 0x13, 0x14 or 0x15 (not built), or an index Table 4-9 does not list, which
        /// takes a data_access_exception on the chip (page 95) that is not raised here.
        /// </exception>
        public uint ReadRegister(uint virtualAddr)
        {
            int index = (int)((virtualAddr >> 8) & 0x1F);
            switch (index)
            {
                case RegControl:
                    return Control;
                case RegContextTablePointer:
                case RegContext:
                case RegFaultStatus:
                case RegFaultAddress:
                    return _walker.ReadControlRegister((uint)index << 8);
                default:
                    throw NotBuilt(virtualAddr, "load");
            }
        }

        /// <summary>
        /// Records the MBus time-out answer (ERROR2) to a read the MMU translated: MFSR.TO, FT 5 and the address (pages 99 to 105 and 199).
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address of the read.
        /// </param>
        /// <param name="kind">
        /// <see cref="AccessKind.Read"/> or <see cref="AccessKind.InstructionFetch"/>.
        /// </param>
        /// <param name="asi">
        /// The ASI of the read.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// MCNTL.NF is set: the load then takes no trap and "will load indeterminate data" (page 65).
        /// </exception>
        public void RecordReadTimeout(uint virtualAddr, AccessKind kind, int asi)
        {
            if (_walker.NoFault)
            {
                throw new NotSupportedException(
                    $"SuperSPARC: a bus time-out on a read of VA 0x{virtualAddr:X8} with MCNTL.NF = 1; the load then gets indeterminate data (Viking manual page 65), which is not modelled.");
            }
            _walker.RecordBusError(virtualAddr, kind, asi, MfsrTimeout);
        }

        /// <summary>
        /// A 32-bit store to ASI 4 (4.11.11, Table 4-9).
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address; VA[12:8] selects the register.
        /// </param>
        /// <param name="value">
        /// The value stored.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Index 0x13, 0x14 or 0x15 (not built), or an index Table 4-9 does not list.
        /// </exception>
        public void WriteRegister(uint virtualAddr, uint value)
        {
            int index = (int)((virtualAddr >> 8) & 0x1F);
            switch (index)
            {
                case RegControl:
                    _control = value & McntlWritable;
                    _walker.WriteControlRegister(0, _control & (McntlEnable | McntlNoFault));
                    return;
                case RegContextTablePointer:
                case RegContext:
                case RegFaultStatus:
                case RegFaultAddress:
                    _walker.WriteControlRegister((uint)index << 8, value);
                    return;
                default:
                    throw NotBuilt(virtualAddr, "store");
            }
        }

        /// <summary>
        /// A 32-bit half of a load from ASI 0x38 (4.14.4.1, Table 4-17).
        /// </summary>
        /// <param name="address">
        /// The address: Addr[9:8] selects the register, bit 2 the low word of the doubleword.
        /// </param>
        /// <returns>
        /// That half of the register.
        /// </returns>
        /// <remarks>
        /// A load of MDIAG_BKS clears it (page 127: "any load ASI from this register will clear
        /// all the bits in this BKS register").
        /// </remarks>
        public uint ReadBreakpointRegister(uint address)
        {
            int slot = BreakpointSlot(address);
            uint value = _breakpoint[slot];
            if ((slot >> 1) == BreakpointStatus)
            {
                _breakpoint[(BreakpointStatus * 2) + 1] = 0;
            }
            return value;
        }

        /// <summary>
        /// A 32-bit half of a store to ASI 0x38 (4.14.4.1, Table 4-17).
        /// </summary>
        /// <param name="address">
        /// The address: Addr[9:8] selects the register, bit 2 the low word of the doubleword.
        /// </param>
        /// <param name="value">
        /// That half of the value.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// A store that switches a breakpoint on: breakpoint matching is not built.
        /// </exception>
        /// <remarks>
        /// BKV and BKM keep bits 35:0, the reserved bits read 0 (page 125); BKC keeps bits 6:0
        /// (page 126); BKS keeps bits 3:0 (page 127).
        /// </remarks>
        public void WriteBreakpointRegister(uint address, uint value)
        {
            int slot = BreakpointSlot(address);
            int register = slot >> 1;
            bool high = (slot & 1) == 0;
            uint kept;
            if (register == BreakpointValue || register == BreakpointMask)
            {
                kept = high ? value & BreakpointAddressHighMask : value;
            }
            else if (register == BreakpointControl)
            {
                kept = high ? 0u : value & BreakpointControlMask;
                if ((kept & BreakpointEnables) != 0)
                {
                    throw new NotSupportedException(
                        $"SuperSPARC ASI 0x38: MDIAG_BKC = 0x{kept:X2} switches a breakpoint on; breakpoint matching is not built (Viking manual 4.14.4.1, page 126).");
                }
            }
            else
            {
                kept = high ? 0u : value & 0xFu;
            }
            _breakpoint[slot] = kept;
        }

        // Boot mode covers instruction fetches and the alternate space references through ASIs
        // 8 and 9 (4.3.4, page 55: "all instruction accesses (and alternate space references
        // through ASIs 0x08 and 0x09) pass their virtual address in physical address bits 27
        // through 0").
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool UsesBootAddress(AccessKind kind, int asi)
        {
            return (_control & McntlBootMode) != 0
                && (kind == AccessKind.InstructionFetch || asi == AsiUserInstruction || asi == AsiSupervisorInstruction);
        }

        // Index into _breakpoint for an ASI 0x38 address.
        private static int BreakpointSlot(uint address)
        {
            if ((address & ~0x304u) != 0)
            {
                throw new NotSupportedException(
                    $"SuperSPARC ASI 0x38 address 0x{address:X8}: Table 4-17 (page 125) lists only Addr[9:8]; other address bits are not described.");
            }
            int register = (int)((address >> 8) & 3);
            return (register * 2) + (int)((address >> 2) & 1);
        }

        private static NotSupportedException NotBuilt(uint virtualAddr, string what)
        {
            return new NotSupportedException(
                $"SuperSPARC ASI 4 {what} at 0x{virtualAddr:X8} (register 0x{(virtualAddr >> 8) & 0x1F:X2}): not built (Viking manual Table 4-9, page 96).");
        }
    }
}
