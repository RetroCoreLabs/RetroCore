//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

/*
 * MC6850 Emulation - Incomplete Features
 * --------------------------------------
 * The following features are NOT yet implemented in this C# emulation:
 *
 * 1. Transmit Data Register/Output Shift Register separation:
 *    - Without ClockedTransmit: no two-stage transmit pipeline; data is transmitted immediately
 *      and TDRE comes back only on the next status read.
 *    - With ClockedTransmit: the two stages and the TDRE timing run on TxCLK, either the edges
 *      given to SetExternalClock or the scheduler's clocks (see the ClockedTransmit property).
 *
 * 2. Break and RTS output:
 *    - No emulation of break condition (TX forced low) or RTS output pin.
 *    - No events or state for these signals.
 *
 * 3. Parity/Framing Error Simulation:
 *    - FE/PE bits can be set manually, but are not simulated based on data or word select settings.
 *
 * 4. Timing/Clock Division:
 *    - The receiver has no timing: received bytes are taken as they are handed in.
 *    - The transmitter divides TxCLK by 1, 16 or 64 only with ClockedTransmit.
 *
 * 5. Transmit buffer:
 *    - The transmit data register is separate from the shift register only with ClockedTransmit.
 *
 * These features are only needed for hardware-accurate emulation or edge-case software.
 * For most software emulation, this implementation is robust and covers all important MC6850 behaviors.
 */

#define MC6850_NO_OVERRUN // Disable the original overrun behaviour (where the uart just had 1 byte in the fifo)

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Motorola.ACIA.MC6850
{
    /// <summary>
    /// Raised when the MC6850 has byte-at-a-time data ready to send out the TxD pin.
    /// Wire this to the host's serial transport (e.g. <c>ConnectionManager.Send</c>).
    /// </summary>
    /// <param name="value">Byte the guest wrote to the transmit data register.</param>
    public delegate void AciaTransmitHandler(byte value);

    /// <summary>
    /// Raised when the MC6850 IRQ pin transitions.  True = asserted (active LOW on
    /// real hardware — the event carries the asserted/released state, not the
    /// literal pin level), false = released.
    /// </summary>
    /// <param name="asserted">New IRQ state.</param>
    public delegate void AciaInterruptHandler(bool asserted);

    /// <summary>
    /// MC6850 register layout — two byte offsets, each dual-purpose. Offset 0 is
    /// the Status register on read and the Control register on write; offset 1
    /// is the Receive Data register on read and the Transmit Data register on
    /// write. The Cli <c>chip.read</c> command auto-decodes offset 0 against
    /// the status-bit definitions (the most useful surface for a running
    /// debugger); writes to offset 0 land on the control register, which is
    /// documented separately on <see cref="MC6850ControlBits"/>.
    /// </summary>
    public enum MC6850Register
    {
        /// <summary>Offset 0 — Status register (read) / Control register (write). Reading status updates the RDRF/TDRE/IRQ flags and clears DCD-sticky after a data read. Use chip.read --live to invoke the real side-effecting read.</summary>
        [System.ComponentModel.Description("Read: status. Write: control (see the written register)")]
        [ChipRegisterBits(typeof(MC6850StatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        StatusOrControl = 0,

        /// <summary>Offset 1 — Receive Data register (read) / Transmit Data register (write). Reading dequeues one byte from the RX FIFO and clears the RDRF / OVRN / FE / PE / DCD-sticky flags.</summary>
        [System.ComponentModel.Description("Read: the byte that came in, and its flags are cleared. Write: the byte to send")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 1,
    }

    /// <summary>Bit decode for the MC6850 Status register (read side of offset 0).</summary>
    [Flags]
    public enum MC6850StatusBits : byte
    {
        /// <summary>Bit 0 — Receive Data Register Full.</summary>
        [System.ComponentModel.Description("RDRF — Receive Data Register Full: 1=byte ready to read, 0=empty")]
        RDRF = 1 << 0,
        /// <summary>Bit 1 — Transmit Data Register Empty.</summary>
        [System.ComponentModel.Description("TDRE — Transmit Data Register Empty: 1=ready to accept next TX byte")]
        TDRE = 1 << 1,
        /// <summary>Bit 2 — Data Carrier Detect (inverted: 1 = no carrier).</summary>
        [System.ComponentModel.Description("DCD — Data Carrier Detect (inverted): 1=no carrier, 0=carrier present")]
        DCD = 1 << 2,
        /// <summary>Bit 3 — Clear To Send (inverted: 1 = not clear).</summary>
        [System.ComponentModel.Description("CTS — Clear To Send (inverted): 1=not clear, 0=clear to send")]
        CTS = 1 << 3,
        /// <summary>Bit 4 — Framing Error.</summary>
        [System.ComponentModel.Description("FE — Framing Error on most recent receive")]
        FE = 1 << 4,
        /// <summary>Bit 5 — Receiver Overrun.</summary>
        [System.ComponentModel.Description("OVRN — Receiver Overrun: a byte arrived before the previous one was read")]
        OVRN = 1 << 5,
        /// <summary>Bit 6 — Parity Error.</summary>
        [System.ComponentModel.Description("PE — Parity Error on most recent receive")]
        PE = 1 << 6,
        /// <summary>Bit 7 — Interrupt Request asserted.</summary>
        [System.ComponentModel.Description("IRQ — Interrupt Request asserted (mirrors the IRQ output pin)")]
        IRQ = 1 << 7,
    }

    /// <summary>Bit decode for the MC6850 Control register (write side of offset 0). Kept public for documentation; chip.write does not auto-decode writes but `chip.bits MC6850Acia StatusOrControl` will show the status bits — for control bit decode, refer to this enum directly.</summary>
    [Flags]
    public enum MC6850ControlBits : byte
    {
        /// <summary>Bit 0 — Counter Divide Select 0. Together with CDS1: 00=÷1, 01=÷16, 10=÷64, 11=Master Reset.</summary>
        [System.ComponentModel.Description("CDS0 — Counter Divide bit 0. With CDS1: 00=÷1, 01=÷16, 10=÷64, 11=Master Reset")]
        CDS0 = 1 << 0,
        /// <summary>Bit 1 — Counter Divide Select 1.</summary>
        [System.ComponentModel.Description("CDS1 — Counter Divide bit 1")]
        CDS1 = 1 << 1,
        /// <summary>Bit 2 — Word Select 0 (data bits + stop bits + parity).</summary>
        [System.ComponentModel.Description("WS0 — Word format bit 0 (data + stop + parity selector)")]
        WS0 = 1 << 2,
        /// <summary>Bit 3 — Word Select 1.</summary>
        [System.ComponentModel.Description("WS1 — Word format bit 1")]
        WS1 = 1 << 3,
        /// <summary>Bit 4 — Word Select 2.</summary>
        [System.ComponentModel.Description("WS2 — Word format bit 2")]
        WS2 = 1 << 4,
        /// <summary>Bit 5 — Transmitter Control 0.</summary>
        [System.ComponentModel.Description("TC0 — Transmitter control bit 0")]
        TC0 = 1 << 5,
        /// <summary>Bit 6 — Transmitter Control 1.</summary>
        [System.ComponentModel.Description("TC1 — Transmitter control bit 1")]
        TC1 = 1 << 6,
        /// <summary>Bit 7 — Receive Interrupt Enable.</summary>
        [System.ComponentModel.Description("RIE — Receive Interrupt Enable: 1=IRQ on RDRF/OVRN, 0=polled mode")]
        RIE = 1 << 7,
    }

    /// <summary>
    /// Emulates the Motorola MC6850 ACIA (Asynchronous Communications Interface Adapter).
    /// Provides serial communication emulation, including status, control, IRQ, and error logic.
    /// </summary>
    [Chip(1_000_000,
        Name = "MC6850 ACIA",
        Description = "Asynchronous Communications Interface Adapter — 6800-family UART",
        Manufacturer = "Motorola",
        PartNumber = "MC6850",
        Year = 1977)]
    [ChipRegisterMap(typeof(MC6850Register))]
    [ChipIndirectRegisterMap(typeof(MC6850WrittenRegister), RegionName = "Written")]
    public class MC6850ACIA : ChipBase, IMemoryDevice, IWakeableDevice, IIndirectRegisterFile
    {

        /// <summary>Raised when the guest writes a byte into the transmit data register.</summary>
        public event AciaTransmitHandler? OnTransmitData;

        /// <summary>Raised whenever the chip's IRQ output line changes state.</summary>
        public event AciaInterruptHandler? OnIRQ;


        private StatusRegister Status;
        /// <summary>
        /// FIFO buffer for received data bytes (receive data register queue).
        /// </summary>
        private readonly Queue<byte> receiveQueue;

#if MC6850_NO_OVERRUN
        private const int RECEIVE_BUFFER_SIZE = 256; // or any reasonable size
#else
		private const int RECEIVE_BUFFER_SIZE = 1; // For emulating the original behavior of the uart (where the uart just had 1 byte in the fifo)
#endif

        private enum ReadRegisters
        {
            StatusRegister,
            ReceiveDataRegister
        }


        private enum WriteRegisters
        {
            ControlRegister,
            TransmitDataRegister
        }

        [Flags]
        private enum StatusFlags : byte
        {
            /// <summary>No Flags Set</summary>
            None = 0,
            /// <summary>Receive Data Register Full</summary>
            RDRF = 1 << 0,
            /// <summary>Transmit Data Register Empty</summary>
            TDRE = 1 << 1,
            /// <summary>Data Carrier Detect (inverted)</summary>
            DCD = 1 << 2,
            /// <summary>Clear To Send (inverted)</summary>
            CTS = 1 << 3,
            /// <summary>Framing Error</summary>
            FE = 1 << 4,
            /// <summary>Receiver Overrun</summary>
            OVRN = 1 << 5,
            /// <summary>Parity Error</summary>
            PE = 1 << 6,
            /// <summary>Interrupt Request</summary>
            IRQ = 1 << 7
        }

        private sealed class StatusRegister
        {
            public StatusFlags Flags;

            public byte ToByte() => (byte)Flags;
            public void Reset() => Flags = StatusFlags.None;
        }

        [Flags]
        private enum ControlFlags : byte
        {
            /// <summary>
            /// Counter divide select 0 (cds0).
            /// Used with cds1 to select clock/data rate mode:
            /// 00 = Divide-by-1 (clock = data rate)
            /// 01 = Divide-by-16 (clock = 16x data rate)
            /// 10 = Divide-by-64 (clock = 64x data rate)
            /// 11 = Master reset (reset all state, clear status, halt transmit/receive)
            /// </summary>
            CDS0 = 1 << 0,
            /// <summary>
            /// Counter divide select 1 (cds1).
            /// Used with cds0 to select clock/data rate mode:
            /// 00 = Divide-by-1 (clock = data rate)
            /// 01 = Divide-by-16 (clock = 16x data rate)
            /// 10 = Divide-by-64 (clock = 64x data rate)
            /// 11 = Master reset (reset all state, clear status, halt transmit/receive)
            /// </summary>
            CDS1 = 1 << 1,
            /// <summary>Word select 0</summary>
            WS0 = 1 << 2,
            /// <summary>Word select 1</summary>
            WS1 = 1 << 3,
            /// <summary>Word select 2</summary>
            WS2 = 1 << 4,
            /// <summary>Transmitter control 0</summary>
            TC0 = 1 << 5,
            /// <summary>Transmitter control 1</summary>
            TC1 = 1 << 6,
            /// <summary>Receive interrupt enable</summary>
            RIE = 1 << 7,
            /// <summary>No Flags Set</summary>
            None = 0
        }

        private sealed class ControlRegister
        {
            public ControlFlags Flags;

            public byte ToByte() => (byte)Flags;
            public void FromByte(byte value) => Flags = (ControlFlags)value;
            public void Reset() => Flags = ControlFlags.None;
        }

        private readonly ControlRegister Control;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        // Sticky DCD flag: set when DCD transition detected, cleared by status read after data read or reset
        private bool dcdSticky;
        // Last DCD and CTS values for edge detection
        private bool lastDCD = true;
        private bool lastCTS = true;
        private bool lastIRQ; // Track last IRQ state for edge detection

        // The clocked transmitter (ClockedTransmit): the TxCLK level last given, the TxCLK rising
        // edges counted towards the next bit time, the transmit data register and whether it holds
        // a byte not yet moved to the shift register, and the byte in the shift register with the
        // bit times it still needs (0 = the transmitter is idle).
        private bool _txClockLevel;
        private int _txDividerCount;
        private byte _tdr;
        private bool _tdrFull;
        private byte _shiftValue;
        private int _shiftBitsLeft;

        // Brings the transmitter up to the present clock; it sleeps while nothing leaves or moves.
        private DeviceWake? _wake;

        /// <summary>
        /// Constructs a new MC6850 instance.
        /// </summary>
        /// <param name="startAddress">The start address of the device in memory.</param>
        /// <param name="length">The length of the device's memory region.</param>
        /// <param name="name">The name of the device.</param>
        /// <remarks>
        /// The chip models its two RS-selected registers at consecutive offsets:
        /// status/control at <paramref name="startAddress"/>+0 and data at +1
        /// (RS = address bit 0 — the natural single-chip layout, as the Dragon
        /// wires it). Boards that route RS to a higher address line (e.g. the
        /// Atari ST wires RS to A1, spacing the registers 2 bytes apart) decode
        /// that spacing OUTSIDE the chip, in machine board glue — the chip itself
        /// stays a pure 2-register silicon model.
        /// </remarks>
        public MC6850ACIA(uint startAddress, uint length, string name = "MC6850ACIA")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            Control = new ControlRegister();
            Status = new StatusRegister();
            receiveQueue = new Queue<byte>();

            // Initialize status register bits
            Status.Flags = StatusFlags.TDRE | StatusFlags.DCD | StatusFlags.CTS;
        }


        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Gets the number of data bits each character carries on the line: 7 or 8, from the word
        /// select bits of the control register.
        /// </summary>
        /// <remarks>
        /// MC6850 data sheet, Control Register, Word Select Bits (CR2, CR3 and CR4): CR4 = 0 selects
        /// the four "7 Bits + parity" formats, CR4 = 1 the four 8-bit formats. Table 1 of the same
        /// data sheet: transmit data bit 7 is "don't care" in the 7-bit plus parity modes, so a
        /// receiver at the far end never sees it. <see cref="OnTransmitData"/> carries the byte as
        /// the guest wrote it; a device on the line keeps only the low <see cref="DataBits"/> bits.
        /// </remarks>
        public int DataBits => (Control.Flags & ControlFlags.WS2) != 0 ? 8 : 7;

        /// <summary>
        /// Gets or sets a value indicating whether the transmitter runs on TxCLK, as the data sheet
        /// describes, instead of sending each byte the moment it is written.
        /// </summary>
        /// <remarks>
        /// <para>Off by default, so the machines that never feed the chip a clock keep the old
        /// behaviour (each byte goes out at once and TDRE comes back on the next status read).
        /// A machine that gives the transmit clock sets it: by its edges through
        /// <see cref="SetExternalClock"/> (the TDV-2215's printer ACIA, clocked by its 8253), or, for
        /// a clock that never changes, by registering the chip with the scheduler at the TxCLK rate
        /// (the Atari ST's two ACIAs). One of the two, never both.</para>
        /// <para>With it on, from the MC6850 data sheet (Motorola), "Transmit Data Register
        /// (TDR)" and "Counter Divide Select Bits":</para>
        /// The transmitter:
        ///  - CR1 and CR0 divide TxCLK by 1, 16 or 64; one bit time is that many rising TxCLK
        ///    edges. While CR1 and CR0 are both 1 (master reset) the transmitter does not run.
        ///  - Writing the TDR clears TDRE. "If the transmitter is idling and no character is being
        ///    transmitted, then the transfer will take place within 1-bit time of the trailing edge
        ///    of the Write command. If a character is being transmitted, the new data character will
        ///    commence as soon as the previous character is complete. The transfer of data causes
        ///    the Transmit Data Register Empty (TDRE) bit to indicate empty." Our reading: the
        ///    transfer happens at the next bit-time boundary of the divider, which is within one
        ///    bit time.
        ///  - A character lasts one start bit, the data bits, the parity bit and the stop bits the
        ///    word select bits give (Word Select table: 10 or 11 bit times). When its last stop bit
        ///    is sent the byte has left: <see cref="OnTransmitData"/> carries it then.
        ///  - CTS high still inhibits TDRE (data sheet, Clear-to-Send).
        /// <para>Not modelled with it on either: the break level (CR6 = CR5 = 1) and the RTS
        /// output.</para>
        /// </remarks>
        public bool ClockedTransmit { get; set; }


        /// <summary>
        /// Gives the ACIA's TxCLK input a new level. With <see cref="ClockedTransmit"/> on, every
        /// rising edge counts towards the next bit time of the transmitter; without it the call does
        /// nothing and a byte is sent the moment it is written. The receiver has no timing either
        /// way.
        /// </summary>
        /// <param name="state">Clock line state (rising/falling edge from the host).</param>
        public void SetExternalClock(bool state)
        {
            bool rising = state && !_txClockLevel;
            _txClockLevel = state;
            if (!rising || !ClockedTransmit)
            {
                return;
            }
            int divide = TransmitDivide();
            if (divide == 0)
            {
                // CR1 = CR0 = 1: master reset; the transmitter is held.
                return;
            }
            _txDividerCount++;
            if (_txDividerCount < divide)
            {
                return;
            }
            _txDividerCount = 0;
            TransmitBitTime();
        }

        /// <summary>
        /// One cycle of TxCLK, for a chip registered with the scheduler at its transmit clock.
        /// </summary>
        public override void Tick()
        {
            CountTransmitClocks(1);
        }

        /// <summary>
        /// Counts the TxCLK cycles the scheduler's call stands for.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many TxCLK cycles have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            CountTransmitClocks(tick.Clocks);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// The transmitter's next work is a waiting byte's move to the shift register, or the end of
        /// the character being shifted out. Without either it only counts.
        /// </summary>
        /// <returns>
        /// The TxCLK cycles before that work, or <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            int divide = TransmitDivide();
            if (!ClockedTransmit || divide == 0 || (_shiftBitsLeft == 0 && !_tdrFull))
            {
                return IWakeableDevice.NoWorkUntilWoken;
            }
            int bitsAfterThisOne = Math.Max(_shiftBitsLeft, 1) - 1;
            return ClocksToNextBit(divide) - 1 + (long)bitsAfterThisOne * divide;
        }

        /// <summary>
        /// Moves the transmitter on by a number of TxCLK cycles.
        /// </summary>
        /// <param name="clocks">
        /// The cycles.
        /// </param>
        private void CountTransmitClocks(long clocks)
        {
            int divide = TransmitDivide();
            if (!ClockedTransmit || divide == 0) return;
            while (clocks >= ClocksToNextBit(divide) && (_shiftBitsLeft > 0 || _tdrFull))
            {
                clocks -= ClocksToNextBit(divide);
                _txDividerCount = 0;
                TransmitBitTime();
            }

            // Below one bit, or an idle transmitter: only the divider goes on.
            _txDividerCount = (int)((_txDividerCount + clocks) % divide);
        }

        /// <summary>
        /// The TxCLK cycles to the next bit boundary.
        /// </summary>
        /// <param name="divide">
        /// The divide ratio in force.
        /// </param>
        /// <returns>
        /// The cycles, at least 1: after a change to a smaller ratio the count can be past the
        /// boundary already, and the next cycle is one then.
        /// </returns>
        private int ClocksToNextBit(int divide) => Math.Max(divide - _txDividerCount, 1);

        /// <summary>
        /// Debug-safe read — returns the same value <see cref="ReadByte"/> would
        /// produce but without dequeuing the RX FIFO, without clearing the
        /// RDRF / OVRN / FE / PE flags, without clearing the DCD-sticky bit,
        /// and without updating the IRQ output. Used by the Cli
        /// <c>chip.read</c> / <c>chip.dump</c> commands so a debugger session
        /// can poke at the ACIA without disturbing the guest serial state.
        /// </summary>
        /// <param name="address">Memory-mapped register address to peek.</param>
        /// <returns>The byte the guest would see on a real read, without side effects.</returns>
        public override byte PeekByte(uint address) => ReadByteImpl(address, peek: true);

        /// <inheritdoc/>
        /// <remarks>
        /// The control register, which a program can write and not read.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex == (int)MC6850WrittenRegister.Control ? Control.ToByte() : (byte)0;
        }

        /// <summary>
        /// Reads a byte from the specified register address.
        /// Handles status and data register reads, updates status and IRQ as needed.
        /// </summary>
        /// <param name="address">The memory-mapped register address to read from.</param>
        /// <returns>The value read from the register.</returns>
        public byte ReadByte(uint address) => ReadByteImpl(address, peek: false);

        /// <summary>
        /// Shared implementation for <see cref="ReadByte"/> and
        /// <see cref="PeekByte"/>. When <paramref name="peek"/> is
        /// <c>true</c>, side-effecting mutations are skipped: the RX FIFO
        /// isn't dequeued, status flags aren't cleared, DCD-sticky isn't
        /// reset, and <c>UpdateIRQ</c> isn't called. The byte value
        /// returned is identical in both modes.
        /// </summary>
        private byte ReadByteImpl(uint address, bool peek)
        {
            // RS = address bit 0: offset 0 → status, offset 1 → data. Board-level
            // register spacing (e.g. the ST's RS=A1 / 2-byte stride) is decoded
            // outside the chip, so the chip always sees consecutive offsets.
            ReadRegisters r = (ReadRegisters)(address - _startAddress);
            byte retval = 0x00;

            switch (r)
            {
                case ReadRegisters.StatusRegister:
                    retval = ReadStatusRegister(peek);
                    if (!peek)
                    {
                        // If DCD sticky and RDRF just cleared, clear DCD sticky
                        if (!Status.Flags.HasFlag(StatusFlags.RDRF) && dcdSticky)
                            dcdSticky = false;
                        UpdateIRQ();
                    }
                    break;

                case ReadRegisters.ReceiveDataRegister:
                    retval = ReadDataRegister(peek);
                    if (!peek)
                    {
                        // Clear the per-byte error flags + DCD sticky on a data read.
                        Status.Flags &= ~(StatusFlags.OVRN | StatusFlags.FE | StatusFlags.PE);
                        dcdSticky = false;

                        // RDRF must reflect whether MORE bytes are still buffered.
                        // On a real MC6850 the receiver shift register reloads RDR
                        // when the next byte has already arrived, so RDRF re-asserts
                        // and the receive IRQ stays raised until the data is fully
                        // drained. Clearing RDRF unconditionally stranded bytes 2..N
                        // of a back-to-back burst (e.g. the IKBD's 3-byte mouse
                        // packet, delivered faster than the CPU services one IRQ):
                        // the handler saw only the header, then read the stale dx as
                        // a new header on the next packet — desyncing the mouse
                        // stream so the cursor ran to a corner and never recovered.
                        if (receiveQueue.Count > 0)
                            Status.Flags |= StatusFlags.RDRF;
                        else
                            Status.Flags &= ~StatusFlags.RDRF;

                        UpdateIRQ();
                    }
                    break;
            }

            return retval;
        }

        /// <summary>
        /// Writes a byte to the specified register address.
        /// Handles control and transmit data register writes, updates status and IRQ as needed.
        /// </summary>
        /// <param name="address">The memory-mapped register address to write to.</param>
        /// <param name="value">The value to write to the register.</param>
        public void WriteByte(uint address, byte value)
        {
            // The clocks slept through belong to what the registers held until now.
            _wake?.Invoke();

            // RS = address bit 0 (see ReadByteImpl): offset 0 → control, 1 → tx data.
            WriteRegisters r = (WriteRegisters)(address - _startAddress);

            switch (r)
            {
                case WriteRegisters.ControlRegister:
                    Control.FromByte(value);
                    // If both CDS0 and CDS1 are set, this is the master reset command:
                    // - Resets the ACIA to a known state
                    // - Clears the status register
                    // - Halts and initializes transmit and receive operations
                    if (Control.Flags.HasFlag(ControlFlags.CDS0) && Control.Flags.HasFlag(ControlFlags.CDS1)) // Master reset
                    {
                        MasterReset();
                    }
                    UpdateIRQ();
                    break;
                case WriteRegisters.TransmitDataRegister:
                    if (ClockedTransmit)
                    {
                        // The byte waits in the TDR until the next bit-time boundary
                        // (TransmitBitTime) moves it to the shift register.
                        _tdr = value;
                        _tdrFull = true;
                    }
                    else
                    {
                        Transmit(value);
                    }
                    Status.Flags &= ~StatusFlags.TDRE;
                    UpdateIRQ();
                    break;
                default:
                    break;
            }
        }


        /// <summary>
        /// Reads a byte from the receive data register (RDR). When
        /// <paramref name="peek"/> is <c>true</c> the byte is returned
        /// without dequeuing — debug-safe inspection only.
        /// </summary>
        /// <param name="peek">When <c>true</c>, skip the FIFO dequeue.</param>
        /// <returns>The received byte, or 0 if the buffer is empty.</returns>
        private byte ReadDataRegister(bool peek = false)
        {
            if (receiveQueue.Count == 0) return 0;
            return peek ? receiveQueue.Peek() : receiveQueue.Dequeue();
        }

        /// <summary>
        /// Reads the status register. When <paramref name="peek"/> is
        /// <c>false</c> this also refreshes TDRE and the IRQ output —
        /// peek omits both so callers can sample the byte without
        /// disturbing the chip.
        /// </summary>
        /// <param name="peek">When <c>true</c>, skip TDRE refresh + UpdateIRQ.</param>
        /// <returns>The current status register value.</returns>
        private byte ReadStatusRegister(bool peek = false)
        {
            if (receiveQueue.Count > 0)
                Status.Flags |= StatusFlags.RDRF;
            else
                Status.Flags &= ~StatusFlags.RDRF;
            if (!peek)
            {
                UpdateTDRE();
                UpdateIRQ();
            }
            return Status.ToByte();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            receiveQueue.Clear();
            ResetTransmitter();
        }

        private void Transmit(byte value)
        {
            OnTransmitData?.Invoke(value);
        }

        /// <summary>
        /// Receives a byte of data from the external source (e.g., UART line).
        /// Handles buffer overrun, sets RDRF, and updates IRQ as needed.
        /// </summary>
        /// <param name="value">The received byte.</param>
        public void ReceiveData(byte value)
        {
            if (receiveQueue.Count >= RECEIVE_BUFFER_SIZE)
            {
                Status.Flags |= StatusFlags.OVRN;
                UpdateIRQ();
            }
            else
            {
                receiveQueue.Enqueue(value);
                Status.Flags |= StatusFlags.RDRF;
                UpdateIRQ();
            }
        }

        /// <summary>
        /// Sets the Data Carrier Detect (DCD) input state.
        /// Updates sticky DCD logic and triggers IRQ update as needed.
        /// </summary>
        /// <param name="value">True if DCD is asserted (carrier detected), false otherwise.</param>
        public void SetDCD(bool value)
        {
            HandleDCDChange(value);
        }
        /// <summary>
        /// Sets the Clear To Send (CTS) input state.
        /// Updates status and triggers IRQ update as needed.
        /// </summary>
        /// <param name="value">True if CTS is asserted (clear to send), false otherwise.</param>
        public void SetCTS(bool value)
        {
            HandleCTSChange(value);
        }
        /// <summary>
        /// Sets the Framing Error (FE) status bit.
        /// Triggers IRQ update as needed.
        /// </summary>
        /// <param name="value">True to set FE, false to clear.</param>
        public void SetFramingError(bool value)
        {
            if (value)
                Status.Flags |= StatusFlags.FE;
            else
                Status.Flags &= ~StatusFlags.FE;
            UpdateIRQ();
        }
        /// <summary>
        /// Sets the Parity Error (PE) status bit.
        /// Triggers IRQ update as needed.
        /// </summary>
        /// <param name="value">True to set PE, false to clear.</param>
        public void SetParityError(bool value)
        {
            if (value)
                Status.Flags |= StatusFlags.PE;
            else
                Status.Flags &= ~StatusFlags.PE;
            UpdateIRQ();
        }

        /// <summary>
        /// Perform a master reset: clear status, buffers, and sticky DCD, as per MC6850 spec.
        /// </summary>
        private void MasterReset()
        {
            // The assignment also clears RDRF / OVRN / FE / PE / IRQ: a master reset clears the
            // status register except for the state of CTS and DCD (data sheet, page 8).
            Status.Flags = StatusFlags.TDRE | StatusFlags.DCD; // nope, no CTS as it interferes with send - | StatusFlags.CTS;
            receiveQueue.Clear();
            dcdSticky = false;
            // "initializes both the receiver and transmitter" (data sheet, Counter Divide Select
            // Bits): a byte waiting or being shifted out is dropped.
            ResetTransmitter();
            // Re-evaluate the IRQ line so a reset issued while an IRQ was asserted drives
            // OnIRQ(false) and clears the edge latch — otherwise the next genuine assertion
            // is edge-suppressed and the keyboard IRQ can be stranded.
            UpdateIRQ();
        }

        /// <summary>
        /// Update the IRQ flag based on current status and control register, as per MC6850 logic.
        /// Invokes OnIRQ event when IRQ state changes.
        /// </summary>
        private void UpdateIRQ()
        {
            bool receive_irq = Control.Flags.HasFlag(ControlFlags.RIE) &&
                (Status.Flags.HasFlag(StatusFlags.RDRF) ||
                 Status.Flags.HasFlag(StatusFlags.OVRN) ||
                 dcdSticky);
            bool transmit_irq = ((Control.Flags & (ControlFlags.TC1 | ControlFlags.TC0)) == ControlFlags.TC0) &&
                Status.Flags.HasFlag(StatusFlags.TDRE) &&
                !Status.Flags.HasFlag(StatusFlags.CTS);
            bool irq_now = receive_irq || transmit_irq;
            if (irq_now)
                Status.Flags |= StatusFlags.IRQ;
            else
                Status.Flags &= ~StatusFlags.IRQ;

            // Only invoke OnIRQ if the IRQ state has changed
            if (irq_now != lastIRQ)
            {
                lastIRQ = irq_now;
                OnIRQ?.Invoke(irq_now);
            }
        }

        /// <summary>
        /// Update the TDRE (transmit data register empty) flag based on buffer and CTS state.
        /// </summary>
        private void UpdateTDRE()
        {
            // TDRE is set if transmit buffer is empty and CTS is low; with the clocked transmitter
            // the buffer is the TDR, empty once its byte moved to the shift register.
            if (!Status.Flags.HasFlag(StatusFlags.CTS) && !(ClockedTransmit && _tdrFull))
                Status.Flags |= StatusFlags.TDRE;
            else
                Status.Flags &= ~StatusFlags.TDRE;
        }

        /// <summary>
        /// One bit time of the clocked transmitter: the character in the shift register moves on by
        /// one bit and leaves after its last stop bit; an idle shift register takes the byte waiting
        /// in the TDR, which empties the TDR.
        /// </summary>
        private void TransmitBitTime()
        {
            if (_shiftBitsLeft > 0)
            {
                _shiftBitsLeft--;
                if (_shiftBitsLeft == 0)
                {
                    Transmit(_shiftValue);
                }
            }
            if (_shiftBitsLeft == 0 && _tdrFull)
            {
                _shiftValue = _tdr;
                _tdrFull = false;
                _shiftBitsLeft = CharacterBitTimes();
                UpdateTDRE();
                UpdateIRQ();
            }
        }

        /// <summary>
        /// The TxCLK divide ratio from CR1 and CR0 (data sheet, Counter Divide Select Bits): 1, 16
        /// or 64, or 0 for the master reset setting, in which the transmitter does not run.
        /// </summary>
        private int TransmitDivide()
        {
            switch (Control.Flags & (ControlFlags.CDS1 | ControlFlags.CDS0))
            {
                case ControlFlags.None:
                    return 1;
                case ControlFlags.CDS0:
                    return 16;
                case ControlFlags.CDS1:
                    return 64;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// The bit times of one character: one start bit, the data bits, the parity bit and the stop
        /// bits, by the Word Select table of the data sheet (CR4, CR3, CR2).
        /// </summary>
        private int CharacterBitTimes()
        {
            switch ((int)(Control.Flags & (ControlFlags.WS2 | ControlFlags.WS1 | ControlFlags.WS0)) >> 2)
            {
                case 0: return 1 + 7 + 1 + 2;  // 7 bits + even parity + 2 stop bits
                case 1: return 1 + 7 + 1 + 2;  // 7 bits + odd parity + 2 stop bits
                case 2: return 1 + 7 + 1 + 1;  // 7 bits + even parity + 1 stop bit
                case 3: return 1 + 7 + 1 + 1;  // 7 bits + odd parity + 1 stop bit
                case 4: return 1 + 8 + 2;      // 8 bits + 2 stop bits
                case 5: return 1 + 8 + 1;      // 8 bits + 1 stop bit
                case 6: return 1 + 8 + 1 + 1;  // 8 bits + even parity + 1 stop bit
                default: return 1 + 8 + 1 + 1; // 8 bits + odd parity + 1 stop bit
            }
        }

        /// <summary>
        /// Leaves the clocked transmitter idle: nothing in the TDR or the shift register.
        /// </summary>
        private void ResetTransmitter()
        {
            _tdrFull = false;
            _shiftBitsLeft = 0;
            _txDividerCount = 0;
        }

        /// <summary>
        /// Handle DCD (data carrier detect) input changes, set sticky flag and update IRQ as needed.
        /// </summary>
        private void HandleDCDChange(bool newDCD)
        {
            if (lastDCD != newDCD)
            {
                if (newDCD)
                {
                    dcdSticky = true;
                    Status.Flags |= StatusFlags.DCD;
                }
                lastDCD = newDCD;
                UpdateIRQ();
            }
        }

        /// <summary>
        /// Handle CTS (clear to send) input changes, update status and IRQ as needed.
        /// </summary>
        private void HandleCTSChange(bool newCTS)
        {
            if (lastCTS != newCTS)
            {
                if (newCTS)
                    Status.Flags |= StatusFlags.CTS;
                else
                    Status.Flags &= ~StatusFlags.CTS;
                lastCTS = newCTS;
                UpdateTDRE();
                UpdateIRQ();
            }
        }
    }
}
