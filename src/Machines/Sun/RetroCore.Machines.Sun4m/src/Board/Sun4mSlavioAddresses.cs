//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// Where a board puts the registers and devices of its SLAVIO I/O chip (<see cref="Sun4mSlavio"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>Why the addresses are a setting</b></para>
    /// The registers behave the same on every Sun-4m board (the interrupt controller, the
    /// counter/timers and the auxiliary register have the bit layout of NetBSD
    /// <c>sys/arch/sparc/sparc/intreg.h</c>, <c>timerreg.h</c> and <c>auxreg.h</c>, which the
    /// NCR89C105 manual also gives), but the chip on the SPARCstation 10 and 20 decodes them at
    /// other offsets than the NCR89C105 of the LX, SS4 and SS5. Each board passes its own map.
    /// <para><b>Devices a board does not have</b></para>
    /// A register that is null here is not put on the bus, so an access to where it would be
    /// stops the run like any other address nothing is built at.
    /// </remarks>
    public sealed class Sun4mSlavioAddresses
    {
        /// <summary>
        /// The keyboard / mouse SCC.
        /// </summary>
        public required uint SccKeyboard { get; init; }

        /// <summary>
        /// The serial port SCC: channel A is ttya, channel B is ttyb.
        /// </summary>
        public required uint SccSerial { get; init; }

        /// <summary>
        /// The NVRAM and clock (MK48T08).
        /// </summary>
        public required uint Nvram { get; init; }

        /// <summary>
        /// The 82077 floppy controller core.
        /// </summary>
        public required uint Floppy { get; init; }

        /// <summary>
        /// The SLAVIO configuration register, or null when the board has none.
        /// </summary>
        public required uint? Config { get; init; }

        /// <summary>
        /// Auxiliary register I (LED, floppy terminal count, density sense).
        /// </summary>
        public required uint Aux1 { get; init; }

        /// <summary>
        /// Auxiliary register II (power off, power-fail interrupt), or null when not known for the board.
        /// </summary>
        public required uint? Aux2 { get; init; }

        /// <summary>
        /// The diagnostic message register, or null when the board has none.
        /// </summary>
        public required uint? Diag { get; init; }

        /// <summary>
        /// The modem register, or null when the board has none.
        /// </summary>
        public required uint? Modem { get; init; }

        /// <summary>
        /// The counter/timer of processor 0.
        /// </summary>
        public required uint ProcessorCounter { get; init; }

        /// <summary>
        /// How many processors the board has a counter/timer and interrupt registers for, one set
        /// every 0x1000 from <see cref="ProcessorCounter"/> and <see cref="ProcessorInterrupt"/>.
        /// </summary>
        public int ProcessorCount { get; init; } = 1;

        /// <summary>
        /// The system counter/timer.
        /// </summary>
        public required uint SystemCounter { get; init; }

        /// <summary>
        /// The interrupt registers of processor 0.
        /// </summary>
        public required uint ProcessorInterrupt { get; init; }

        /// <summary>
        /// The bits the system interrupt mask register holds.
        /// </summary>
        public uint InterruptMaskBits { get; init; } = RetroCore.Chips.Sun.SlavioIntCtl.Ncr89C105MaskBits;

        /// <summary>
        /// The system (master) interrupt registers.
        /// </summary>
        public required uint SystemInterrupt { get; init; }

        /// <summary>
        /// The system control / status register (the software reset).
        /// </summary>
        public required uint SystemControl { get; init; }

        /// <summary>
        /// The NCR89C105 in SBus slot 4 of the SPARCstation LX, SS4 and SS5, from 0x70000000.
        /// </summary>
        /// <remarks>
        /// SPARCclassic Engine OEM Technical Manual Part One, Figures 6-2 to 6-4, and the NCR89C105
        /// chip address map (see <see cref="RetroCore.Chips.Sun.Sun4mBus.Ncr89C105AddressMap"/>);
        /// the SS5 PROM's fourth instruction reads the system control register at 0x71F00000.
        /// </remarks>
        public static Sun4mSlavioAddresses SlotFour { get; } = new Sun4mSlavioAddresses
        {
            SccKeyboard = 0x7100_0000u,
            SccSerial = 0x7110_0000u,
            Nvram = 0x7120_0000u,
            Floppy = 0x7140_0000u,
            Config = 0x7180_0000u,
            Aux1 = 0x7190_0000u,
            Aux2 = 0x7191_0000u,
            Diag = 0x71A0_0000u,
            Modem = 0x71B0_0000u,
            ProcessorCounter = 0x71D0_0000u,
            SystemCounter = 0x71D1_0000u,
            ProcessorInterrupt = 0x71E0_0000u,
            SystemInterrupt = 0x71E1_0000u,
            SystemControl = 0x71F0_0000u,
        };

        /// <summary>
        /// The on-board I/O of the SPARCstation 10 and 20: the OpenBoot "obio" space at
        /// PA 0xF_F0000000 (the addresses here are PA[31:0] in space 0xF).
        /// </summary>
        /// <remarks>
        /// <para>No Sun document for this board map has been found. The offsets are the reg
        /// properties of the obio nodes in the SS10 and SS20 prtconfs of the kernel.org prtconfs
        /// tree (git.kernel.org davem/prtconfs.git, files ss10 and ss20): zs 0x0 and 0x100000,
        /// eeprom (mk48t08) 0x200000, counter 0x300000 (processors at 0x1000 apart) and 0x310000
        /// (system), interrupt 0x400000 and 0x410000, SUNW,fdtwo 0x700000, auxio 0x800000. A real
        /// SS10 NetBSD 1.2 boot log (port-sparc, 31 January 1997) puts obio offset 0 at PA
        /// 0xF_F0000000: "zs0 at obio0 addr 0xf1100000", "timer0 at obio0 addr 0xf1300000",
        /// "fdc0 at obio0 addr 0xf1700000 ... chip 82077", "auxreg0 at obio0 addr 0xf1800000".</para>
        /// <para>The system control register at 0xF1F00000 is where both PROMs read it (PROM offset
        /// 0x263CC); it has no node in the device tree. The board has no configuration, diagnostic
        /// or modem register in its device tree, so none is built. The "power" node at 0xA01000
        /// (reg size 1, in both prtconfs) is the 89C105's auxiliary register II, the power down
        /// control register: Linux arch/sparc/kernel/auxio_32.c drives the obio "power" node as
        /// "sun4m power control register (AUXIO2)" with power off bit 0, clear power fail bit 1
        /// and power fail detect bit 5 (auxio_32.h), the bits of the 89C105 manual's Aux2
        /// register (Figure 6-22, page 6-47). Both PROMs read it at PROM offset 0x3F5E8.</para>
        /// </remarks>
        public static Sun4mSlavioAddresses Ss10Ss20Obio { get; } = new Sun4mSlavioAddresses
        {
            SccKeyboard = 0xF100_0000u,
            SccSerial = 0xF110_0000u,
            Nvram = 0xF120_0000u,
            Floppy = 0xF170_0000u,
            Config = null,
            Aux1 = 0xF180_0000u,
            Aux2 = 0xF1A0_1000u,
            Diag = null,
            Modem = null,
            ProcessorCounter = 0xF130_0000u,
            // The counter node's reg lists 0x300000, 0x301000, 0x302000 and 0x303000 in both
            // prtconfs, the one of the SS20 with a single processor too: the counters are the
            // board's, not the processor module's. The PROMs' level 15 handler clears the interrupt
            // registers of all four (offset 0x5758).
            ProcessorCount = 4,
            SystemCounter = 0xF131_0000u,
            ProcessorInterrupt = 0xF140_0000u,
            InterruptMaskBits = RetroCore.Chips.Sun.SlavioIntCtl.SuperSparcBoardMaskBits,
            SystemInterrupt = 0xF141_0000u,
            SystemControl = 0xF1F0_0000u,
        };
    }
}
