//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    // No class definition here, just helper enums and delegates for the 6526 CIA.

    /// <summary>
    /// Identifies which of the two parallel ports an event refers to.
    /// </summary>
    public enum PortType
    {
        /// <summary>Port A (PRA / DDRA).</summary>
        PORT_A,

        /// <summary>Port B (PRB / DDRB).</summary>
        PORT_B
    }

    /// <summary>
    /// Silicon revision / family selector. The 6526 and the later 8521 (HMOS-II)
    /// differ in a handful of timing edge cases; the 8520 is the Amiga variant.
    /// Only the register-compatible behaviour is modelled today; the value is kept
    /// so a machine can record which part it fitted.
    /// </summary>
    public enum DeviceType
    {
        /// <summary>6526 CIA revision 1.</summary>
        CIA6526R1,

        /// <summary>6526 CIA revision 2.</summary>
        CIA6526R2,

        /// <summary>8520 CIA (Amiga).</summary>
        CIA8520
    }

    /// <summary>
    /// Raised when the CIA IRQ output line changes state. True = asserted (an
    /// enabled ICR flag is set), false = released. The host wires this to the CPU
    /// interrupt input — in the C64, CIA #1 drives IRQ and CIA #2 drives NMI, so
    /// the machine decides which CPU line each instance connects to.
    /// </summary>
    /// <param name="asserted">New state of the IRQ output (logical, not electrical).</param>
    public delegate void CiaInterruptChanged(bool asserted);

    /// <summary>
    /// Raised when the guest writes a parallel port output register (PRA/PRB).
    /// The consumer should honour the data-direction register for the port when
    /// interpreting which bits are actually driven.
    /// </summary>
    /// <param name="port">Which port produced the output.</param>
    /// <param name="value">The output register value the guest wrote.</param>
    public delegate void CiaPortWrite(PortType port, byte value);

    /// <summary>
    /// Pull-style input hook fired when the guest reads a parallel port. The host
    /// supplies the external pin levels via <paramref name="value"/> (initialised
    /// to <c>0xFF</c>, i.e. all pulled high). Read-time resolution is required for
    /// the C64 keyboard matrix, where the value read on PRB depends on what the
    /// guest is currently driving on PRA.
    /// </summary>
    /// <param name="port">Which port is being read.</param>
    /// <param name="value">External pin levels; the handler overwrites as needed.</param>
    public delegate void CiaPortRead(PortType port, ref byte value);

    /// <summary>
    /// Debug/trace hook fired after any CIA register read resolves. Observes exactly which registers a
    /// guest routine reads (and the byte returned) without altering behaviour.
    /// </summary>
    /// <param name="register">The 0-15 register offset that was read.</param>
    /// <param name="value">The byte the guest received.</param>
    public delegate void CiaRegisterRead(byte register, byte value);

    /// <summary>
    /// Raised when the serial shift register has clocked a complete byte OUT over
    /// the SP pin (CRA bit 6 = 1, output mode). Convenience for higher-level
    /// (byte-at-a-time) consumers such as the HLE IEC bus.
    /// </summary>
    /// <param name="data">The byte that was shifted out (MSB first on the wire).</param>
    public delegate void CiaSerialByteSent(byte data);

    /// <summary>
    /// Raised when the serial shift register has clocked a complete byte IN over the SP pin
    /// (CRA bit 6 = 0, input mode — eight CNT rising edges), i.e. the moment the SP interrupt flag
    /// (ICR bit 3) is raised. Used for diagnostics/debugging of the C128 burst fast-serial RECEIVE
    /// path (the drive receiving the host's capability byte). Mirrors <see cref="CiaSerialByteSent"/>.
    /// </summary>
    /// <param name="data">The byte that was shifted in (MSB first on the wire).</param>
    public delegate void CiaSerialByteReceived(byte data);

    /// <summary>
    /// Raised when the CIA drives one of its serial-related output pins (CNT clock
    /// in serial-output mode, or SP data). Used by bit-level consumers such as the
    /// C128 burst-mode fast-serial path (SP ↔ IEC DATA, CNT ↔ IEC SRQ).
    /// </summary>
    /// <param name="state">New logical level of the pin.</param>
    public delegate void CiaLineOutput(bool state);

    /// <summary>
    /// Register selector for the 6526 CIA — 16 logical registers indexed 0..15.
    /// </summary>
    /// <remarks>
    /// Address layout (CIA #1 at $DC00, CIA #2 at $DD00 in the C64):
    ///  - <c>0x00</c> PRA / <c>0x01</c> PRB — peripheral data registers.
    ///  - <c>0x02</c> DDRA / <c>0x03</c> DDRB — data direction registers.
    ///  - <c>0x04</c>..<c>0x07</c> — Timer A/B low and high bytes.
    ///  - <c>0x08</c>..<c>0x0B</c> — time-of-day clock (tenths, seconds, minutes, hours).
    ///  - <c>0x0C</c> SDR — serial data register.
    ///  - <c>0x0D</c> ICR — interrupt control register.
    ///  - <c>0x0E</c> CRA / <c>0x0F</c> CRB — control registers.
    /// </remarks>
    public enum Register : byte
    {
        /// <summary>Port A data register (PRA).</summary>
        [Description("Port A data register. Read returns (input &amp; ~DDRA) | (latch &amp; DDRA).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PRA = 0x00,

        /// <summary>Port B data register (PRB). Read merges the PB6/PB7 timer outputs.</summary>
        [Description("Port B data register. Read merges Timer A/B output onto PB6/PB7 when enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PRB = 0x01,

        /// <summary>Port A data direction register (DDRA).</summary>
        [Description("Port A data direction register (1 = output, 0 = input).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DDRA = 0x02,

        /// <summary>Port B data direction register (DDRB).</summary>
        [Description("Port B data direction register (1 = output, 0 = input).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DDRB = 0x03,

        /// <summary>Timer A low byte (read: counter low / write: latch low).</summary>
        [Description("Timer A low byte — read: live counter low; write: latch low.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TALO = 0x04,

        /// <summary>Timer A high byte (read: counter high / write: latch high, loads if stopped).</summary>
        [Description("Timer A high byte — read: live counter high; write: latch high (loads counter if stopped).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TAHI = 0x05,

        /// <summary>Timer B low byte (read: counter low / write: latch low).</summary>
        [Description("Timer B low byte — read: live counter low; write: latch low.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBLO = 0x06,

        /// <summary>Timer B high byte (read: counter high / write: latch high, loads if stopped).</summary>
        [Description("Timer B high byte — read: live counter high; write: latch high (loads counter if stopped).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TBHI = 0x07,

        /// <summary>Time-of-day tenths-of-seconds register (BCD). Reading restarts a latched readout.</summary>
        [Description("TOD 1/10 seconds (BCD). Reading clears the read-latch armed by a TODHR read.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        TOD10TH = 0x08,

        /// <summary>Time-of-day seconds register (BCD).</summary>
        [Description("TOD seconds (BCD).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TODSEC = 0x09,

        /// <summary>Time-of-day minutes register (BCD).</summary>
        [Description("TOD minutes (BCD).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TODMIN = 0x0A,

        /// <summary>Time-of-day hours register (BCD + AM/PM in bit 7). Reading latches the whole TOD.</summary>
        [Description("TOD hours (BCD, bit 7 = PM). Reading latches the whole time until TOD10TH is read.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        TODHR = 0x0B,

        /// <summary>Serial data register (SDR) — read last received byte / write byte to transmit.</summary>
        [Description("Serial shift register. Write queues a byte for output; read returns the last byte shifted in.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SDR = 0x0C,

        /// <summary>Interrupt control register (ICR). Reading clears all flags and de-asserts IRQ.</summary>
        [Description("Interrupt control register. Read returns + clears pending flags; write sets/clears the mask.")]
        [ChipRegisterBits(typeof(IcrFlags), Access = RegisterAccess.ReadHasSideEffects)]
        ICR = 0x0D,

        /// <summary>Control register A (CRA) — Timer A control, serial direction, TOD rate.</summary>
        [Description("Control register A — Timer A start/mode, serial port direction, TOD 50/60 Hz.")]
        [ChipRegisterBits(typeof(CraFlags), Access = RegisterAccess.ReadWrite)]
        CRA = 0x0E,

        /// <summary>Control register B (CRB) — Timer B control, TOD alarm select.</summary>
        [Description("Control register B — Timer B start/mode/input select, TOD alarm-set.")]
        [ChipRegisterBits(typeof(CrbFlags), Access = RegisterAccess.ReadWrite)]
        CRB = 0x0F
    }

    /// <summary>
    /// Interrupt control register (ICR, register 13) flag bits. Used for both the
    /// data register (read) and the mask register (write).
    /// </summary>
    [Flags]
    public enum IcrFlags : byte
    {
        /// <summary>No flags.</summary>
        NONE = 0,

        /// <summary>Bit 0 — Timer A underflow.</summary>
        TA = 1 << 0,

        /// <summary>Bit 1 — Timer B underflow.</summary>
        TB = 1 << 1,

        /// <summary>Bit 2 — Time-of-day alarm match.</summary>
        ALRM = 1 << 2,

        /// <summary>Bit 3 — serial port: 8 bits shifted in or out.</summary>
        SP = 1 << 3,

        /// <summary>Bit 4 — negative edge on the FLAG pin.</summary>
        FLG = 1 << 4,

        /// <summary>Bit 7 — set when any enabled interrupt source is active (read only).</summary>
        IR = 1 << 7,

        /// <summary>All five real source bits (TA/TB/ALRM/SP/FLG), without bit 7.</summary>
        MASK_ALL = TA | TB | ALRM | SP | FLG
    }

    /// <summary>
    /// Control register A (CRA, register 14) bit definitions.
    /// </summary>
    [Flags]
    public enum CraFlags : byte
    {
        /// <summary>Bit 0 — start Timer A (1 = running).</summary>
        START = 1 << 0,

        /// <summary>Bit 1 — Timer A output appears on PB6.</summary>
        PBON = 1 << 1,

        /// <summary>Bit 2 — PB6 output mode (0 = pulse, 1 = toggle).</summary>
        OUTMODE = 1 << 2,

        /// <summary>Bit 3 — Timer A run mode (0 = continuous, 1 = one-shot).</summary>
        RUNMODE = 1 << 3,

        /// <summary>Bit 4 — force load Timer A from latch (strobe, always reads 0).</summary>
        LOAD = 1 << 4,

        /// <summary>Bit 5 — Timer A input (0 = count φ2 cycles, 1 = count CNT positive edges).</summary>
        INMODE = 1 << 5,

        /// <summary>Bit 6 — serial port direction (0 = input, 1 = output).</summary>
        SPMODE = 1 << 6,

        /// <summary>Bit 7 — TOD clock rate (0 = 60 Hz, 1 = 50 Hz).</summary>
        TODIN = 1 << 7
    }

    /// <summary>
    /// Control register B (CRB, register 15) bit definitions.
    /// </summary>
    [Flags]
    public enum CrbFlags : byte
    {
        /// <summary>Bit 0 — start Timer B (1 = running).</summary>
        START = 1 << 0,

        /// <summary>Bit 1 — Timer B output appears on PB7.</summary>
        PBON = 1 << 1,

        /// <summary>Bit 2 — PB7 output mode (0 = pulse, 1 = toggle).</summary>
        OUTMODE = 1 << 2,

        /// <summary>Bit 3 — Timer B run mode (0 = continuous, 1 = one-shot).</summary>
        RUNMODE = 1 << 3,

        /// <summary>Bit 4 — force load Timer B from latch (strobe, always reads 0).</summary>
        LOAD = 1 << 4,

        /// <summary>Bit 5 — Timer B input select bit 0.</summary>
        INMODE0 = 1 << 5,

        /// <summary>Bit 6 — Timer B input select bit 1.</summary>
        INMODE1 = 1 << 6,

        /// <summary>Bit 7 — TOD register writes set the alarm instead of the clock.</summary>
        ALARM = 1 << 7
    }
}
