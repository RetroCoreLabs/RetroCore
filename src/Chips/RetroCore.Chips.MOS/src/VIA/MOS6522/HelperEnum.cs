//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    // No class defintion here, just helper enums and delegates


    /// <summary>
    /// Raised when the 6522 IRQ output line changes state.
    /// True = asserted (an enabled IFR bit is set), false = released.
    /// The host wires this to the CPU interrupt input.
    /// </summary>
    /// <param name="asserted">New state of the IRQ output (logical, not electrical).</param>
    public delegate void Mos6522InterruptChanged(bool asserted);

    /// <summary>
    /// Raised when the VIA drives an output port (Port A or Port B). The mask
    /// reflects the DDR — bits set in the mask are bits actually driven by the
    /// chip; the other bits should be ignored by the consumer.
    /// </summary>
    /// <param name="data">Output Register value the guest wrote.</param>
    /// <param name="mask">Data Direction Register (bits set = output pins).</param>
    public delegate void Mos6522PortOutput(byte data, byte mask);

    /// <summary>
    /// Raised when CA2 or CB2 (in any output mode) toggles state.
    /// </summary>
    /// <param name="state">New logical state of the control line.</param>
    public delegate void Mos6522ControlOutput(bool state);

    /// <summary>
    /// Raised when the shift register completes a full 8-bit serial transfer
    /// out via CB2.
    /// </summary>
    /// <param name="data">Byte clocked out of the shift register.</param>
    public delegate void Mos6522ShiftOutput(byte data);

    /// <summary>
    /// Raised when the guest READS Port A (RA or RA_ALT, real bus access only — not a debug peek).
    /// A peripheral can use this to model a side effect of the read. The 1571's disk gate array, while the
    /// drive CPU is in 2 MHz "acceleration" mode, FORCES the GCR byte-ready on a read of the disk-controller
    /// VIA's Port A (clean-room reference): the automatic byte-ready is held off at 2 MHz and the CPU paces
    /// the read by reading the data port. <paramref name="value"/> is the byte the read will return.
    /// </summary>
    /// <param name="value">The value being returned by this Port A read.</param>
    public delegate void Mos6522PortReadNotify(byte value);


    /// <summary>
    /// Raised by the shift register just before it samples the CB2 input pin on a serial
    /// shift-IN under the VIA's own clock (SR modes 001 / 010). A peripheral that feeds the
    /// VIA serially while the VIA generates the bit clock (a matrix keyboard scanned over the
    /// SR, e.g. the Commodore LCD) subscribes and drives the next data bit onto CB2 via
    /// <see cref="MOS6522VIA.SetCb2Input"/> in the handler — the faithful model of the chip
    /// clocking CB1 out and the device answering on CB2. Fires once per shifted bit; has no
    /// subscribers (and therefore no effect) for VIA users that shift under an external clock
    /// or inject whole bytes.
    /// </summary>
    public delegate void Mos6522ShiftInClock();


    /// <summary>
    /// Register selector for the 6522 VIA — 16 logical registers indexed 0..15.
    /// </summary>
    public enum Register : byte
    {
        /// <summary>
        /// ORB/IRB
        ///
        /// Write: Output Register B
        /// Read: Input register B
        /// </summary>
        [System.ComponentModel.Description("Port B I/O register (ORB write / IRB read). Reading clears CB1/CB2 IFR flags.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        RB,

        /// <summary>
        /// ORA/IRA
        /// Write: Output Register A
        /// Read: Input register A
        /// </summary>
        [System.ComponentModel.Description("Port A I/O register (ORA write / IRA read). Reading clears CA1/CA2 IFR flags.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        RA,

        /// <summary>
        /// DDRB
        ///
        /// Data Direction Register B
        /// </summary>
        [System.ComponentModel.Description("Data Direction Register B (1=output, 0=input).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DDRB,

        /// <summary>
        /// DDRA
        ///
        /// Data Direction Register A
        /// </summary>
        [System.ComponentModel.Description("Data Direction Register A (1=output, 0=input).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DDRA,

        /// <summary>
        /// T1C-L
        ///
        /// Write: Timer 1 Low-Order Latches
        /// Read: Timer 1 Low-Order Counter
        /// </summary>
        [System.ComponentModel.Description("Timer 1 low (read: counter low / write: latch low). Reading clears the Timer 1 IFR flag.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        T1CL,

        /// <summary>
        /// T1C-H
        ///
        /// Timer 1 - High Order Counter
        /// </summary>
        [System.ComponentModel.Description("Timer 1 high (read: counter high / write: latch high + start). Write clears Timer 1 IFR flag.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T1CH,

        /// <summary>
        /// T1L-L
        ///
        /// Timer 1 - Low Order Latches
        /// </summary>
        [System.ComponentModel.Description("Timer 1 latch low-order byte.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T1LL,

        /// <summary>
        /// T1L-L
        ///
        /// Timer 1 - High Order Latches
        /// </summary>
        [System.ComponentModel.Description("Timer 1 latch high-order byte. Write clears Timer 1 IFR flag.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T1LH,

        /// <summary>
        /// T2C-L
        ///
        /// Write: Timer 2 Low-Order Latches
        /// Read: Timer 2 Low-Order Counter
        /// </summary>
        [System.ComponentModel.Description("Timer 2 low (read: counter low / write: latch low). Reading clears the Timer 2 IFR flag.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        T2CL,

        /// <summary>
        /// T2C-H
        ///
        /// Timer 2 - High Order Counter
        /// </summary>
        [System.ComponentModel.Description("Timer 2 high (read: counter high / write: counter high + start). Write clears Timer 2 IFR flag.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        T2CH,

        /// <summary>
        /// SR
        ///
        /// Shift Register
        /// </summary>
        [System.ComponentModel.Description("Shift Register. Reading clears the Shift-Register IFR flag.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SR,

        /// <summary>
        /// ACR
        ///
        /// Auxiliary Control Register
        /// </summary>
        [System.ComponentModel.Description("Auxiliary Control Register — timer modes, shift-register control, port latching.")]
        [ChipRegisterBits(typeof(ACRFlags), Access = RegisterAccess.ReadWrite)]
        ACR,

        /// <summary>
        /// PCR
        ///
        /// Peripheral Control Register
        /// </summary>
        [System.ComponentModel.Description("Peripheral Control Register — CA1/CA2/CB1/CB2 edge and handshake modes.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PCR,

        /// <summary>
        /// IFR
        ///
        /// Interrupt Flag Register
        /// </summary>
        [System.ComponentModel.Description("Interrupt Flag Register — pending interrupt sources (bit 7 = any enabled IRQ).")]
        [ChipRegisterBits(typeof(IrqFlags), Access = RegisterAccess.ReadWrite)]
        IFR,

        /// <summary>
        /// IER
        ///
        /// Interrupt Enable Register
        /// </summary>
        [System.ComponentModel.Description("Interrupt Enable Register — per-source enable mask (write bit 7 sets/clears selected bits).")]
        [ChipRegisterBits(typeof(IrqFlags), Access = RegisterAccess.ReadWrite)]
        IER,

        /// <summary>
        /// Same as RA (register 1) - Except no "handshake"
        /// </summary>
        [System.ComponentModel.Description("Port A I/O register, no handshake — like RA but does NOT clear CA1/CA2 IFR flags.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RA_ALT
    }


    /// <summary>
    /// Irq Flags
    ///
    /// Usedby Interrupt Flag Register (IFR) and Interrupt Enable Register (IER)
    /// </summary>
    [Flags]
    public enum IrqFlags : byte
    {
        /// <summary>
        /// No flags set
        /// </summary>
        NONE = 0,

        /// <summary>
        /// CA2 - Bit 0
        ///
        /// Set by:
        ///		Active transition of the signal on the CA2 pin.
        /// Cleared by:
        ///		Reading or writing the A Port Output Register (ORA) using address 0001.
        /// </summary>
        CA2 = 1 << 0,

        /// <summary>
        /// CA1 - Bit 1
        ///
        /// Set by:
        ///		Active transition of the signal on the CA1 pin.
        /// Cleared by:
        ///		Reading or writing the A Port Output Register (ORA) using address 0001.
        /// </summary>
        CA1 = 1 << 1,

        /// <summary>
        /// Shift Register - Bit 2
        ///
        /// Set by:
        ///		Completion of eight shifts
        /// Cleared by:
        ///		Reading or writing the Shift Register.
        /// </summary>
        ShiftRegister = 1 << 2,

        /// <summary>
        /// CB2 - Bit 3
        ///
        /// Set by:
        ///		Active transition of the signal on the CB2 pin.
        /// Cleared by:
        ///		Reading or writing the B Port Output Register.
        /// </summary>
        CB2 = 1 << 3,

        /// <summary>
        /// CB1 - Bit 4
        ///
        /// Set by:
        ///		Active transition of the signal on the CBl pin.
        /// Cleared by:
        ///		Reading or writing the B Port Output Register.
        /// </summary>
        CB1 = 1 << 4,

        /// <summary>
        /// Timer 2 - Bit 5
        ///
        /// Set by:
        ///		Time-out of Timer 2.
        /// Cleared by:
        ///		Reading T2 low order counter.
        ///		Writing T2 high order counter.
        /// </summary>
        Timer2 = 1 << 5,

        /// <summary>
        /// Timer 1 - Bit 6
        ///
        /// Set by:
        ///		Time-out of Timer 1.
        /// Cleared by:
        ///		Reading Tl low order counter.
        ///		Writing Tl high order latch.
        /// </summary>
        Timer1 = 1 << 6,


        /// <summary>
        /// Bit 7 indicates the status of the IRQ output
        ///
        /// The IFR bit 7 is not a flag. Therefore, this bit is not directly cleared by writing a logic 1 into it.
        /// It can only be cleared by clearing all the flags in the register or by disabling all the active interrupts as discussed in the next section.
        /// </summary>
        IrqBit7 = 1 << 7,

        /// <summary>All real flag bits (CA1/CA2/CB1/CB2/SR/T1/T2) without bit 7.</summary>
        MASK_ALL = CA2 | CA1 | ShiftRegister | CB2 | CB1 | Timer2 | Timer1
    }


    /// <summary>
    /// Auxiliary Control Register Format and Operation
    /// Register $0B (11 decimal)
    /// </summary>
    [Flags]
    public enum ACRFlags
    {
        /// <summary>Port A input latching enable (ACR bit 0).</summary>
        PA = 1 << 0,
        /// <summary>Port B input latching enable (ACR bit 1).</summary>
        PB = 1 << 1,

        #region Shift Register Control (SRC), bits 4:2

        /// <summary>
        /// Shift register Control: Disabled
        /// </summary>
        SRC_DISABLED = 0b000 << 2,

        /// <summary>
        /// Shift register Control: Shift in under control of T2
        /// </summary>
        SRC_ShiftInT2 = 0b001 << 2,
        /// <summary>
        /// Shift register Control: Shift in under control of PHI2
        /// </summary>
        SRC_ShiftInPHI2 = 0b010 << 2,
        /// <summary>
        /// Shift register Control: Shift in under control of external clock
        /// </summary>
        SRC_ShiftInClock = 0b011 << 2,
        /// <summary>
        /// Shift register Control: Shift out free running at T2 rate
        /// </summary>
        SRC_ShiftOutFreeT2 = 0b100 << 2,
        /// <summary>
        /// Shift register Control: Shift out under control of T2
        /// </summary>
        SRC_ShiftOutT2 = 0b101 << 2,
        /// <summary>
        /// Shift register Control: Shift out under control of PHI2
        /// </summary>
        SRC_ShiftOutPHI2 = 0b110 << 2,
        /// <summary>
        /// Shift register Control: Shift out under control of external clock
        /// </summary>
        SRC_ShiftOutClock = 0b111 << 2,

        #endregion Shift Register Control (SRC), bits 4:2

        /// <summary>
        /// T2 Timer Control
        /// 0 = Timed Interrupt
        /// </summary>
        T2_TimerControl = 1 << 5,

        #region T1 Timer Control (T1C), bits 7:6

        /// <summary>
        /// Timed interrupt each time T1 is loaded
        /// PB7: Disabled
        /// </summary>
        T1C_Timed = 0b00 << 6,

        /// <summary>
        /// Continuous interrupts
        /// PB7: Disabled
        /// </summary>
        T1C_Continiuous = 0b01 << 6,

        /// <summary>
        /// Timed interrupt each time T1 is loaded
        /// PB7: One shot output
        /// </summary>
        T1C_OneShotOutput = 0b10 << 6,

        /// <summary>
        /// Continuous interrupts
        /// PB7: Square wave output
        /// </summary>
        T1C_SquareWaveOutput = 0b11 << 6,

        #endregion T1 Timer Control (T1C), bits 7:6

        /// <summary>Mask covering the SRC field (bits 4:2).</summary>
        SRC_MASK = 0b111 << 2,
    }
}
