//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

/*

                  _________    _________
                 |         \__/         |
        (+5V) -->|1                   40|- --> OUT 3
      OUT 2 <-- -|2                   39|- <-- GATE 2
      OUT 1 <-- -|3                   38|- --> OUT 4
     GATE 1 --> -|4                   37|- --> OUT 5
             X1 -|5                   36|- <-- GATE 3
             X2 -|6                   35|- <-- GATE 4
       FOUT <-- -|7                   34|- <-- GATE 5
		C/D --> -|8                   33|- <-- SOURCE 1
        W/R --> -|9                   32|- <-- SOURCE 2
       /CS ---> -|10                  31|- <-- SOURCE 3
       /RD ---> -|11                  30|- <-- SOURCE 4
       <--> DB0 -|12                  29|- <-- SOURCE 5
       <--> DB1 -|13                  28|- <--> DB15
       <--> DB2 -|14                  27|- <--> DB14
       <--> DB3 -|15                  26|- <--> DB13
       <--> DB4 -|16                  25|- <--> DB12/GATE 5A
       <--> DB5 -|17                  24|- <--> DB11/GATE 4A
       <--> DB6 -|18                  23|- <--> DB10/GATE 3A
       <--> DB7 -|19                  22|- <--> DB9/GATE 2A
GATE 1A/DB8 ---->|20                  21|- VSS (GND)
                 |______________________|


GENERAL DESCRIPTION

The Am9513 System Timing Controller is an LSI circuit designed to service many types of courting, sequencing, and timing applications.
It provides the capability for programmable frequency synthesis, high-resolution programmable duty cycle waveforms,
retriggerable digital timing functions, time-of-day clocking, coincidence alarms, complex pulse generation,
high-resolution baud rate generation, frequency shift keying, stop-watching timing, event count accumulation, waveform analysis, and many more.

A variety of programmable operating modes and control features allow the Am9513 to be personalized for particular applications
as well as dynamically reconfigured under program control.

The STC includes five general-purpose 16-bit counters.
A variety of internal frequency sources and external pins may be selected as inputs for individual
counters with software selectable active-high or active-low input polarity. Both hardware and software gating of each counter is available.

Three-state outputs for each counter provide either pulses or levels. The counters can be programmed to count up or down in either binary or BCD.
The accumulated count may be read without disturbing the counting process.
Any of the counters may be internally concatenated to form an effective counter length of up to 80 bits.


DISTINCTIVE CHARACTERISTICS

* Five independent 16-bit counters
* High speed counting rates
* Up/down and binary/BCD counting
* Internal oscillator frequency source
* Tapped frequency scaler
* Programmable frequency output
* 8-bit or 16-bit bus interface
* Time-of-day option
* Alarm comparators on counters 1 and 2
* Complex duty cycle outputs
* One-shot or continuous outputs
* Programmable count/gate source selection
* Programmable input and output polarities
* Programmable gating functions
* Retriggering capability
* +5 volt power supply
* Standard 40-pin package
* 100% MIL-STD-883 reliability assurance testing

Reference documentation: https://www.alldatasheet.com/datasheet-pdf/pdf/82085/AMD/AM9513.html

*/
namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// AMD Am9513 System Timing Controller.
    /// </summary>
    /// <remarks>
    /// Five independent 16-bit counters with programmable count source, gate
    /// and output selection. Used on the Sun-2 mainboard as the system /
    /// profile timer.
    ///
    /// The chip occupies a 4-byte register window:
    ///
    ///   0x00 — Data, high byte
    ///   0x01 — Data, low byte
    ///   0x02 — Command, high byte
    ///   0x03 — Command, low byte
    ///
    /// Counter advancement happens in <see cref="Tick"/>. One tick is one period
    /// of the F1 input, so the machine must schedule the chip at its real F1
    /// frequency. Each tick steps every armed counter whose selected count source
    /// has an edge in that period; reaching zero sets the corresponding output
    /// bit and fires <see cref="OnInterruptTimer"/>.
    ///
    /// Reference: AMD Am9513 datasheet
    /// (https://www.alldatasheet.com/datasheet-pdf/pdf/82085/AMD/AM9513.html).
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // Two maps. The flat one names the two bus words. The Data port (offsets 0/1) is
    // INDIRECT: which counter or control register it reaches is chosen by the
    // Data Pointer that a Load Data Pointer command sets, and a low-byte read
    // or write steps that pointer on (auto-sequencing). A flat offset table
    // cannot name the register behind it, so the indirect map lists those
    // registers by their Data Pointer code. A raw `chip.read Am9513 <offset>` peeks: it
    // does not step the Data Pointer (PeekByte); `--live` does.
    [Chip(0,
        Name = "Am9513",
        Description = "System Timing Controller — five 16-bit programmable counters",
        Manufacturer = "Advanced Micro Devices",
        PartNumber = "Am9513",
        Year = 1980)]
    [ChipRegisterMap(typeof(Am9513BusRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(Am9513Register), RegionName = "Internal registers", RegisterWidthBytes = 2)]
    public class Am9513STC : ChipBase, IMemoryDevice, IWakeableDevice, IIndirectRegisterFile
    {
        // ── Layout ────────────────────────────────────────────────────────
        const uint DefaultWindow = 0x04;   // 4 bytes (Data HI/LO, Cmd HI/LO)

        // ── State ─────────────────────────────────────────────────────────
        readonly Registers _regs;
        readonly uint _startAddress;
        readonly uint _length;
        ushort _memoryType;

        // 8-bit-bus latches for the 16-bit Data and Command words
        ushort _dataVal;
        ushort _cmdVal;

        // Brings the counters up to this moment, when the chip sleeps (IWakeableDevice).
        private DeviceWake? _wake;

        /// <summary>
        /// Raised when an armed counter reaches zero and its output toggle
        /// transitions from low to high. The signature is
        /// (interruptActive, counterId) where <c>counterId</c> is 1..5.
        /// </summary>
        /// <param name="state">
        /// <c>true</c> when the chip is asserting the output line for the
        /// counter; <c>false</c> when the line is released by
        /// <see cref="InterruptAck"/>.
        /// </param>
        /// <param name="timerId">Counter index, 1..5.</param>
        public delegate void InterruptEvent(bool state, byte timerId);

        /// <summary>
        /// Fired on counter-output level transitions for each of the five
        /// counters. See <see cref="InterruptEvent"/>.
        /// </summary>
        public event InterruptEvent? OnInterruptTimer;

        /// <summary>
        /// Create an Am9513 STC.
        /// </summary>
        /// <param name="startAddress">
        /// Physical base address used by <see cref="IMemoryDevice"/> bus
        /// attach. Defaults to <c>0</c> when only the offset-based
        /// <see cref="Read(uint)"/> / <see cref="Write(uint, byte)"/> surface
        /// is used.
        /// </param>
        /// <param name="length">
        /// Mapped window length in bytes. Defaults to <c>4</c> — the chip
        /// itself only decodes the lower two address bits, so larger windows
        /// simply mirror the four registers.
        /// </param>
        /// <param name="name">
        /// Human-readable instance label exposed via <see cref="ChipBase.Name"/>.
        /// </param>
        public Am9513STC(uint startAddress = 0, uint length = DefaultWindow, string name = "Am9513 STC")
        {
            Name = name;
            _startAddress = startAddress;
            _length = length;
            _regs = new Registers();
            _regs.OnInterruptTimer += RegsOnInterruptTimer;
        }

        /// <summary>
        /// The chip's Status register, the byte a control port read returns: bit 0 the Byte
        /// Pointer, bits 1-5 OUT1-OUT5 (data sheet Figure 11, page 4-53).
        /// </summary>
        public ushort Status => _regs.StatusByte;

        /// <summary>
        /// Bitmap of the OUT pins as asserted (bit N = counter N, 1..5): a counter's TC output,
        /// or for counters 1 and 2 the alarm comparator while it is enabled.
        /// </summary>
        public byte OutputBits => _regs.PinBits;

        /// <summary>
        /// Bitmap of armed counters (bit N = counter N is armed, 1..5).
        /// </summary>
        public byte ArmedBits => _regs.ArmedBits;

        /// <summary>Number of FOUT periods the pin has put out since power-on or the last Master Reset.</summary>
        public ulong FoutPulses
        {
            get
            {
                _wake?.Invoke();
                return _regs.FoutPulses;
            }
        }

        /// <summary>
        /// Reset the chip — duplicates the Master Reset command: disarms all
        /// counters, clears the Master Mode / Load / Hold registers and
        /// reloads <c>0x0B00</c> into every Counter Mode register.
        /// </summary>
        public override void Reset()
        {
            _wake?.Invoke();
            _regs.Clear();
        }

        /// <summary>
        /// Advance the chip by one period of its F1 input. Steps every armed
        /// counter whose count source has an edge in that period and raises
        /// <see cref="OnInterruptTimer"/> on rising-edge transitions.
        /// </summary>
        public override void Tick()
        {
            _regs.TickCounters();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <inheritdoc/>
        /// <remarks>
        /// The chip sleeps until the next count that takes a counter to zero. All it does before
        /// that is count, and the CPU sees a count only through a register access, which wakes it.
        /// </remarks>
        public long ClocksUntilWork() => _regs.QuietPeriods();

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            if (tick.Clocks > 1) _regs.SkipQuietPeriods(tick.Clocks - 1);
            _regs.TickCounters();
        }

        /// <summary>
        /// Acknowledge a pending counter interrupt and release the associated
        /// output line.
        /// </summary>
        /// <param name="interruptId">
        /// Counter index 1..5. Values outside this range are ignored.
        /// </param>
        /// <returns>
        /// <c>true</c> when the named counter had an active interrupt that was
        /// cleared by this call; <c>false</c> otherwise.
        /// </returns>
        public bool InterruptAck(byte interruptId)
        {
            _wake?.Invoke();
            if (interruptId > 0)
            {
                byte mask = (byte)(1 << interruptId);
                if ((_regs.PinBits & mask) != 0)
                {
                    // Release pull on IRQ pin
                    OnInterruptTimer?.Invoke(false, interruptId);
                    return true;
                }
            }

            // nope, no interrupt here.
            return false;
        }

        /// <summary>
        /// Read a single byte from one of the four register-window offsets.
        /// </summary>
        /// <param name="address">
        /// Byte offset (only the lower 8 bits are decoded). <c>0x00</c> /
        /// <c>0x01</c> are the Data high/low ports; <c>0x02</c> is the Status
        /// port; <c>0x03</c> is reserved on read and returns <c>0</c>.
        /// </param>
        /// <returns>The byte placed on the data bus by the chip.</returns>
        public byte Read(uint address) => ReadImpl(address, peek: false);

        // One read path for Read / ReadByte and PeekByte. On a peek the Data
        // Pointer auto-sequence step that a low-byte data read does is skipped;
        // everything else is the same.
        private byte ReadImpl(uint address, bool peek)
        {
            if (!peek) _wake?.Invoke();
            byte value = 0;
            uint regAddress = address & 0xFF;
            Register r = (Register)regAddress;

            // The chip sits on a 16-bit big-endian bus here: offset 0 is DB8-DB15 and offset 1
            // DB0-DB7 of the data port, offset 2 and 3 the same halves of the control port.
            switch (r)
            {
                case Register.Data_HI:
                    value = _regs.ReadData(true, peek);
                    break;
                case Register.Data_LO:
                    value = _regs.ReadData(false, peek);
                    break;

                case Register.Cmd_LO:
                    // A control port read is the Status register, always on DB0-DB7 (data
                    // sheet, "Control Port Registers", page 4-51).
                    value = _regs.StatusByte;
                    break;
                default:
                    // Cmd_HI: DB8-DB15 of a control port read. The data sheet calls this data
                    // undefined in 16-bit mode (page 4-55); the model returns 0 (BUGS.md row).
                    break;
            }

            // This used to return a fixed 0 whatever register was read, so no guest could see
            // a saved count, a register or the status.
            return value;
        }

        /// <summary>
        /// Write a single byte to one of the four register-window offsets.
        /// </summary>
        /// <param name="address">
        /// Byte offset (only the lower 8 bits are decoded). The chip uses
        /// hi-byte-first 8-bit latching to compose a 16-bit Data or Command
        /// word, which is committed on the matching low-byte write.
        /// </param>
        /// <param name="value">The byte to latch / commit.</param>
        public void Write(uint address, byte value)
        {
            _wake?.Invoke();
            uint regAddress = address & 0xFF;
            Register r = (Register)regAddress;

            switch (r)
            {
                case Register.Data_HI:
                    _dataVal = (ushort)(value << 8);
                    break;

                case Register.Data_LO:
                    _dataVal |= value;
                    _regs.WriteData(_dataVal);
                    _dataVal = 0;
                    break;

                case Register.Cmd_HI:
                    _cmdVal = (ushort)(value << 8);
                    break;
                case Register.Cmd_LO:
                    _cmdVal |= value;
                    _regs.WriteCommand(_cmdVal);
                    _cmdVal = 0;
                    break;
                default:
                    break;
            }
        }

        // ── IMemoryDevice ─────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// True when <paramref name="address"/> lies within the chip's mapped
        /// window (<see cref="StartAddress"/>..<see cref="EndAddress"/>).
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= _startAddress && address <= EndAddress;
        }

        /// <summary>
        /// Bus-facing read; converts <paramref name="address"/> to the
        /// chip-local offset and forwards to <see cref="Read(uint)"/>.
        /// </summary>
        public byte ReadByte(uint address) => Read(address - _startAddress);

        /// <summary>
        /// Debug-safe read for the chip browser: the same byte
        /// <see cref="ReadByte"/> returns, without stepping the Data Pointer.
        /// </summary>
        /// <param name="address">
        /// Bus address inside the chip's window.
        /// </param>
        /// <returns>
        /// The same byte <see cref="ReadByte"/> would return.
        /// </returns>
        public override byte PeekByte(uint address) => ReadImpl(address - _startAddress, peek: true);

        /// <summary>
        /// Bus-facing write; converts <paramref name="address"/> to the
        /// chip-local offset and forwards to <see cref="Write(uint, byte)"/>.
        /// </summary>
        public void WriteByte(uint address, byte value) => Write(address - _startAddress, value);

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister16"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// Reads a register behind the data port, without moving the Data Pointer.
        /// </summary>
        /// <remarks>
        /// The number is the Data Pointer code of the register, as in <see cref="Am9513Register"/>.
        /// </remarks>
        /// <param name="channel">
        /// Always 0: the register number holds the counter.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The value of the register.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            // Figure 9: the Group in bits 2 to 0, the Element in bits 4 to 3.
            int group = registerIndex & 0x07;
            int element = (registerIndex >> 3) & 0x03;
            if (group == 7)
            {
                return element switch
                {
                    0 => _regs.AlarmRegister1,
                    1 => _regs.AlarmRegister2,
                    2 => _regs.MasterModeRegister,
                    _ => _regs.StatusByte,
                };
            }
            if (group < 1 || group > 5) return 0;
            Registers.Counter counter = _regs.counters[group - 1];
            return (ushort)((counter.ReadData((byte)element, dataIsLSB: false) << 8) | counter.ReadData((byte)element, dataIsLSB: true));
        }

        // ── Private helpers ───────────────────────────────────────────────

        private void RegsOnInterruptTimer(bool state, byte timer)
        {
            OnInterruptTimer?.Invoke(state, timer);
        }

        // ── Nested types ──────────────────────────────────────────────────

        internal enum Register
        {
            Data_HI = 0x00,
            Data_LO = 0x01,
            Cmd_HI = 0x02,
            Cmd_LO = 0x03,
        }

        /// <summary>
        /// Commands that use all 8 bits
        /// </summary>
        internal enum CommandWide
        {
            SetMM14 = 0b1110_1000,
            SetMM12 = 0b1110_1110,
            SetMM13 = 0b1110_1111,
            ClearMM14 = 0b1110_0000,
            ClearMM12 = 0b1110_0110,
            ClearMM13 = 0b1110_0111,

            /// <summary>
            /// Master Reset
            ///
            /// Description: The Master Reset command duplicates the action of the power-on reset circuitry.
            /// It disarms all counters, enters 0000 in the Master Mode, Load and Hold registers
            /// and enters 0B00 (hex) in the Counter Mode registers.
            /// </summary>
            MasterReset = 0b1111_1111,
        }

        /// <summary>
        /// Commands that has set C7,C6 and C5 to 1
        /// Counter N is the three least significant bits of the command
        /// (001 to 101 inclusive)
        ///
        /// Enum Usage: Detect 3 highest bits set to 1, shift left 3 and mask out the 2 lowest bits
        /// </summary>
        internal enum CommandCounterN
        {
            /// <summary>
            /// Description: The output toggle for counter N is reset.
            /// The OUTN signal will be driven low unless a TC output is specified.
            /// </summary>
            ClearOutput = 0b00,

            /// <summary>
            /// Description: The output toggle for counter N is set.
            /// The OUTN signal will be driven high unless a TC output is specified.
            /// </summary>
            SetOutput = 0b01,

            /// <summary>
            /// Description: Counter N is incremented or decremented by one, depending on its operating configuration.
            ///
            /// If the Counter Mode register associated with the selected counter has its CM3 bit cleared to zero, this command will cause the counter to decrement by one. If CM3 is set to a logic high, this command will increment the counter by one. The STEP command will take effect even on a disarmed counter.
            /// </summary>
            StepCounter = 0b10,
        }

        /// <summary>
        /// Commands that has NOT set C7,C6 and C5 to 1
        /// C7-C5 identifies the commands
        ///
        /// C4 to C0 identifies the counter (there is no counter 0, so C0/Bit 0 is S1)
        /// Enum Usage: Shift left 5 and mask out the 3 highest bits.111 is not valid
        /// </summary>
        internal enum CommandCounters
        {
            /// <summary>
            /// Description: Bits in the E and G fields will be transferred into the corresponding Element and Group fields of the Data Pointer.
            /// The Byte Pointer bit in the Data Pointer register is set.
            /// Transfers into the Data Pointer only occur for G field values of 001, 010, 011, 100, 101 and 111.
            ///
            /// Values of 000 and 110 for G should not be used. See the "Setting the Data Pointer Register" section of this document for additional details.
            /// </summary>
            LoadDataPointer = 0b000,

            /// <summary>
            /// Arm Counters
            ///
            /// Description: Any combination of counters, as specified by the S field, will be enabled for counting. A counter must be armed before counting can commence. Once armed, the counting process may be further enabled or disabled using the hardware gating facilities. This command can only arm or do nothing for a given counter;
            /// a zero in the S field does not disarm the counter.
            ///
            /// ARM and DISARM commands can be used to gate counter operation on and off under software control. DISARM commands entered while a counter is in the TC state will not take effect until the counter leaves TC. This ensures that the counter never latches up in a TC state. (The counter may leave the TC state because of application of a count source edge;
            /// execution of a LOAD or LOAD-AND-ARM command; or execution of a STEP command.)
            ///
            /// In modes which alternate reload sources (Modes G-L),
            /// the ARMing operation is used as a reset for the logic which determines which reload source to use on the upcoming TC.
            /// </summary>
            ArmCounters = 0b001,

            /// <summary>
            /// Load Counters
            ///
            /// Description: Any combination of counters, as specified in the S field,
            /// will be loaded with previously entered values.
            /// The source of information for each counter will be either the associated Load register or the associated Hold register,
            /// as determined by the operating configuration in the Mode register.
            /// The Load/Hold contents are not changed.
            ///
            /// This command will cause a transfer independent of any current operating configuration for the counter.
            /// It will often be used as a software retrigger, or as counter initialization prior to active hardware gating.
            ///
            /// If a LOAD or LOAD-and-ARM command is executed during the cycle preceding TC, the counter will go immediately to TC.
            /// This occurs because the LOAD operation is performed by generating apseudo-count pulse, internal to the Am9513, and the Am9513 is
            /// expecting to go into TC on the next count pulse. The reload source used to reload the counter will be the same as that which
            /// would have been used if the TC were generated by a source edge rather than by the LOAD operation.
            ///
            /// Execution of a LOAD or LOAD-and-ARM command while a counter is in TC will cause the TC to end. For Armed counters in
            /// all modes except S or V, the reload source used will be that to be used for the upcoming TC.
            /// (The LOADing operation will not alter the selection of reload source for the upcoming TC.)
            ///
            /// For Disarmed counters in modes except S or V, the reload sources used will be the LOAD register.
            /// For modes S or V, the reload source will be selected by the GATE input, regardless of whether the counter is Armed or Disarmed.
            ///
            /// Special considerations apply when modes with alternating reload sources are used (Modes G-L).
            ///
            /// If a LOAD command drives the counter to TC in these modes, the reload source for the next TC will be from the opposite reload location.
            /// In other words, the LOAD-generated TC will cause the reload sources to alternate just as a TC generated by a source edge would.
            ///
            /// Note that if a second LOAD command is issued during the LOAD-generated TC (or during any other TC, for that matter) the second LOAD command
            /// will terminate the TC and cause a reload from the source designated for use with the next TC.
            ///
            /// The second LOAD will not alter the reload source for the next TC since the second LOAD does not generate a TC; reload sources alternate on TCs only, not on LOAD commands.
            /// </summary>
            LoadCounters = 0b010,

            /// <summary>
            /// Load and Arm Counters
            ///
            /// Description: Any combination of counters, as specified in the S field, will be first loaded and then armed.
            /// This command is equivalent to issuing a LOAD command and then an ARM command.
            ///
            /// A LOAD-and-ARM command which drives a counter to TC generates the same sequence of operations as execution of a LOAD command and then an ARM command.
            ///
            /// In modes which disarm on TC (Modes A-C and N-O, and Modes G-L and S if the current TC is the second in the cycle) the ARM part of the
            /// LOAD-and-ARM command will re-enable counting for another cycle.
            ///
            /// In modes which alternate reload sources (Modes G-L) the ARMing operating will cause the next TC to reload from the HOLD register,
            /// irrespective of which reload source the current TC used.
            /// </summary>
            LoadAndArm = 0b011,

            /// <summary>
            /// Disarm And Save Counters
            ///
            /// Description: Any combination of counters, as specified by the S field,
            /// will be disarmed and the contents of the counter will be transferred into the associated Hold registers.
            /// This command is identical to issuing a DISARM command followed by a SAVE 'command.
            /// </summary>
            DisarmAndSaveCounters = 0b100,

            /// <summary>
            /// Save Counters
            ///
            /// Description: Any combination of counters, as specified by the S field,
            /// will have their contents transferred into their associated Hold register.
            ///
            /// The transfer takes place without interfering with any counting that may be underway.
            ///
            /// This command will overwrite any Previous Hold register contents.
            /// The SAVE command is designed to allow an accumulated count to be preserved so that it can be read by the host CPU at some later time.
            /// </summary>
            SaveCounters = 0b101,

            /// <summary>
            /// Disarm Counters
            ///
            /// Description: Any combination of counters, as specified by the S field, will be disabled from counting.
            /// A disarmed counter will cease all counting independent of other control conditions.
            ///
            /// The only exception to this is that a counter in the TC state will always count once,
            /// in order to leave TC, before DISARMing. This count may be generated by a source edge,
            /// by a LOAD or LOAD-and-ARM command (the LOAD-and-ARM command will negate the DISARM command)
            /// or by a STEP command. A disarmed counter may be updated using the LOAD command and may be
            /// read using the SAVE command.A count process may be resumed using an ARM command.
            /// See the ARM command description for further details
            /// </summary>
            DisarmCounters = 0b110
        }

        internal class Registers
        {
            public delegate void InterruptEvent(bool state, byte timerId);
            public event InterruptEvent? OnInterruptTimer;

            /// <summary>
            /// The Data Pointer: Group in bits 0-2, Element in bits 3-4 (data sheet Figure 8,
            /// page 4-52). The Byte Pointer is <see cref="_bytePointer"/>.
            /// </summary>
            public byte DataPointer;

            public uint am9513_prescale;

            /// <summary>
            /// Counter output state set by TC and by the Set / Clear Output commands, bit n for
            /// counter n. The OUT pin is this, except where a comparator replaces it (see
            /// <see cref="PinBits"/>).
            /// </summary>
            public byte OutputBits;
            public byte ArmedBits;

            /// <summary>FOUT periods put out since power-on or the last Master Reset.</summary>
            public ulong FoutPulses;

            // Control Registers (Group pointer = 7)
            public ushort AlarmRegister1 = 0;
            public ushort AlarmRegister2 = 0;
            public ushort MasterModeRegister = 0;

            public Counter[] counters;

            // The Byte Pointer (data sheet page 4-51): set by every Load Data Pointer, and it
            // "always remains set with the 16-bit data bus option". See the BUGS.md row for the
            // 8-bit bus, which this model does not wire.
            private bool _bytePointer = true;

            // Comparator outputs, bit 1 for counter 1 and bit 2 for counter 2: true while the
            // compare is true.
            private byte _compareBits;

            // The OUT pins as last reported to OnInterruptTimer.
            private byte _pinBits;

            // FOUT divider count of source edges since the last FOUT period.
            private int _foutCount;

            /// <summary>Counter TC outputs of the previous F1 period, bit n for counter n.</summary>
            private byte _previousTerminalCounts;

            public Registers()
            {
                counters = new Counter[5];
                for (byte i = 0; i < 5; i++)
                {
                    counters[i] = new Counter((byte)(i + 1));
                }
            }

            /// <summary>
            /// Data Bus Width, Master Mode bit MM13: 0 = 8-bit bus (after reset), 1 = 16-bit
            /// (data sheet "Bus Width", page 4-57).
            /// </summary>
            public bool DataBusWidth8Bit { get { return ((MasterModeRegister & 1 << 13) == 0); } }

            /// <summary>
            /// The Status register (data sheet Figure 11, page 4-53, and "Status Register",
            /// page 4-52): bit 0 the Byte Pointer, bits 1-5 the OUT signals of counters 1-5.
            /// </summary>
            public byte StatusByte => (byte)((_pinBits & 0x3E) | (_bytePointer ? 1 : 0));

            /// <summary>
            /// The OUT pins as asserted, bit n for counter n. For counters 1 and 2 an enabled
            /// comparator's output takes the place of the counter output (page 4-56,
            /// "Comparator Enable").
            /// </summary>
            public byte PinBits => _pinBits;

            /// <summary>
            /// Clear all registers
            /// (Master Reset)
            /// </summary>
            public void Clear()
            {
                for (byte i = 0; i < 5; i++)
                {
                    counters[i].Clear();
                }

                DataPointer = 0;
                _bytePointer = true;

                am9513_prescale = 0;

                OutputBits = 0;
                _compareBits = 0;

                AlarmRegister1 = 0;
                AlarmRegister2 = 0;
                MasterModeRegister = 0;

                ArmedBits = 0;
                FoutPulses = 0;
                _foutCount = 0;
                _previousTerminalCounts = 0;

                // Clear potential IRQ bits stuck
                _pinBits = 0;
                for (byte i = 1; i < 6; i++)
                {
                    OnInterruptTimer?.Invoke(false, i);
                }
            }

            public void WriteData(ushort value)
            {
                byte elementalPointer = (byte)((DataPointer >> 3) & 0x03);
                byte groupPointer = ((byte)(DataPointer & 0x7));

                if ((groupPointer > 0) && (groupPointer < 6))  // Timer 1-5
                {
                    // Elemental Pointer
                    // 00 = Mode Register    \
                    // 01 = Load Register     | Elemental Cycle Increment
                    // 10 = Hold Register    /
                    // 11 = Hold Register/Hold Cycle increment

                    counters[groupPointer - 1].WriteData(elementalPointer, _bytePointer, DataBusWidth8Bit, value);
                }

                if (groupPointer == 7)
                {
                    // Elemental Pointer
                    // 00 = Alarm Register 1      \
                    // 01 = Alarm Register 2      | Control Cycle Increment
                    // 10 = Master Mode Register  /
                    // 11 = Status Register/No increment (read only: "the 8-bit read-only
                    //      Status register", page 4-52, so a write there changes nothing)
                    switch (elementalPointer)
                    {
                        case 0:
                            AlarmRegister1 = value;
                            break;
                        case 1:
                            AlarmRegister2 = value;
                            break;
                        case 2:
                            MasterModeRegister = value;
                            break;
                        default:
                            break;
                    }
                }

                AutoSequence();
                UpdatePins();
            }

            /// <summary>
            /// Prior to performing the actual read operation, the Data Pointer should be set to point to the register to be read,
            /// as outlined in the "Settling the Data Pointer" section of this data sheet.
            /// In cases where auto-sequencing of the Data Pointer is used, the Pointer has to be set only once to the first register in the sequence.
            ///
            /// When auto-sequencing is disabled, repetitive accesses can be made to the same register without reloading the Data Pointer each time.
            ///
            /// After waiting the minimum read recovery time , a new read or write operation can be started.
            /// For 8-bit bus mode, steps 2 through 7 should be repeated to read out the high register byte on DBO-DB7.
            /// (If the Status register is being read in 8-bit mode, the two reads will return the Status register each time.
            ///
            /// In 16-bit mode, reads from the Status register return undefined data on DB8-DB15.)
            /// </summary>
            /// <param name="high_byte">True for the high data byte, false for the low data byte.</param>
            /// <param name="peek">True for a debug read: the Data Pointer auto-sequence step is skipped.</param>
            internal byte ReadData(bool high_byte, bool peek = false)
            {
                // Uses the DataPointer register to identify which counter to read from
                byte groupPointer = ((byte)(DataPointer & 0x7));
                byte elementalPointer = (byte)((DataPointer >> 3) & 0x03);

                byte retval = 0;

                if ((groupPointer > 0) && (groupPointer < 6))
                {
                    // Elemental Pointer
                    // 00 = Mode Register    \
                    // 01 = Load Register     | Elemental Cycle Increment
                    // 10 = Hold Register    /
                    // 11 = Hold Register/Hold Cycle increment

                    retval = counters[groupPointer - 1].ReadData(elementalPointer, !high_byte);
                }

                if (groupPointer == 7)
                {
                    // Elemental Pointer
                    // 00 = Alarm Register 1      \
                    // 01 = Alarm Register 2      | Control Cycle Increment
                    // 10 = Master Mode Register  /
                    // 11 = Status Register/No increment

                    switch (elementalPointer)
                    {
                        case 0:
                            retval = high_byte ? (byte)(AlarmRegister1 >> 8) : (byte)(AlarmRegister1 & 0xff);
                            break;
                        case 1:
                            retval = high_byte ? (byte)(AlarmRegister2 >> 8) : (byte)(AlarmRegister2 & 0xff);
                            break;
                        case 2:
                            retval = high_byte ? (byte)(MasterModeRegister >> 8) : (byte)(MasterModeRegister & 0xff);
                            break;
                        case 3:
                            // The Status register through the data port. In 16-bit mode its
                            // DB8-DB15 are undefined (page 4-55); the model returns 0 there.
                            retval = high_byte ? (byte)0 : StatusByte;
                            break;
                        default:
                            break;
                    }
                }
                if (high_byte == false && !peek)
                    AutoSequence();

                return retval;
            }

            /// <summary>
            /// Move the Data Pointer on after a data port transfer, as data sheet page 4-51 and
            /// Figure 10 (page 4-53) give it. Nothing moves while Master Mode bit MM14 is 1.
            /// </summary>
            /// <remarks>
            /// <para>Element cycle (a counter group, E not 11): the Element goes 00, 01, 10, and on
            /// 10 to 00 the Group goes to the next counter, circulating within the five counter
            /// groups. Hold cycle (a counter group, E = 11): only the Group moves, so the Hold
            /// registers are read in turn. Control cycle (group 111, E not 11): the Element goes
            /// 00, 01, 10 and back to 00, the Group stays. Group 111 with E = 11 (the Status
            /// register) does not move.</para>
            /// <para>This used to read the disable bit from bit 13 of a writable "status"
            /// variable instead of MM14, wrapped the Element within one counter through 11,
            /// and never moved the Group.</para>
            /// </remarks>
            private void AutoSequence()
            {
                if ((MasterModeRegister & (1 << 14)) != 0) return;

                int group = DataPointer & 0x07;
                int element = (DataPointer >> 3) & 0x03;
                if (group == 7)
                {
                    if (element == 3) return;
                    element = element == 2 ? 0 : element + 1;
                }
                else if (group >= 1 && group <= 5)
                {
                    if (element == 3)
                    {
                        group = group == 5 ? 1 : group + 1;
                    }
                    else if (element == 2)
                    {
                        element = 0;
                        group = group == 5 ? 1 : group + 1;
                    }
                    else
                    {
                        element++;
                    }
                }
                else
                {
                    // Groups 000 and 110 are illegal; the Load Data Pointer command never puts
                    // them in the pointer (page 4-51).
                    return;
                }

                DataPointer = (byte)((element << 3) | group);
            }

            public void WriteCommand(ushort value)
            {
                byte n, bits, i;

                #region  Commands that use all 8 bits
                CommandWide commandWide = (CommandWide)(value & 0xFF);

                switch (commandWide)
                {
                    case CommandWide.SetMM14:
                        // Disable autoincrement/sequencing
                        MasterModeRegister |= 1 << 14;
                        return;
                    case CommandWide.SetMM12:
                        // Disable FOUT gate
                        MasterModeRegister |= 1 << 12;
                        return;
                    case CommandWide.SetMM13:
                        // Enable 16-bit data bus
                        MasterModeRegister |= 1 << 13;
                        return;
                    case CommandWide.ClearMM14:
                        // Sequencing is enabled by clearing Master Mode bit 14 (MM14) to zero.
                        MasterModeRegister = (ushort)(MasterModeRegister & ~(1 << 14));
                        return;
                    case CommandWide.ClearMM12:
                        // Enable FOUT gate
                        MasterModeRegister = (ushort)(MasterModeRegister & ~(1 << 12));
                        return;
                    case CommandWide.ClearMM13:
                        // Enable 8-bit data bus
                        MasterModeRegister = (ushort)(MasterModeRegister & ~(1 << 13));
                        return;
                    case CommandWide.MasterReset:
                        Clear();
                        return;
                    default:
                        break;
                }

                #endregion  Commands that use all 8 bits

                #region Commands that has set C7,C6 and C5 to 1
                if ((value & 0b1110_0000) == 0b1110_0000)
                {
                    CommandCounterN command = (CommandCounterN)((value >> 3) & 0x03);
                    n = (byte)(value & 0x07);

                    if ((n >= 1) && (n <= 5))
                    {
                        switch (command)
                        {
                            case CommandCounterN.ClearOutput:
                                // The interrupt is the counter's OUT pin, so clearing the output must release
                                // the line. This used to clear the bit and say nothing, so a listener that
                                // drives an interrupt from OUT saw the pin high for ever. On the Sun-2 the
                                // kernel acknowledges its level-7 timer with "clear output 1" (command 0xE1);
                                // with the line stuck the CPU's interrupt level stayed at 7, every lower
                                // interrupt (SCSI at 2, the SCCs at 6) was hidden behind it, and SunOS sat in
                                // its idle loop waiting for a disk interrupt that could never be seen.
                                // UpdatePins reports the change.
                                OutputBits &= (byte)~(1 << n);
                                UpdatePins();
                                return;

                            case CommandCounterN.SetOutput:
                                // Same pin, other direction: a "set output" command raises OUT, and a listener
                                // driving an interrupt from it must see the rising edge.
                                OutputBits |= (byte)(1 << n);
                                UpdatePins();
                                return;

                            case CommandCounterN.StepCounter:
                                StepCounter(n);
                                UpdatePins();
                                return;

                            default:
                                break;
                        }
                    }
                }
                #endregion Commands that has set C7,C6 and C5 to 1

                #region For the rest of the commands, we filter out the S5 to S1 bits (=from C4 to C0)

                bits = ((byte)(value & 0x1f));
                CommandCounters commandCounters = (CommandCounters)((value >> 5) & 0x07);

                switch (commandCounters)
                {
                    case CommandCounters.LoadDataPointer:
                        DataPointer = ((byte)(value & 0x1f));
                        // "Whenever the Data Pointer is loaded, the Byte Pointer bit is set"
                        // (page 4-51).
                        _bytePointer = true;
                        break;
                    case CommandCounters.ArmCounters:
                        for (i = 0; i < 5; i++)
                        {
                            if ((value & (1 << i)) != 0)
                            {
                                ArmCounter(i + 1);
                            }
                        }
                        return;
                    case CommandCounters.LoadCounters:

                        for (i = 0; i < 5; i++)
                        {
                            if ((value & (1 << i)) != 0)
                            {
                                LoadCounter((byte)(i + 1));
                            }
                        }

                        break;
                    case CommandCounters.LoadAndArm:
                        for (i = 0; i < 5; i++)
                        {
                            if ((value & (1 << i)) != 0)
                            {
                                LoadCounter((byte)(i + 1));
                                ArmCounter((byte)(i + 1));
                            }
                        }
                        break;
                    case CommandCounters.DisarmAndSaveCounters:
                        for (i = 0; i < 5; i++)
                        {
                            if ((value & (1 << i)) != 0)
                            {
                                SaveCounter((byte)(i + 1));
                                DisArmCounter((byte)(i + 1));
                            }
                        }
                        break;
                    case CommandCounters.SaveCounters:

                        for (i = 0; i < 5; i++)
                        {
                            if ((value & (1 << i)) != 0)
                            {
                                SaveCounter((byte)(i + 1));
                            }
                        }
                        break;
                    case CommandCounters.DisarmCounters:
                        for (i = 0; i < 5; i++)
                        {
                            if ((value & (1 << i)) != 0)
                            {
                                DisArmCounter((byte)(i + 1));
                            }
                        }
                        break;
                    default:
                        break;
                }

                UpdatePins();

                #endregion For the rest of the commands, we filter out the S5 to S1 bits (=from C4 to C0)
            }

            private void ArmCounter(int i)
            {
                if (i == 2)
                    Logger.Log($"Am9513: Counter[{i}] ARMED", Logger.LogLevel.Device);

                ArmedBits |= (byte)(1 << i);
            }

            private void DisArmCounter(int i)
            {
                ArmedBits &= (byte)~(1 << i);
            }

            private void StepCounter(byte n)
            {
                counters[n - 1].StepCounter(TimeOfDayFor(n), TimeOfDayDivider);
            }

            private void LoadCounter(byte n)
            {
                counters[n - 1].LoadCounter();
            }

            private void SaveCounter(byte n)
            {
                counters[n - 1].SaveCounter();
            }

            /// <summary>
            /// The time-of-day divider of the lowest decade of counter 1 (5, 6 or 10), or 0 when
            /// time-of-day is off (MM1-MM0 = 00). Data sheet "Time-of-Day", page 4-55: 01 is
            /// divide-by-five, 10 divide-by-six, 11 divide-by-ten.
            /// </summary>
            private int TimeOfDayDivider
            {
                get
                {
                    switch (MasterModeRegister & 0x0003)
                    {
                        case 1: return 5;
                        case 2: return 6;
                        case 3: return 10;
                        default: return 0;
                    }
                }
            }

            // Which time-of-day turn-over a counter uses: 1 for counter 1, 2 for counter 2,
            // 0 for none.
            private Counter.TimeOfDayRole TimeOfDayFor(byte n)
            {
                if (TimeOfDayDivider == 0 || n > 2) return Counter.TimeOfDayRole.None;
                return n == 1 ? Counter.TimeOfDayRole.SecondsCounter : Counter.TimeOfDayRole.HoursMinutesCounter;
            }

            /// <summary>
            /// Work out the OUT pins again and report each one that changed.
            /// </summary>
            /// <remarks>
            /// Comparators (data sheet "Alarm Registers and Comparators", pages 4-53 and 4-54,
            /// and "Comparator Enable", page 4-56): MM2 enables comparator 1 and MM3 comparator
            /// 2. An enabled comparator's output takes the place of the counter output on OUT1
            /// or OUT2, true while the counter equals its Alarm register, until the count changes.
            /// With time-of-day on and both comparators enabled, comparator 2 also needs
            /// comparator 1, a full 32-bit compare; OUT1 stays the 16-bit compare. The level the
            /// pin takes (active high for output control 001 or 010, active low for 101) is the
            /// same "asserted" this model reports for a TC output.
            /// </remarks>
            private void UpdatePins()
            {
                bool c1 = counters[0].Value == AlarmRegister1;
                bool c2 = counters[1].Value == AlarmRegister2;
                bool enable1 = (MasterModeRegister & (1 << 2)) != 0;
                bool enable2 = (MasterModeRegister & (1 << 3)) != 0;
                if (enable2 && enable1 && TimeOfDayDivider != 0) c2 = c2 && c1;
                _compareBits = (byte)((c1 ? 1 << 1 : 0) | (c2 ? 1 << 2 : 0));

                byte pins = OutputBits;
                if (enable1) pins = (byte)((pins & ~(1 << 1)) | (_compareBits & (1 << 1)));
                if (enable2) pins = (byte)((pins & ~(1 << 2)) | (_compareBits & (1 << 2)));

                byte changed = (byte)(pins ^ _pinBits);
                _pinBits = pins;
                if (changed == 0) return;
                for (byte n = 1; n < 6; n++)
                {
                    byte mask = (byte)(1 << n);
                    if ((changed & mask) != 0) OnInterruptTimer?.Invoke((pins & mask) != 0, n);
                }
            }

            /// <summary>
            /// Advance the chip by one period of its F1 input (the oscillator on X1/X2), and step
            /// every armed counter whose count source has an edge in that period.
            /// </summary>
            /// <remarks>
            /// <para>Each counter counts the source its Counter Mode bits CM11-CM8 select
            /// (datasheet, Counter Mode Register): 0000 = TC of the counter below (counter 1
            /// takes counter 5's), 0001-0101 = SRC1-5 pins, 0110-1010 = GATE1-5 pins,
            /// 1011-1111 = F1-F5 from the frequency scaler. The scaler divides F1 by 16 per
            /// stage (F2 = F1/16 ... F5 = F1/65536) when Master Mode bit MM15 is 0, and by 10
            /// per stage when it is 1 (BCD division).</para>
            /// <para>What was wrong: every armed counter stepped once per tick whatever source it
            /// had selected, so a counter told to count F2 ran 16 times too fast. The Sun-2's
            /// SunOS 4.0.3 clock counts F2 (mode 0x0C22), and with the chip also ticked at
            /// 2.5 MHz instead of its 4.9152 MHz F1 the guest clock ran 8.14 times fast: its
            /// keyboard repeat timer then fired while Enter was held for a tenth of a second.</para>
            /// <para>No SRC or GATE pin is wired to anything in this model, so a counter that
            /// counts a pin never sees an edge and does not count.</para>
            /// </remarks>
            public void TickCounters()
            {
                // The scaler is a free-running divider of F1; it runs whether or not any
                // counter is armed. Its value after a master reset is not stated in the
                // datasheet; Clear() starts it at 0.
                uint modulus = (MasterModeRegister & 0x8000) != 0 ? 10_000u : 65_536u;
                uint scaler = am9513_prescale + 1;
                if (scaler >= modulus) scaler = 0;
                am9513_prescale = scaler;

                // Which F sources have an edge this period. F1 always does; Fn+1 does when the
                // stage below it wraps.
                bool bcd = modulus == 10_000u;
                bool f2 = bcd ? scaler % 10 == 0 : (scaler & 0x000F) == 0;
                bool f3 = bcd ? scaler % 100 == 0 : (scaler & 0x00FF) == 0;
                bool f4 = bcd ? scaler % 1000 == 0 : (scaler & 0x0FFF) == 0;
                bool f5 = scaler == 0;

                TickFout(f2, f3, f4, f5);

                if (ArmedBits == 0)
                {
                    _previousTerminalCounts = 0;
                    return;
                }

                // TC outputs of this period, bit n for counter n, for the TCN-1 source. Counter
                // 1 takes counter 5's TC, which is known only from the previous period.
                byte terminalCounts = 0;
                bool stepped = false;

                for (byte i = 1; i < 6; i++)
                {
                    byte activeCounterBit = (byte)(1 << i);
                    if ((ArmedBits & activeCounterBit) == 0) continue;

                    Counter counter = counters[i - 1];
                    bool edge;
                    switch (counter.CountSource)
                    {
                        case 0x0:
                            edge = i == 1
                                ? (_previousTerminalCounts & (1 << 5)) != 0
                                : (terminalCounts & (1 << (i - 1))) != 0;
                            break;
                        case 0xB: edge = true; break;
                        case 0xC: edge = f2; break;
                        case 0xD: edge = f3; break;
                        case 0xE: edge = f4; break;
                        case 0xF: edge = f5; break;
                        default: edge = false; break;
                    }

                    if (!edge) continue;
                    stepped = true;

                    // 5 counters, counter array is zero based
                    bool reachedZero = counter.StepCounter(TimeOfDayFor(i), TimeOfDayDivider);

                    if (reachedZero)
                    {
                        terminalCounts |= activeCounterBit;
                        OutputBits |= activeCounterBit;
                    }
                }

                _previousTerminalCounts = terminalCounts;
                if (stepped) UpdatePins();
            }

            /// <summary>
            /// How many F1 periods from now only count: no counter reaches zero and no OUT pin moves.
            /// </summary>
            /// <returns>
            /// The number, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no counter will
            /// reach zero before a register is written.
            /// </returns>
            public long QuietPeriods()
            {
                // A TC of counter 5 still has to reach counter 1, and a scaler left above its
                // range by a change of Master Mode bit MM15 has to wrap.
                if (_previousTerminalCounts != 0 || am9513_prescale >= ScalerModulus) return 0;

                long quiet = IWakeableDevice.NoWorkUntilWoken;
                for (byte n = 1; n < 6; n++)
                {
                    if ((ArmedBits & (1 << n)) == 0) continue;
                    long period = SourcePeriod(counters[n - 1].CountSource);
                    if (period == 0) continue;   // another counter's TC, or a pin that is not wired

                    // A comparator can move OUT1 or OUT2 at any count.
                    bool compared = n <= 2 && (MasterModeRegister & (1 << (n + 1))) != 0;
                    long counts = compared || TimeOfDayFor(n) != Counter.TimeOfDayRole.None ? 1 : counters[n - 1].CountsToZero;
                    long untilWork = period - (am9513_prescale % period) + ((counts - 1) * period);
                    if (untilWork - 1 < quiet) quiet = untilWork - 1;
                }
                return quiet;
            }

            /// <summary>
            /// Counts F1 periods that <see cref="QuietPeriods"/> said only count.
            /// </summary>
            /// <param name="periods">
            /// How many.
            /// </param>
            public void SkipQuietPeriods(long periods)
            {
                long before = am9513_prescale;
                long after = before + periods;
                for (byte n = 1; n < 6; n++)
                {
                    if ((ArmedBits & (1 << n)) == 0) continue;
                    long period = SourcePeriod(counters[n - 1].CountSource);
                    if (period != 0) counters[n - 1].Skip((after / period) - (before / period));
                }

                int foutSource = (MasterModeRegister >> 4) & 0xF;
                long foutPeriod = SourcePeriod(foutSource == 0 ? 0xB : foutSource);
                long foutEdges = foutPeriod == 0 ? 0 : (after / foutPeriod) - (before / foutPeriod);
                if (foutEdges != 0)
                {
                    int divider = (MasterModeRegister >> 8) & 0xF;
                    if (divider == 0) divider = 16;
                    // A divider made smaller since the last period ends that period at the next edge.
                    long count = Math.Min(_foutCount, divider - 1) + foutEdges;
                    _foutCount = (int)(count % divider);
                    if ((MasterModeRegister & (1 << 12)) == 0) FoutPulses += (ulong)(count / divider);
                }

                am9513_prescale = (uint)(after % ScalerModulus);
            }

            // The scaler's length: 10 to the fourth when MM15 is 1, else 16 to the fourth.
            private uint ScalerModulus => (MasterModeRegister & 0x8000) != 0 ? 10_000u : 65_536u;

            // F1 periods between two edges of a count source: F1-F5 are codes 1011-1111. 0 for the
            // others, which are no divided clocks.
            private long SourcePeriod(int source)
            {
                if (source < 0xB) return 0;
                bool bcd = (MasterModeRegister & 0x8000) != 0;
                long period = 1;
                for (int stage = 0xB; stage < source; stage++) period *= bcd ? 10 : 16;
                return period;
            }

            /// <summary>
            /// One F1 period of the FOUT divider (data sheet "FOUT Source", "FOUT Divider" and
            /// "FOUT Gate", page 4-56; Figure 13, page 4-55).
            /// </summary>
            /// <remarks>
            /// MM7-MM4 pick the source: 0000 and 1011 are F1, 1100-1111 F2-F5, 0001-0101 the SRC
            /// pins and 0110-1010 the GATE pins (no pin is wired in this model, so those never
            /// give an edge). MM11-MM8 divide it by 1 to 15, 0000 by 16. MM12 = 1 turns FOUT
            /// off (low impedance to ground). One FOUT period is counted every N source edges.
            /// The data sheet does not give the duty cycle inside a period, so the model counts
            /// periods (<see cref="FoutPulses"/>) and gives no pin level.
            /// </remarks>
            private void TickFout(bool f2, bool f3, bool f4, bool f5)
            {
                bool edge;
                switch ((MasterModeRegister >> 4) & 0xF)
                {
                    case 0x0:
                    case 0xB: edge = true; break;
                    case 0xC: edge = f2; break;
                    case 0xD: edge = f3; break;
                    case 0xE: edge = f4; break;
                    case 0xF: edge = f5; break;
                    default: edge = false; break;
                }
                if (!edge) return;

                int divider = (MasterModeRegister >> 8) & 0xF;
                if (divider == 0) divider = 16;
                _foutCount++;
                if (_foutCount < divider) return;
                _foutCount = 0;
                if ((MasterModeRegister & (1 << 12)) == 0) FoutPulses++;
            }

            public class Counter
            {
                /// <summary>Which time-of-day turn-over a counter follows (page 4-55, Figure 14).</summary>
                internal enum TimeOfDayRole
                {
                    /// <summary>Plain binary or BCD counting.</summary>
                    None,

                    /// <summary>Counter 1: seconds (to 59), tenths, and the input divider decade.</summary>
                    SecondsCounter,

                    /// <summary>Counter 2: hours (to 23) and minutes (to 59).</summary>
                    HoursMinutesCounter,
                }

                byte counter_id = 0;
                ushort mode = 0x0b00;
                ushort load = 0;
                ushort hold = 0;
                ushort counter;


                public Counter(byte id)
                {
                    counter_id = id;
                }

                /// <summary>The counter's present contents.</summary>
                internal ushort Value => counter;

                /// <summary>Count source select, Counter Mode bits CM11-CM8.</summary>
                internal int CountSource => (mode >> 8) & 0xF;

                /// <summary>
                /// The counts until the counter is zero: 1 for a BCD counter, which is not worked out ahead.
                /// </summary>
                internal long CountsToZero
                {
                    get
                    {
                        if ((mode & (1 << 4)) != 0) return 1;
                        return (mode & (1 << 3)) != 0 ? 0x1_0000 - counter : counter == 0 ? 0x1_0000 : counter;
                    }
                }

                /// <summary>
                /// Takes counts that do not reach zero.
                /// </summary>
                /// <param name="counts">
                /// How many, below <see cref="CountsToZero"/>.
                /// </param>
                internal void Skip(long counts)
                    => counter = (ushort)((mode & (1 << 3)) != 0 ? counter + counts : counter - counts);

                internal void Clear()
                {
                    mode = 0x0b00;
                    load = 0;
                    hold = 0;

                    counter = 0;
                }

                public void WriteData(byte elementalPointer, bool dataIsLSB, bool is8bit, ushort value)
                {
                    // Element 11 is the Hold register too, the code that selects the Hold cycle
                    // (data sheet Figure 8, page 4-52). It used to write a fourth register that
                    // the chip does not have.
                    if (elementalPointer == 3) elementalPointer = 2;
                    if (is8bit)
                    {
                        switch (elementalPointer)
                        {
                            case 0:
                                mode = (ushort)(dataIsLSB ? (mode & 0xff00) | (value & 0xFF) : (mode & 0x00FF) | (value << 8));
                                break;
                            case 1:
                                load = (ushort)(dataIsLSB ? (load & 0xff00) | (value & 0xFF) : (load & 0x00FF) | (value << 8));
                                break;
                            case 2:
                                hold = (ushort)(dataIsLSB ? (hold & 0xff00) | (value & 0xFF) : (hold & 0x00FF) | (value << 8));
                                break;
                            default:
                                break;
                        }
                    }
                    else
                    {
                        switch (elementalPointer)
                        {
                            case 0:
                                Logger.Log($"Am9513: Counter[{counter_id}] Mode = 0x{value:X2}", Logger.LogLevel.Device);
                                mode = value;
                                break;
                            case 1:
                                Logger.Log($"Am9513: Counter[{counter_id}] Load = 0x{value:X2}", Logger.LogLevel.Device);
                                load = value;
                                break;
                            case 2:
                                Logger.Log($"Am9513: Counter[{counter_id}] Hold = 0x{value:X2}", Logger.LogLevel.Device);
                                hold = value;
                                break;
                            default:
                                break;
                        }
                    }
                }

                internal byte ReadData(byte elementalPointer, bool dataIsLSB)
                {
                    switch (elementalPointer)
                    {
                        case 0:
                            return (byte)(dataIsLSB ? (mode & 0xff) : (mode >> 8));
                        case 1:
                            return (byte)(dataIsLSB ? (load & 0xff) : (load >> 8));
                        case 2:
                        case 3:
                            // Both Hold codes (Figure 8, page 4-52).
                            return (byte)(dataIsLSB ? (hold & 0xff) : (hold >> 8));
                        default:
                            return 0x00;
                    }
                }

                /// <summary>
                /// Step the counter one count.
                /// </summary>
                /// <param name="role">The time-of-day turn-over this counter follows.</param>
                /// <param name="divider">Counter 1's lowest decade divider in time-of-day mode (5, 6 or 10).</param>
                /// <returns>True if counter reached 0.</returns>
                /// <remarks>
                /// Counts whatever the mode is: which edges reach the counter is decided by the
                /// caller from the count source (see <see cref="CountSource"/>), and a mode word
                /// of 0 is a real mode (count TCN-1, output inactive low), not "off". The count
                /// direction is CM3 (1 = up) and CM4 = 1 counts BCD, per the data sheet's Counter
                /// Mode Register (Figure 18, page 4-61; "Count Control", page 4-63). TC comes
                /// from 0001 counting down, 9999 counting up BCD and FFFF counting up binary
                /// (page 4-62).
                /// </remarks>
                internal bool StepCounter(TimeOfDayRole role, int divider)
                {
                    bool up = (mode & 1 << 3) != 0;
                    bool bcd = (mode & 1 << 4) != 0;

                    if (role != TimeOfDayRole.None)
                    {
                        // "Both counters should be set up for BCD counting" (page 4-56); the
                        // turn-over of a binary counter in time-of-day mode is not described.
                        if (!bcd)
                        {
                            throw new NotSupportedException($"Am9513: counter {counter_id} counts binary in time-of-day mode (Master Mode MM1-MM0 not 00); the data sheet describes time-of-day only for BCD counters (page 4-56).");
                        }
                        // Counting down in time-of-day mode: where the borrow to counter 2 happens
                        // is not settled by the data sheet (BUGS.md row), so it is not modelled.
                        if (!up)
                        {
                            throw new NotSupportedException($"Am9513: counter {counter_id} counts down in time-of-day mode; the data sheet does not settle when the borrow into counter 2 happens (BUGS.md row).");
                        }
                    }

                    if (!bcd)
                    {
                        counter = up ? (ushort)(counter + 1) : (ushort)(counter - 1);
                    }
                    else
                    {
                        counter = StepDecades(counter, up, role, divider, counter_id);
                    }

                    if (counter == 0)
                    {
                        AutoReload();
                        return true;
                    }

                    return false;
                }

                /// <summary>
                /// Latch the 'load' value into the counter.
                /// </summary>
                internal void LoadCounter()
                {
                    counter = load;
                }

                /// <summary>
                /// SAVE: copy the counter into its Hold register (data sheet, SAVE command and
                /// "Data Port Registers", page 4-53). This used to copy into the Load register.
                /// </summary>
                internal void SaveCounter()
                {
                    hold = counter;
                }

                internal void AutoReload()
                {
                    if ((mode & 0x40) == 0)
                        LoadCounter();
                }

                // One BCD count, decade by decade, with each decade's turn-over.
                // Plain BCD: four decades of 10. Time-of-day (page 4-55 and 4-56, Figure 14):
                // counter 1 is the divider decade (5, 6 or 10), tenths (10), seconds units (10)
                // and seconds tens (6); counter 2 is minutes units (10), minutes tens (6) and
                // hours (two decades, 00 to 23).
                private static ushort StepDecades(ushort value, bool up, TimeOfDayRole role, int divider, byte id)
                {
                    int d0 = value & 0xF;
                    int d1 = (value >> 4) & 0xF;
                    int d2 = (value >> 8) & 0xF;
                    int d3 = (value >> 12) & 0xF;

                    int m0 = 10, m1 = 10, m2 = 10, m3 = 10;
                    if (role == TimeOfDayRole.SecondsCounter)
                    {
                        m0 = divider;
                        m3 = 6;
                    }
                    else if (role == TimeOfDayRole.HoursMinutesCounter)
                    {
                        m1 = 6;
                    }

                    if (d0 >= m0 || d1 >= m1 || d2 >= 10 || d3 >= 10 || (role != TimeOfDayRole.HoursMinutesCounter && d3 >= m3))
                    {
                        // A decade outside its range: the data sheet does not say what a BCD
                        // counter does with it.
                        throw new NotSupportedException($"Am9513: counter {id} holds 0x{value:X4}, which is not a valid count for its BCD / time-of-day decades.");
                    }

                    if (role == TimeOfDayRole.HoursMinutesCounter)
                    {
                        int hours = d3 * 10 + d2;
                        if (hours > 23)
                        {
                            throw new NotSupportedException($"Am9513: counter {id} holds 0x{value:X4}, more than 23 hours in time-of-day mode.");
                        }
                        if (up)
                        {
                            if (++d0 == m0)
                            {
                                d0 = 0;
                                if (++d1 == m1)
                                {
                                    d1 = 0;
                                    hours = hours == 23 ? 0 : hours + 1;
                                }
                            }
                        }
                        else
                        {
                            if (d0-- == 0)
                            {
                                d0 = m0 - 1;
                                if (d1-- == 0)
                                {
                                    d1 = m1 - 1;
                                    hours = hours == 0 ? 23 : hours - 1;
                                }
                            }
                        }
                        d3 = hours / 10;
                        d2 = hours % 10;
                        return (ushort)((d3 << 12) | (d2 << 8) | (d1 << 4) | d0);
                    }

                    if (up)
                    {
                        if (++d0 == m0)
                        {
                            d0 = 0;
                            if (++d1 == m1)
                            {
                                d1 = 0;
                                if (++d2 == m2)
                                {
                                    d2 = 0;
                                    if (++d3 == m3) d3 = 0;
                                }
                            }
                        }
                    }
                    else
                    {
                        if (d0-- == 0)
                        {
                            d0 = m0 - 1;
                            if (d1-- == 0)
                            {
                                d1 = m1 - 1;
                                if (d2-- == 0)
                                {
                                    d2 = m2 - 1;
                                    if (d3-- == 0) d3 = m3 - 1;
                                }
                            }
                        }
                    }

                    return (ushort)((d3 << 12) | (d2 << 8) | (d1 << 4) | d0);
                }
            }
        }
    }
}

// =============================================================================
// Known limitations / legacy preservation notes
// =============================================================================
//
// The data sheet is AMD's Am9513 System Timing Controller data sheet, in the
// AMD Am9500 Peripheral Products Interface Guide (1980), pages 4-47 to 4-69.
//
// 1. FIXED 2026-11-23: Read() used to return 0 for every register. It now
//    returns the register the Data Pointer selects, and a control port read
//    returns the Status register (Byte Pointer, OUT1-OUT5). DB8-DB15 of a
//    Status read are undefined on the real chip; the model returns 0 there.
//
// 2. After Master Reset every counter's mode word is 0x0B00 (count F1, down),
//    so counters step on every F1 tick once armed. A fresh Counter (mode =
//    0x0B00 set in Clear()) decrements from 0 → 0xFFFF and rolls back to 0
//    after 65536 ticks, which is the behaviour the Sun-2 PROM expects. The
//    count source (CM11-8, with the F1-F5 frequency scaler), the count
//    direction (CM3) and BCD counting (CM4) are modelled; a SRC or GATE pin
//    source never counts, because no pin is wired.
//
// 3. The internal Registers/Counter classes keep the legacy naming (snake
//    case `counter_id`, lower-case field names, public field exposure). They
//    are not part of the public surface.
//
// 4. Modelled since 2026-11-23: the alarm comparators (MM2, MM3, with the
//    32-bit compare in time-of-day mode), time-of-day counting up (MM1-MM0),
//    the FOUT source, divider and gate (MM4-MM12, as a count of FOUT periods),
//    the Hold register (SAVE copies the counter there; it used to copy into
//    the Load register) and the Data Pointer cycles of Figure 10. Still not
//    modelled: hardware gating, the output polarity and toggle forms, Modes
//    A-X beyond count-and-reload, time-of-day counting down, and the 8-bit
//    bus (Byte Pointer toggling). See the BUGS.md rows for the Am9513.
//
// 5. FIXED 2026-11-23: the Data Pointer sequencing is turned off by Master
//    Mode bit MM14 (page 4-51). It used to be read from bit 13 of a writable
//    variable that the guest could only reach by writing the read-only
//    Status register.
