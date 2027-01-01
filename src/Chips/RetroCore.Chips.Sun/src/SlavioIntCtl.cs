//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from QEMU:
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/intc/slavio_intctl.c
//   (c) 2003-2005 Fabrice Bellard, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;

namespace RetroCore.Chips.Sun
{
    /*
        Sun-4m SLAVIO interrupt controller.

        Two register blocks live in physical memory:

          Per-CPU intreg @ 0x71E00000 + 0x1000 * cpuNum
            +0x00 read   pending IRQs for this CPU (soft IRQs + INT15 + TIMER
                          + cache of master pending bits routed to this CPU's PIL)
            +0x04 write  clear softint / INT15 bits (1 bit = clear)
            +0x08 write  set softint bits

          Master intregm @ 0x71E10000
            +0x00 read   master pending register (bits 0..31 = IRQ sources)
                          minus MASTER_DISABLE bit
            +0x04 read   master disabled register
            +0x04 write  clear bits in disabled (enable IRQ sources)
            +0x08 write  set bits in disabled (mask IRQ sources)
            +0x10 read   target-CPU mask (which CPU receives hard IRQs)
            +0x10 write  set target-CPU mask

        Each pending bit in the master register maps to a SPARC IPL through
        the 32-entry level table below. The NCR89C105 data sheet (Figure 6-11
        System Interrupt Pending Register, Table 6-24 Interrupt Level
        Assignments) gives:

            bits  7..13 = SBus levels 1..7      -> IPL 2, 3, 5, 7, 9, 11, 13
            bit 14 = keyboard/mouse (K)         -> IPL 12
            bit 15 = serial ports (S)           -> IPL 12
            bit 16 = Ethernet (E)               -> IPL 6
            bit 18 = SCSI (SC)                  -> IPL 4
            bit 19 = system counter/timer (T)   -> IPL 10
            bit 20 = video (V, SuperSPARC mode) -> IPL 8
            bit 22 = floppy (F)                 -> IPL 11
            bit 29 = MBus-to-SBus bridge (I, SuperSPARC mode)   -> IPL 15
            bit 28 = ECC memory controller (M, SuperSPARC mode) -> IPL 15
            bit 30 = module error (ME)          -> IPL 15
            bit 31 = MA, mask all (write 1 to the mask set register)

        The processor counter (IPL 14) does not go through the master register:
        it is a per-CPU input, bit 14 of the processor pending register.

        The processor interrupt pending register (Figure 6-8) holds
        SOFTINT[15:1] in bits 31:17 and HARDINT[15:1] in bits 15:1 - one bit per
        level that a hardware source is requesting.

        Single-CPU bring-up: emulates one per-CPU block (cpuNum = 0). Adding
        MAX_CPUS > 1 is a follow-up for SS10 / SS20 multi-CPU support; the
        current API leaves room for that without breaking single-CPU clients.
    */

    /// <summary>
    /// Sun-4m SLAVIO interrupt controller. 32 IRQ sources funnel through a
    /// master pending register and route to a target CPU's PIL based on a
    /// 32-entry IRQ-bit → IPL lookup. Single-CPU implementation; multi-CPU
    /// support is a clean extension.
    /// </summary>
    public sealed class SlavioIntCtl
    {
        // ── Register constants ──────────────────────────────────────────────
        private const uint MasterDisable = 0x80000000u;

        /// <summary>
        /// The bits the mask register of the NCR89C105 holds: its defined mask fields.
        /// </summary>
        public const uint Ncr89C105MaskBits = ~0x0FA2007Fu;

        /// <summary>
        /// The bits the mask register of the SPARCstation 10 and 20 holds.
        /// </summary>
        /// <remarks>
        /// The power-on test of their boot PROM (OBP 2.25, offset 0xD338) sets every bit it can and
        /// expects 0xF87FFFFF back.
        /// </remarks>
        public const uint SuperSparcBoardMaskBits = 0xF87F_FFFFu;

        private readonly uint _maskBits;
        private const uint CpuSoftIrqMask = 0xFFFE0000u;    // bits 17:31 = soft IRQs (one per PIL)
        private const uint CpuIrqInt15In = 1u << 15;
        private const uint CpuIrqTimerIn = 1u << 14;

        // Master IRQ source bit → SPARC IPL. Bits 7..22 and 30 match the NCR89C105
        // data sheet (Figure 6-11 and Table 6-24). The data sheet calls bits 0..6,
        // 17, 21 and 23..29 reserved; the levels given for them here are not in the
        // document, and no Sun-4m source drives them.
        private static readonly byte[] s_intbitToLevel = new byte[32]
        {
             2,  3,  5,  7,  9, 11, 13,  2,    // 0..7
             3,  5,  7,  9, 11, 13, 12, 12,    // 8..15
             6, 13,  4, 10,  8,  9, 11,  0,    // 16..23
             0,  0,  0, 15, 15, 15, 15,  0,    // 24..31
        };

        /// <summary>Master pending register — bit N is set when IRQ source N is asserted.</summary>
        public uint MasterPending;

        /// <summary>Master disable register — bits set here mask IRQ sources from reaching the CPU.</summary>
        public uint MasterDisabled;

        /// <summary>Target CPU register — bit N set means CPU N receives hard IRQs (single-CPU = 0x1).</summary>
        public uint TargetCpu;

        /// <summary>Per-CPU pending cache (CPU 0). Soft IRQs in bits 17..31, INT15 at bit 15, TIMER at bit 14.</summary>
        public uint Cpu0Pending;

        /// <summary>Human-readable name for trace / debugger UIs.</summary>
        public string Name { get; set; } = "SlavioIntCtl";

        // ── Events ──────────────────────────────────────────────────────

        /// <summary>Named delegate raised when the CPU's effective IPL changes. The machine drives <c>SPARCCpu.RaiseInterrupt</c> from this.</summary>
        public delegate void IplChangedHandler(int ipl);

        /// <summary>Fires whenever the highest pending PIL on CPU 0 changes. <c>ipl == 0</c> means no IRQ pending.</summary>
        public event IplChangedHandler? OnIplChanged;

        private int _lastIpl;

        /// <summary>
        /// Creates the interrupt controller of the NCR89C105, all registers as after a reset.
        /// </summary>
        public SlavioIntCtl()
            : this(Ncr89C105MaskBits)
        {
        }

        /// <summary>
        /// Creates an interrupt controller whose mask register holds other bits.
        /// </summary>
        /// <param name="maskBits">
        /// The bits of the mask register that hold what is written, Mask All (31) among them.
        /// </param>
        public SlavioIntCtl(uint maskBits)
        {
            _maskBits = maskBits;
            Reset();
        }

        /// <summary>Hardware reset — every mask bit set (Mask All and each source), pending cleared, no target. Fires <see cref="OnIplChanged"/>(0) if any IRQ was pending so downstream subscribers (the SPARC CPU's pending-IRQ slot) drop their state.</summary>
        public void Reset()
        {
            MasterPending = 0;
            // "All pending interrupts are cleared, and all mask bits are set upon system
            // reset" (NCR89C105, System Interrupt Target Mask Register). _maskBits is
            // exactly the defined mask fields, Mask All (bit 31) included.
            MasterDisabled = _maskBits;
            TargetCpu = 0;
            Cpu0Pending = 0;
            // Leave _lastIpl as-is so RecomputeIpl can detect a non-zero → 0
            // transition and fire OnIplChanged(0). Subscribers (e.g. the
            // SPARC CPU's ClearInterrupt path) need that edge to drop the
            // pending IRQ they were holding.
            RecomputeIpl();
        }

        // ── IRQ-source inputs ───────────────────────────────────────────

        /// <summary>
        /// Assert or deassert IRQ source <paramref name="irq"/> (0..31) on the
        /// master pending register. Recomputes the target CPU's effective IPL
        /// and fires <see cref="OnIplChanged"/> if it changed.
        /// </summary>
        public void SetIrq(int irq, bool asserted)
        {
            if ((uint)irq >= 32) return;
            if (s_intbitToLevel[irq] == 0) return;     // unused bit — no PIL assignment

            uint mask = 1u << irq;
            if (asserted)
            {
                bool wasUp = (MasterPending & mask) != 0;
                MasterPending |= mask;
                // Level 15 is held from the moment the line goes up until IC clears it or the line
                // drops. That a line staying up does not set it again after IC is inferred: the
                // SPARCstation 4 PROM's level 15 handler could not finish otherwise.
                if (s_intbitToLevel[irq] == 15 && !wasUp)
                {
                    Cpu0Pending |= 1u << 15;
                }
            }
            else
            {
                MasterPending &= ~mask;
                if (s_intbitToLevel[irq] == 15)
                {
                    Cpu0Pending &= ~(1u << 15);
                }
            }
            RecomputeIpl();
        }

        /// <summary>Per-CPU timer interrupt input — sets bit 14 of the per-CPU pending register.</summary>
        public void SetTimerIrq(bool asserted)
        {
            if (asserted) Cpu0Pending |= CpuIrqTimerIn;
            else Cpu0Pending &= ~CpuIrqTimerIn;
            RecomputeIpl();
        }

        // ── Register-window access (machine-level dispatcher) ───────────

        /// <summary>
        /// Read the per-CPU register block. Offset 0 is the processor interrupt pending register.
        /// </summary>
        /// <remarks>
        /// The pending register (NCR89C105 Figure 6-8) holds SOFTINT[15:1] in bits 31:17 and
        /// HARDINT[15:1] in bits 15:1: one bit for every level a hardware source is
        /// requesting from this CPU. Those are the master sources that are pending and not
        /// masked, the processor counter at level 14, and level 15.
        /// </remarks>
        /// <param name="offset">
        /// Byte offset within the per-CPU block.
        /// </param>
        /// <returns>
        /// The register value; the pseudo-registers at offsets 4 and 8 are write only and read 0.
        /// </returns>
        public uint ReadCpuRegister(uint offset)
        {
            int idx = (int)(offset >> 2);
            return idx switch
            {
                0 => (Cpu0Pending & CpuSoftIrqMask) | ComputeHardLevels(),
                _ => 0,
            };
        }

        /// <summary>Write the per-CPU intreg register. Offset 4 = clear soft IRQs / INT15; offset 8 = set soft IRQs.</summary>
        public void WriteCpuRegister(uint offset, uint value)
        {
            int idx = (int)(offset >> 2);
            switch (idx)
            {
                case 1:  // clear softints / INT15
                    Cpu0Pending &= ~(value & (CpuSoftIrqMask | CpuIrqInt15In));
                    RecomputeIpl();
                    break;
                case 2:  // set softints
                    Cpu0Pending |= value & CpuSoftIrqMask;
                    RecomputeIpl();
                    break;
                default:
                    break;
            }
        }

        /// <summary>Read the master register block.</summary>
        public uint ReadMasterRegister(uint offset)
        {
            int idx = (int)(offset >> 2);
            return idx switch
            {
                0 => MasterPending & ~MasterDisable,
                1 => MasterDisabled & _maskBits,
                4 => TargetCpu,
                _ => 0,
            };
        }

        /// <summary>Write the master register block. Idx 2 = clear-disable (enable), idx 3 = set-disable (mask), idx 4 = target-CPU select.</summary>
        public void WriteMasterRegister(uint offset, uint value)
        {
            int idx = (int)(offset >> 2);
            switch (idx)
            {
                case 2:  // clear disabled — enables IRQ sources
                    MasterDisabled &= ~(value & _maskBits);
                    RecomputeIpl();
                    break;
                case 3:  // set disabled — masks IRQ sources
                    MasterDisabled |= value & _maskBits;
                    RecomputeIpl();
                    break;
                case 4:  // target CPU
                    TargetCpu = value & 0xFu;            // up to 16 CPUs
                    RecomputeIpl();
                    break;
                default:
                    break;
            }
        }

        // ── Internal: PIL computation + event fan-out ───────────────────

        /// <summary>
        /// The levels hardware sources are requesting, as HARDINT bits (bit N = level N).
        /// </summary>
        /// <remarks>
        /// Mask All (bit 31 of the mask register) holds back every hardware level,
        /// level 15 and the processor counter included. Soft interrupts are not hardware
        /// levels and are not affected by it.
        /// </remarks>
        private uint ComputeHardLevels()
        {
            if ((MasterDisabled & MasterDisable) != 0) return 0;

            uint levels = 0;
            uint masterEffective = MasterPending & ~MasterDisabled;
            for (int j = 0; j < 32; j++)
            {
                if (((masterEffective >> j) & 1u) != 0)
                {
                    byte level = s_intbitToLevel[j];
                    // Level 15 comes from its held bit below: IC clears it while the line is up.
                    if (level != 0 && level != 15) levels |= 1u << level;
                }
            }

            // Level 15 and the processor counter (level 14) are per-CPU inputs.
            levels |= Cpu0Pending & (CpuIrqInt15In | CpuIrqTimerIn);
            return levels;
        }

        private void RecomputeIpl()
        {
            int newIpl = ComputeCurrentIpl();
            if (newIpl != _lastIpl)
            {
                _lastIpl = newIpl;
                OnIplChanged?.Invoke(newIpl);
            }
        }

        /// <summary>Returns the highest PIL pending on CPU 0 (1..15) or 0 if none.</summary>
        public int ComputeCurrentIpl()
        {
            uint pilPending = ComputeHardLevels();

            // Soft IRQs: bit (16 + pil) in Cpu0Pending → pil pending.
            pilPending |= (Cpu0Pending & CpuSoftIrqMask) >> 16;

            // Return the highest set bit (== highest PIL).
            for (int pil = 15; pil > 0; pil--)
            {
                if (((pilPending >> pil) & 1u) != 0) return pil;
            }
            return 0;
        }
    }
}
